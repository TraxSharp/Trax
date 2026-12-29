using System.Diagnostics;
using System.Globalization;
using Trax.Cli.Deploy;
using Trax.Cli.Deploy.Aws;
using Trax.Cli.Deploy.Kubernetes;
using Trax.Core.Extensions;
using Trax.Effect.Configuration.Deploy;

namespace Trax.Cli.Commands;

/// <summary>
/// The Kubernetes half of <c>trax deploy</c>: deploying a kubernetes environment, and its <c>plan</c>, <c>status</c>,
/// <c>logs</c> and <c>destroy</c>. The subcommands are the ones <see cref="DeployAwsCommands"/> defines; they come here
/// when the environment's target is kubernetes. The cluster is the current kubeconfig context's.
/// </summary>
internal static class DeployKubernetesCommands
{
    /// <summary>The clock image tags are read from; tests swap in a fixed one.</summary>
    internal static TimeProvider Clock { get; set; } = TimeProvider.System;

    /// <summary>How the commands reach the cluster; tests swap in a fake.</summary>
    internal static Func<IKubernetesDeployClient> Client { get; set; } =
        () => new KubernetesDeployClient(Clock);

    internal static IContainerImagePublisher Images { get; set; } = new DotnetContainerPublisher();

    /// <summary>This host's podman network backend and its version, as <c>podman info</c> names it.</summary>
    internal static Func<Task<string>> NetworkBackend { get; set; } = PodmanNetworkBackendAsync;

    internal static async Task<string> PodmanNetworkBackendAsync()
    {
        var psi = new ProcessStartInfo(PodmanTarget.Podman) { UseShellExecute = false };
        foreach (var arg in new[] { "info", "--format", "{{.Host.NetworkBackendInfo.Version}}" })
            psi.ArgumentList.Add(arg);
        var (exit, stdout, stderr) = await ChildProcess.RunAsync(psi).ConfigureAwait(false);
        return exit == 0
            ? stdout.Trim()
            : throw new InvalidOperationException(
                $"Could not ask podman for its network backend: {stderr.Trim()}"
            );
    }

    /// <summary>How a deploy mints a tailnet exposure's proxy secret; tests swap in a fixed one.</summary>
    internal static Func<string> MintProxySecret { get; set; } = KubernetesTailnet.MintSecret;

    /// <summary>How an environment on EKS reaches its cluster's description, by region; tests swap in a fake.</summary>
    internal static Func<string, IEksClient> Eks { get; set; } = region => new EksClient(region);

    /// <summary>
    /// Where a podman environment's Secrets are written with their values: <c>$XDG_CONFIG_HOME</c>, else
    /// <c>~/.config</c>. Tests point it at a folder of their own.
    /// </summary>
    internal static Func<string> ConfigHome { get; set; } =
        () =>
            Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } xdg
                ? xdg
                : Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    ".config"
                );

    internal static async Task<int> DeployAsync(
        string filePath,
        string environment,
        IHostExporter exporter,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken ct,
        bool force = false
    ) =>
        await GuardAsync(
                stderr,
                ct,
                async () =>
                {
                    var file = await DeployFile.ReadAsync(filePath).ConfigureAwait(false);
                    if (OnPodman(file, environment))
                    {
                        await DeployPodmanAsync(
                                file,
                                filePath,
                                environment,
                                exporter,
                                stdout,
                                force
                            )
                            .ConfigureAwait(false);
                        return;
                    }
                    var exports = await DeployCommand
                        .ExportAsync(file, filePath, exporter, stdout)
                        .ConfigureAwait(false);
                    var tag = await ImageTags
                        .CreateAsync(
                            Path.GetDirectoryName(Path.GetFullPath(filePath)).NotNull(),
                            Clock.GetUtcNow().UtcDateTime
                        )
                        .ConfigureAwait(false);
                    if (file.Environment(environment).Eks is { } aws)
                        await new EksDeployer(
                            DeployAwsCommands.Client(aws.Region.NotNull()),
                            Eks(aws.Region.NotNull()),
                            Client(),
                            DeployAwsCommands.Images,
                            stdout.WriteLine
                        )
                            .DeployAsync(file, filePath, environment, exports, tag, ct, force)
                            .ConfigureAwait(false);
                    else
                        await new KubernetesDeployer(
                            Client(),
                            Images,
                            stdout.WriteLine,
                            MintProxySecret
                        )
                            .DeployAsync(
                                file,
                                filePath,
                                environment,
                                exports,
                                tag,
                                ct,
                                eks: null,
                                force
                            )
                            .ConfigureAwait(false);
                    await stdout.WriteLineAsync(Deployed(file, environment)).ConfigureAwait(false);
                }
            )
            .ConfigureAwait(false);

    /// <summary>What a deploy says once it is done: where the hub is, or how to reach it when it is not exposed.</summary>
    private static string Deployed(DeployFile file, string environment)
    {
        var env = file.Environment(environment);
        return KubernetesTailnet.Exposed(env)
            ? $"Deployed {file.App} to {environment}. Once the Tailscale operator's proxy is up, "
                + $"the hub is at https://{KubernetesTailnet.Hostname(file, environment, env)}"
                + ".<tailnet>.ts.net, and nowhere else."
            : $"Deployed {file.App} to {environment}. It is not exposed: reach a hub with "
                + $"'kubectl port-forward -n {Namespace(file, environment)} service/<hub> 8080'.";
    }

    /// <summary>
    /// Writes the manifests a deploy would apply under <c>.trax/deploy/kubernetes/&lt;app&gt;-&lt;env&gt;/</c>,
    /// without reaching a cluster. The images are named with the tag a deploy would give them now.
    /// </summary>
    internal static async Task<int> PlanAsync(
        string filePath,
        string environment,
        IHostExporter exporter,
        TextWriter output,
        TextWriter stderr,
        CancellationToken ct,
        bool json = false
    ) =>
        await GuardAsync(
                stderr,
                ct,
                async () =>
                {
                    // With --json the JSON is all stdout holds; the progress goes to stderr.
                    var stdout = json ? stderr : output;
                    var report = new DeployPlanReport(environment);
                    var file = await DeployFile.ReadAsync(filePath).ConfigureAwait(false);
                    file.Environment(environment);
                    var exports = await DeployCommand
                        .ExportAsync(file, filePath, exporter, stdout)
                        .ConfigureAwait(false);
                    var root = Path.GetDirectoryName(Path.GetFullPath(filePath)).NotNull();
                    var tag = await ImageTags
                        .CreateAsync(root, Clock.GetUtcNow().UtcDateTime)
                        .ConfigureAwait(false);
                    if (OnPodman(file, environment))
                        await PlanPodmanAsync(
                                file,
                                environment,
                                exports,
                                tag,
                                root,
                                stdout,
                                report,
                                ct
                            )
                            .ConfigureAwait(false);
                    else
                        await PlanClusterAsync(
                                file,
                                environment,
                                exports,
                                tag,
                                root,
                                stdout,
                                report,
                                ct
                            )
                            .ConfigureAwait(false);
                    if (json)
                        await output.WriteLineAsync(report.ToJson()).ConfigureAwait(false);
                }
            )
            .ConfigureAwait(false);

    // The plan writes where a deploy does, so it renders the network the deploy would.
    private static async Task PlanPodmanAsync(
        DeployFile file,
        string environment,
        IReadOnlyDictionary<string, DeployManifest> exports,
        string tag,
        string root,
        TextWriter stdout,
        DeployPlanReport report,
        CancellationToken ct
    )
    {
        var isolate = await PodmanIsolationAsync(file, environment, stdout).ConfigureAwait(false);
        var dir = PodmanTarget.DeployDirectory(root, file.StackName(environment));
        var stack = PodmanTarget.Render(
            file,
            environment,
            exports,
            tag,
            dir,
            PodmanTarget.SecretPath(ConfigHome(), file.StackName(environment)),
            isolate: isolate
        );
        await WritePodmanAsync(stack, dir, secretYaml: null, secretPath: null, stdout, ct)
            .ConfigureAwait(false);
        report.Target = DeployEnvironment.Podman;
        report.Files.AddRange(stack.Files.Select(f => Path.Combine(dir, f.Path)));
    }

    private static async Task PlanClusterAsync(
        DeployFile file,
        string environment,
        IReadOnlyDictionary<string, DeployManifest> exports,
        string tag,
        string root,
        TextWriter stdout,
        DeployPlanReport report,
        CancellationToken ct
    )
    {
        var dir = Path.Combine(root, ".trax", "deploy", "kubernetes", file.StackName(environment));
        var eks = PlannedEks(file, environment, tag);
        var manifests = KubernetesTarget.Render(file, environment, exports, tag, eks);
        await WritePlanAsync(dir, manifests, stdout, ct).ConfigureAwait(false);
        report.Target = DeployEnvironment.Kubernetes;
        report.Files.AddRange(
            KubernetesTarget.Yaml(manifests).Select(y => Path.Combine(dir, y.Path))
        );
        report.Objects.AddRange(
            manifests.All.Select(o => new DeployPlanReport.PlannedObject(
                o.Kind ?? "",
                o.Metadata.Name
            ))
        );
        if (eks is null)
            return;
        report.Files.Add(
            await WriteEksFoundationPlanAsync(file, environment, dir, stdout, ct)
                .ConfigureAwait(false)
        );
        report.Objects.Add(
            new DeployPlanReport.PlannedObject("Stack", file.FoundationStackName(environment))
        );
    }

    /// <summary>
    /// What an EKS plan renders the manifests with, before the foundation exists: each value a deploy reads from AWS
    /// written as the place it comes from.
    /// </summary>
    private static EksTarget? PlannedEks(DeployFile file, string environment, string tag)
    {
        if (file.Environment(environment).Eks is not { } aws)
            return null;
        var stack = file.StackName(environment);
        return new EksTarget(
            file.Services.Keys.ToDictionary(
                s => s,
                s =>
                    $"<account>.dkr.ecr.{aws.Region}.amazonaws.com/{AwsDeployer.Repository(stack, s)}:{tag}",
                StringComparer.Ordinal
            ),
            aws.Region.NotNull(),
            "<foundation DatabaseAddress>",
            "<foundation DatabasePort>",
            "<foundation DatabaseSecretArn>",
            "<foundation DatabaseClientSecurityGroup>",
            "<cluster security group>",
            PodSecurityGroups: !string.Equals(
                aws.DatabaseAccess,
                DeployEnvironmentAws.Nodes,
                StringComparison.Ordinal
            ),
            "<foundation SecretsManagerEndpoint>"
        );
    }

    /// <summary>The foundation an EKS deploy creates or updates, beside the manifests. Returns the file's path.</summary>
    private static async Task<string> WriteEksFoundationPlanAsync(
        DeployFile file,
        string environment,
        string dir,
        TextWriter stdout,
        CancellationToken ct
    )
    {
        var aws = file.Environment(environment).Eks.NotNull();
        var template = AwsStack.EksFoundation(
            file,
            environment,
            Namespace(file, environment),
            string.Equals(aws.DatabaseAccess, DeployEnvironmentAws.Nodes, StringComparison.Ordinal)
                ? "<cluster security group>"
                : null
        );
        var path = Path.Combine(dir, $"{file.FoundationStackName(environment)}.template.json");
        await File.WriteAllTextAsync(path, AwsStack.Indented(template), ct).ConfigureAwait(false);
        await stdout.WriteLineAsync($"Wrote {path}").ConfigureAwait(false);
        return path;
    }

    private static async Task WritePlanAsync(
        string dir,
        KubernetesManifests manifests,
        TextWriter stdout,
        CancellationToken ct
    )
    {
        Directory.CreateDirectory(dir);
        foreach (var old in Directory.EnumerateFiles(dir, "*.yaml"))
            File.Delete(old);
        foreach (var (name, content) in KubernetesTarget.Yaml(manifests))
            await File.WriteAllTextAsync(Path.Combine(dir, name), content, ct)
                .ConfigureAwait(false);
        await stdout.WriteLineAsync($"Wrote {dir}:").ConfigureAwait(false);
        // A column as wide as the longest kind, so a long one keeps a space before its name.
        var width = Math.Max(
            14,
            manifests.All.Select(o => (o.Kind ?? "").Length + 1).DefaultIfEmpty(0).Max()
        );
        foreach (var o in manifests.All)
            await stdout
                .WriteLineAsync($"  {(o.Kind ?? "").PadRight(width)}{o.Metadata.Name}")
                .ConfigureAwait(false);
        if (manifests.SecretKeys.Count > 0)
            await stdout
                .WriteLineAsync(
                    $"They read {string.Join(", ", manifests.SecretKeys)} from the Secret "
                        + $"{manifests.SecretName} in namespace {manifests.NamespaceName}, which trax does not write."
                )
                .ConfigureAwait(false);
    }

    internal static async Task<int> StatusAsync(
        string filePath,
        string environment,
        TextWriter output,
        TextWriter stderr,
        CancellationToken ct,
        bool json = false
    ) =>
        await GuardAsync(
                stderr,
                ct,
                async () =>
                {
                    // With --json the text is not written, and the report is, once it is complete.
                    var stdout = json ? TextWriter.Null : output;
                    var file = await DeployFile.ReadAsync(filePath).ConfigureAwait(false);
                    NotOnPodman(file, environment);
                    var ns = Namespace(file, environment);
                    var cluster = Client();
                    var report = new DeployStatusReport(environment, DeployEnvironment.Kubernetes)
                    {
                        Namespace = ns,
                        Context = cluster.Context,
                    };
                    await StatusOfNamespaceAsync(file, ns, cluster, stdout, report, ct)
                        .ConfigureAwait(false);
                    if (json)
                        await output.WriteLineAsync(report.ToJson()).ConfigureAwait(false);
                }
            )
            .ConfigureAwait(false);

    // The namespace and each of the app's workloads, into the text and the report.
    private static async Task StatusOfNamespaceAsync(
        DeployFile file,
        string ns,
        IKubernetesDeployClient cluster,
        TextWriter stdout,
        DeployStatusReport report,
        CancellationToken ct
    )
    {
        if (await cluster.NamespaceLabelsAsync(ns, ct).ConfigureAwait(false) is null)
        {
            await stdout
                .WriteLineAsync($"Namespace {ns} does not exist in context {cluster.Context}.")
                .ConfigureAwait(false);
            return;
        }
        report.Deployed = true;
        await stdout.WriteLineAsync($"{ns} in context {cluster.Context}:").ConfigureAwait(false);
        foreach (var w in await cluster.WorkloadsAsync(ns, file.App, ct).ConfigureAwait(false))
        {
            report.Services.Add(
                new DeployStatusReport.ServiceStatus(
                    w.Name,
                    w.Desired,
                    w.Ready,
                    Pending: null,
                    Rollout: null,
                    TaskDefinition: null,
                    w.Kind,
                    w.Image
                )
            );
            await stdout
                .WriteLineAsync(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"  {w.Name, -16}{w.Ready}/{w.Desired} ready  {w.Image}"
                    )
                )
                .ConfigureAwait(false);
        }
    }

    internal static async Task<int> LogsAsync(
        string filePath,
        string environment,
        string service,
        bool follow,
        int sinceMinutes,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken ct
    ) =>
        await GuardAsync(
                stderr,
                ct,
                async () =>
                {
                    var file = await DeployFile.ReadAsync(filePath).ConfigureAwait(false);
                    NotOnPodman(file, environment);
                    string[] readable =
                    [
                        .. file.Services.Keys,
                        KubernetesTarget.MigrateName,
                        KubernetesTarget.Database,
                        KubernetesTarget.Broker,
                        .. KubernetesTailnet.Exposed(file.Environment(environment))
                            ? [KubernetesTailnet.EdgeName]
                            : Array.Empty<string>(),
                    ];
                    if (!readable.Contains(service, StringComparer.Ordinal))
                        throw new InvalidOperationException(
                            $"'{service}' is not a service. Read one of: {string.Join(", ", readable)}."
                        );
                    await foreach (
                        var line in Client()
                            .LogsAsync(
                                Namespace(file, environment),
                                file.App,
                                service,
                                follow,
                                sinceMinutes,
                                ct
                            )
                            .ConfigureAwait(false)
                    )
                        await stdout.WriteLineAsync(line).ConfigureAwait(false);
                }
            )
            .ConfigureAwait(false);

    internal static string DestroyPrompt(DeployFile file, string environment, bool deleteData)
    {
        var ns = Namespace(file, environment);
        return $"This deletes {file.App}'s services in namespace {ns}"
            + (
                deleteData
                    ? ", and the in-cluster database with every row in it."
                    : ". An in-cluster database's volume is kept; --delete-data deletes it."
            )
            + $" Type {ns} to go on: ";
    }

    internal static async Task<int> DestroyAsync(
        string filePath,
        string environment,
        bool deleteData,
        bool yes,
        Func<string?> readLine,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken ct
    ) =>
        await GuardAsync(
                stderr,
                ct,
                async () =>
                {
                    var file = await DeployFile.ReadAsync(filePath).ConfigureAwait(false);
                    NotOnPodman(file, environment);
                    if (!yes)
                    {
                        await stdout
                            .WriteAsync(DestroyPrompt(file, environment, deleteData))
                            .ConfigureAwait(false);
                        if (
                            !string.Equals(
                                readLine()?.Trim(),
                                Namespace(file, environment),
                                StringComparison.Ordinal
                            )
                        )
                            throw new InvalidOperationException("Nothing was deleted.");
                    }
                    await new KubernetesDeployer(Client(), Images, stdout.WriteLine)
                        .DestroyAsync(file, environment, deleteData, ct)
                        .ConfigureAwait(false);
                    // On EKS the foundation goes after the pods, which wore its database client group.
                    if (file.Environment(environment).Eks is { } aws)
                        await new AwsDeployer(
                            DeployAwsCommands.Client(aws.Region.NotNull()),
                            DeployAwsCommands.Images,
                            stdout.WriteLine
                        )
                            .DestroyAsync(file, environment, deleteData, ct)
                            .ConfigureAwait(false);
                }
            )
            .ConfigureAwait(false);

    private static bool OnPodman(DeployFile file, string environment) =>
        string.Equals(
            file.Environment(environment).Runtime,
            DeployEnvironment.Podman,
            StringComparison.Ordinal
        );

    /// <summary>
    /// A podman environment's pods run under systemd on the host it was installed on, which status, logs and destroy
    /// do not reach; each says what does.
    /// </summary>
    private static void NotOnPodman(DeployFile file, string environment)
    {
        if (!OnPodman(file, environment))
            return;
        var stack = file.StackName(environment);
        throw new InvalidOperationException(
            $"'{environment}' runs under podman, through the Quadlet units trax deploy wrote. On that host: "
                + $"'systemctl --user status {stack}-*' for its state, 'journalctl --user -u {stack}-<service>' "
                + $"for a service's log, and to take it down, stop the units, delete them from "
                + $"~/.config/containers/systemd/ and run 'systemctl --user daemon-reload'; 'podman volume rm "
                + $"{stack}-data' then deletes its database."
        );
    }

    /// <summary>
    /// Deploys a podman environment: asks each host what it needs, fills the Secrets from the <c>.env</c> beside
    /// trax.deploy.json (refusing before anything is built when a key has no value), builds the images into this
    /// host's podman, and writes the pod YAML and Quadlet units. It starts nothing; it says how.
    /// </summary>
    private static async Task DeployPodmanAsync(
        DeployFile file,
        string filePath,
        string environment,
        IHostExporter exporter,
        TextWriter stdout,
        bool force
    )
    {
        var isolate = await PodmanIsolationAsync(file, environment, stdout).ConfigureAwait(false);
        var root = Path.GetDirectoryName(Path.GetFullPath(filePath)).NotNull();
        var stackName = file.StackName(environment);
        var exports = await DeployCommand
            .ExportAsync(file, filePath, exporter, stdout)
            .ConfigureAwait(false);
        var tag = await ImageTags
            .CreateAsync(root, Clock.GetUtcNow().UtcDateTime)
            .ConfigureAwait(false);
        var dir = PodmanTarget.DeployDirectory(root, stackName);
        var secretPath = PodmanTarget.SecretPath(ConfigHome(), stackName);
        var stack = PodmanTarget.Render(
            file,
            environment,
            exports,
            tag,
            dir,
            secretPath,
            force,
            isolate
        );
        var envFile = Path.Combine(root, ".env");
        var secretYaml = PodmanTarget.SecretYaml(
            stack,
            await DotEnv.ReadAsync(envFile).ConfigureAwait(false),
            envFile
        );
        await BuildPodmanImagesAsync(file, filePath, tag, stdout).ConfigureAwait(false);
        await WritePodmanAsync(stack, dir, secretYaml, secretPath, stdout, CancellationToken.None)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// The isolation this host's podman takes for the environment's network (<see cref="PodmanTarget.Isolation"/>).
    /// Where it is less than <see cref="PodmanTarget.StrictIsolation"/>, a production environment refuses unless its
    /// <c>acceptUnenforced</c> names <see cref="DeployEnvironment.NetworkIsolation"/>, before anything is built or
    /// written; otherwise the deploy says what it leaves open.
    /// </summary>
    private static async Task<string> PodmanIsolationAsync(
        DeployFile file,
        string environment,
        TextWriter stdout
    )
    {
        var env = file.Environment(environment);
        var backend = await NetworkBackend().ConfigureAwait(false);
        var isolate = PodmanTarget.Isolation(backend);
        if (string.Equals(isolate, PodmanTarget.StrictIsolation, StringComparison.Ordinal))
            return isolate;
        if (
            string.Equals(env.Profile, DeployEnvironment.Production, StringComparison.Ordinal)
            && !env.AcceptUnenforced.Contains(
                DeployEnvironment.NetworkIsolation,
                StringComparer.Ordinal
            )
        )
            throw new InvalidOperationException(
                $"Environment '{environment}': {PeerIsolationNote(backend)} A production environment refuses that. "
                    + "Upgrade netavark to 1.7 or later, or list "
                    + $"\"{DeployEnvironment.NetworkIsolation}\" under the environment's \"acceptUnenforced\" to "
                    + "deploy with it kept apart from other Trax stacks only. Nothing was built or written."
            );
        await stdout.WriteLineAsync(PeerIsolationNote(backend)).ConfigureAwait(false);
        return isolate;
    }

    /// <summary>
    /// Builds every service's image into this host's podman, and refuses a held service whose image runs as the
    /// egress uid (<see cref="PodmanTarget.RefuseEgressUser"/>) before anything is written.
    /// </summary>
    private static async Task BuildPodmanImagesAsync(
        DeployFile file,
        string filePath,
        string tag,
        TextWriter stdout
    )
    {
        foreach (var (name, service) in file.Services)
        {
            await stdout
                .WriteLineAsync(
                    $"Building {PodmanTarget.FullImage($"{ComposeTarget.ImageName(file, name)}:{tag}")}..."
                )
                .ConfigureAwait(false);
            await Images
                .PublishAsync(
                    DeployFile.ProjectPath(filePath, service),
                    registry: null,
                    ComposeTarget.ImageName(file, name),
                    tag,
                    DeployEnvironment.Podman
                )
                .ConfigureAwait(false);
            if (service.Egress is not null)
            {
                var image = PodmanTarget.FullImage($"{ComposeTarget.ImageName(file, name)}:{tag}");
                PodmanTarget.RefuseEgressUser(
                    name,
                    image,
                    await Images.UserAsync(image, DeployEnvironment.Podman).ConfigureAwait(false)
                );
            }
        }
    }

    /// <summary>What a deploy says when the host's netavark takes only <see cref="PodmanTarget.PeerIsolation"/>.</summary>
    private static string PeerIsolationNote(string backend) =>
        $"This host's podman network backend is '{backend}', which cannot isolate a network from every other "
        + "(isolate=strict needs netavark 1.7 or later). The app's network is isolated from other Trax stacks only: "
        + "a container on podman's default network, or on any other network without isolate, can still reach its "
        + "Postgres and RabbitMQ.";

    /// <summary>
    /// Writes the stack's files under <paramref name="dir"/>, replacing what an earlier run wrote there, and the
    /// Secrets, when given, to <paramref name="secretPath"/> as a file only the user can read.
    /// </summary>
    private static async Task WritePodmanAsync(
        PodmanStack stack,
        string dir,
        string? secretYaml,
        string? secretPath,
        TextWriter stdout,
        CancellationToken ct
    )
    {
        Directory.CreateDirectory(dir);
        var previous = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (
            var old in Directory
                .EnumerateFiles(dir)
                .Where(f => Path.GetExtension(f) is ".yaml" or ".kube" or ".network")
        )
        {
            previous[Path.GetFileName(old)] = await File.ReadAllTextAsync(old, ct)
                .ConfigureAwait(false);
            File.Delete(old);
        }
        foreach (var (name, content) in stack.Files)
            await File.WriteAllTextAsync(Path.Combine(dir, name), content, ct)
                .ConfigureAwait(false);
        await stdout.WriteLineAsync($"Wrote {dir}.").ConfigureAwait(false);
        if (secretYaml is null || secretPath is null)
        {
            await stdout
                .WriteLineAsync(
                    "A plan builds no image and writes no secret: 'trax deploy --env' does both, then says how to "
                        + "start the units."
                )
                .ConfigureAwait(false);
            return;
        }
        var secretsChanged =
            !File.Exists(secretPath)
            || !string.Equals(
                await File.ReadAllTextAsync(secretPath, ct).ConfigureAwait(false),
                secretYaml,
                StringComparison.Ordinal
            );
        await WritePrivateAsync(secretPath, secretYaml, ct).ConfigureAwait(false);
        await stdout.WriteLineAsync($"Wrote {secretPath} (mode 0600).").ConfigureAwait(false);
        var release = stack.ReleaseFrom(previous, secretsChanged);
        if (RotatesProxySecret(stack, release))
        {
            var next = PodmanTarget.NextProxySecretPath(secretPath);
            await WritePrivateAsync(
                    next,
                    PodmanTarget.ProxySecretYaml(stack, MintProxySecret()),
                    ct
                )
                .ConfigureAwait(false);
            await stdout
                .WriteLineAsync(
                    $"Wrote {next} (mode 0600), a new tailnet proxy secret the restart below moves into place."
                )
                .ConfigureAwait(false);
        }
        await stdout.WriteLineAsync(InstallHint(stack, dir, release)).ConfigureAwait(false);
    }

    /// <summary>
    /// The commands that put <paramref name="release"/> on the host: copy the units, reload systemd, stop and remove
    /// what the stack no longer has, and restart only what changed. When the release restarts one of the app's own
    /// units, the restart and then the resume pod run only after the drain pod exits 0 (Trax.Docs/adr/0065):
    /// systemd stops a unit before anything in it could drain.
    /// </summary>
    internal static string InstallHint(PodmanStack stack, string dir, PodmanStack.Release release)
    {
        var lines = new List<string>
        {
            "Install and start it on this host:",
            $"  mkdir -p ~/.config/containers/systemd && cp {dir}/*.kube {dir}/*.network "
                + "~/.config/containers/systemd/",
        };
        if (release.Removed.Count > 0)
            lines.Add(
                "  systemctl --user stop "
                    + string.Join(' ', release.Removed.Select(u => $"{u}.service"))
                    + " && rm "
                    + string.Join(
                        ' ',
                        release.Removed.Select(u => $"~/.config/containers/systemd/{u}.kube")
                    )
            );
        lines.Add("  systemctl --user daemon-reload");
        var units = string.Join(' ', release.Restart.Select(u => $"{u}.service"));
        var restart = release.RecreateNetwork
            ? $"systemctl --user stop {units} && {PodmanTarget.Podman} network rm -f {stack.Name} && "
                + $"systemctl --user restart {stack.Name}-network.service {units}"
            : $"systemctl --user restart {units}";
        // The new proxy secret goes live only in the step that restarts its readers, so a drain that refuses, or a
        // unit that restarts on its own before the install, leaves them all on the value they run with.
        if (RotatesProxySecret(stack, release))
            restart =
                $"mv -f {PodmanTarget.NextProxySecretPath(stack.SecretPath)} "
                + $"{PodmanTarget.ProxySecretPath(stack.SecretPath)} && {restart}";
        if (release.Restart.Count > 0 && release.Drain)
            lines.AddRange(DrainLines(stack, dir, restart));
        else if (release.Restart.Count > 0)
            lines.Add($"  {restart}");
        var kept = stack.Units.Except(release.Restart, StringComparer.Ordinal).ToList();
        if (release.Restart.Count == 0)
            lines.Add("Nothing changed: every unit keeps running.");
        else
        {
            if (kept.Count > 0)
                lines.Add($"Unchanged, left running: {string.Join(", ", kept)}.");
            if (release.RecreateNetwork)
                lines.Add(
                    "The network changed, and podman keeps a network that exists as it was, so the restart stops "
                        + "every unit, removes the network and creates it again before starting them."
                );
            lines.Add(
                "Each restarted service stops before its new version starts, so it is down for that moment; for no "
                    + "downtime, deploy to a cluster."
            );
        }
        return string.Join('\n', lines);
    }

    /// <summary>
    /// Whether <paramref name="release"/> restarts a unit that plays the tailnet proxy secret, which is when a deploy
    /// writes a new one: one the release does not restart would read it only when it next restarts on its own, apart
    /// from its peer.
    /// </summary>
    internal static bool RotatesProxySecret(PodmanStack stack, PodmanStack.Release release)
    {
        if (stack.ProxySecretName is null)
            return false;
        var play = $"kube play --replace {PodmanTarget.ProxySecretPath(stack.SecretPath)}\n";
        return stack.Files.Any(f =>
            f.Path.EndsWith(".kube", StringComparison.Ordinal)
            && release.Restart.Contains(f.Path[..^".kube".Length], StringComparer.Ordinal)
            && f.Content.Contains(play, StringComparison.Ordinal)
        );
    }

    /// <summary>
    /// The lines of a release that restarts one of the app's own units: the migrate pod, the drain pod once the
    /// migration exits 0, then the restart and the resume pod once the drain exits 0, and what to do when either
    /// refuses. The migration runs first, as on every other target, so the drain runs on the schema it was built
    /// for; the migrator unit's own migration then finds nothing to do.
    /// </summary>
    private static List<string> DrainLines(PodmanStack stack, string dir, string restart)
    {
        var migrate =
            $"{stack.Name}-{KubernetesTarget.MigrateName}-pod-{KubernetesTarget.MigrateName}";
        var drain = $"{stack.Name}-{KubernetesTarget.DrainName}-pod-{KubernetesTarget.DrainName}";
        var resume =
            $"{stack.Name}-{KubernetesTarget.ResumeName}-pod-{KubernetesTarget.ResumeName}";
        string Play(string kind) =>
            $"{PodmanTarget.Podman} kube play --replace --userns=nomap --network {stack.Name} "
            + Path.Combine(dir, $"{stack.Name}-{kind}.yaml");
        // A pod held to the migrator's egress keeps its sidecar serving after the drain or the resume exits, so
        // each is stopped once its container is done; a pod with none has stopped already.
        string Stop(string kind) =>
            $"{PodmanTarget.Podman} pod stop --ignore -t 10 {stack.Name}-{kind}-pod >/dev/null";
        return
        [
            // The resume ends the drain this release set, so it runs only when the drain exited 0: a failed migration
            // drained nothing, and a refused drain ended its own or left another actor's in place.
            $"  {PodmanTarget.PlaySecret(stack.SecretPath, stack.SecretPath)} && {Play(KubernetesTarget.MigrateName)} "
                + $"&& test \"$({PodmanTarget.Podman} wait {migrate})\" = 0 && {Play(KubernetesTarget.DrainName)} "
                + $"&& test \"$({PodmanTarget.Podman} wait {drain})\" = 0 && {{ {restart}; "
                + $"{Play(KubernetesTarget.ResumeName)} && {PodmanTarget.Podman} wait {resume} >/dev/null; }}; "
                + $"{Stop(KubernetesTarget.MigrateName)}; {Stop(KubernetesTarget.DrainName)}; "
                + Stop(KubernetesTarget.ResumeName),
            "The migration runs first, then the drain stops every host starting new work and waits for what is "
                + "busy; the restart, then the end of the drain, run only once both exit 0. A failed migration stops there: "
                + $"'{PodmanTarget.Podman} logs {migrate}' says why. Past its timeout it ends itself and '{PodmanTarget.Podman} logs {drain}' "
                + "lists what was still busy: let it finish, or deploy again with --force to restart anyway.",
        ];
    }

    /// <summary>Writes <paramref name="content"/> where only this user can read it: the folder 0700, the file 0600.</summary>
    private static async Task WritePrivateAsync(string path, string content, CancellationToken ct)
    {
        var folder = Path.GetDirectoryName(path).NotNull();
        Directory.CreateDirectory(folder);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(
                folder,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
            );
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        var stream = new FileStream(path, options);
        await using (stream.ConfigureAwait(false))
        {
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            var writer = new StreamWriter(stream);
            await using (writer.ConfigureAwait(false))
                await writer.WriteAsync(content.AsMemory(), ct).ConfigureAwait(false);
        }
    }

    private static string Namespace(DeployFile file, string environment) =>
        KubernetesTarget.NamespaceName(file, environment, file.Environment(environment));

    // An OperationCanceledException with ct not cancelled is a timeout (an HTTP client's), reported like any failure.
    private static async Task<int> GuardAsync(
        TextWriter stderr,
        CancellationToken ct,
        Func<Task> action
    )
    {
        try
        {
            await action().ConfigureAwait(false);
            return 0;
        }
        catch (Exception ex)
            when (DeployCommand.Reported(ex)
                || ex
                    is k8s.Exceptions.KubeConfigException
                        or k8s.Exceptions.KubernetesClientException
                        or HttpRequestException
                || (ex is OperationCanceledException && !ct.IsCancellationRequested)
            )
        {
            await stderr.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return 1;
        }
        catch (k8s.Autorest.HttpOperationException ex)
        {
            await stderr
                .WriteLineAsync(
                    $"The cluster refused: {ex.Response.StatusCode} {ex.Response.Content}".TrimEnd()
                )
                .ConfigureAwait(false);
            return 1;
        }
    }
}
