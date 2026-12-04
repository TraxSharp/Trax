using System.Text.Json.Nodes;
using AwesomeAssertions;
using k8s.Models;
using Trax.Cli.Deploy;
using Trax.Cli.Deploy.Aws;
using Trax.Cli.Deploy.Kubernetes;
using Trax.Core.Extensions;

namespace Trax.Cli.Tests.UnitTests;

/// <summary>
/// A service that names its <c>secrets</c> is given only those, and on AWS reads them with a role of its own allowed
/// only those: its ECS execution role, or its EKS pod role. A file in which no service names any keeps one shared role
/// allowed every secret, as before. The EKS pod roles are assumed only through Pod Identity for their own service
/// accounts in the environment's namespace on its cluster.
/// <para>Enforces <c>docs/adr/0008-deploy-hardening-never-stops-a-running-app.md</c>.</para>
/// </summary>
[Property("adr", "docs/adr/0008-deploy-hardening-never-stops-a-running-app.md")]
public class DeployScopedSecretsTests
{
    private const string Adr =
        "see cli/0008 (docs/adr/0008-deploy-hardening-never-stops-a-running-app.md)";

    private const string Tag = "20261204-120000-abc";

    private static DeployFile AwsFile(bool scoped)
    {
        var file = AwsStackTemplateTests.File_();
        file.Secrets = ["Stripe__ApiKey", "Smtp__Password"];
        if (scoped)
        {
            file.Services["hub"].Secrets = ["Stripe__ApiKey"];
            file.Services["worker"].Secrets = [];
        }
        return file;
    }

    private static JsonObject Runtime(DeployFile file) =>
        AwsStackTemplateTests.Templates(file).Runtime;

    private static JsonObject Properties(JsonObject template, string id) =>
        (JsonObject)template["Resources"].NotNull()[id].NotNull()["Properties"].NotNull();

    private static List<string> SecretNames(JsonObject template, string task) =>
        [
            .. Properties(template, $"{task}TaskDefinition")["ContainerDefinitions"]
                .NotNull()[0]
                .NotNull()["Secrets"]
                .NotNull()
                .AsArray()
                .Select(s => s.NotNull()["Name"].NotNull().GetValue<string>()),
        ];

    private static string ExecutionRoleOf(JsonObject template, string task) =>
        Properties(template, $"{task}TaskDefinition")["ExecutionRoleArn"]
            .NotNull()["Fn::GetAtt"]
            .NotNull()[0]
            .NotNull()
            .GetValue<string>();

    private static List<string> ReadableSecrets(JsonObject template, string role) =>
        [
            .. Properties(template, role)["Policies"]
                .NotNull()[0]
                .NotNull()["PolicyDocument"]
                .NotNull()["Statement"]
                .NotNull()[0]
                .NotNull()["Resource"]
                .NotNull()
                .AsArray()
                .Select(r => r.NotNull().ToJsonString()),
        ];

    [Test]
    public void Without_scoping_every_task_shares_one_execution_role_that_reads_every_secret()
    {
        var runtime = Runtime(AwsFile(scoped: false));

        foreach (var task in new[] { "Hub", "Worker", "Migrate" })
        {
            ExecutionRoleOf(runtime, task).Should().Be("TaskExecutionRole", Adr);
            SecretNames(runtime, task)
                .Should()
                .Equal("PGPASSWORD", "Stripe__ApiKey", "Smtp__Password");
        }
        ReadableSecrets(runtime, "TaskExecutionRole")
            .Should()
            .ContainSingle(r => r.Contains("orders-production/app/*", StringComparison.Ordinal));
    }

    [Test]
    public void A_service_that_names_its_secrets_gets_only_those_through_a_role_of_its_own()
    {
        var runtime = Runtime(AwsFile(scoped: true));

        SecretNames(runtime, "Hub").Should().Equal("PGPASSWORD", "Stripe__ApiKey");
        SecretNames(runtime, "Worker").Should().Equal("PGPASSWORD");
        // The migration runs the hub's image, so it is given what the hub is.
        SecretNames(runtime, "Migrate").Should().Equal("PGPASSWORD", "Stripe__ApiKey");

        ExecutionRoleOf(runtime, "Hub").Should().Be("HubExecutionRole");
        ExecutionRoleOf(runtime, "Worker").Should().Be("WorkerExecutionRole");
        ExecutionRoleOf(runtime, "Migrate").Should().Be("MigrateExecutionRole");
        runtime["Resources"].NotNull().AsObject().Should().NotContainKey("TaskExecutionRole");

        var hub = ReadableSecrets(runtime, "HubExecutionRole");
        hub.Should().HaveCount(2);
        hub.Should()
            .Contain(r =>
                r.Contains("orders-production/app/Stripe__ApiKey-??????", StringComparison.Ordinal)
            );
        hub.Should().NotContain(r => r.Contains("/app/*", StringComparison.Ordinal));
        ReadableSecrets(runtime, "WorkerExecutionRole")
            .Should()
            .ContainSingle()
            .Which.Should()
            .Contain("DatabaseSecretArn");
    }

    [Test]
    public void A_service_that_names_none_shares_the_role_beside_one_that_names_its_own()
    {
        var file = AwsFile(scoped: false);
        file.Services["worker"].Secrets = ["Smtp__Password"];
        var runtime = Runtime(file);

        ExecutionRoleOf(runtime, "Hub").Should().Be("TaskExecutionRole");
        ExecutionRoleOf(runtime, "Migrate").Should().Be("TaskExecutionRole");
        ExecutionRoleOf(runtime, "Worker").Should().Be("WorkerExecutionRole");
        SecretNames(runtime, "Worker").Should().Equal("PGPASSWORD", "Smtp__Password");
    }

    [Test]
    public async Task A_service_naming_a_secret_the_file_does_not_list_is_refused()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"trax-scoped-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(dir, "Orders"));
        try
        {
            await File.WriteAllTextAsync(
                    Path.Combine(dir, "Orders", "Orders.csproj"),
                    "<Project />"
                )
                .ConfigureAwait(false);
            var path = Path.Combine(dir, DeployFile.FileName);
            await File.WriteAllTextAsync(
                    path,
                    """
                    { "version": 2, "app": "orders", "secrets": ["Stripe__ApiKey"],
                      "services": { "hub": { "project": "Orders/Orders.csproj", "secrets": ["Smtp__Password"] } } }
                    """
                )
                .ConfigureAwait(false);

            var act = async () => await DeployFile.ReadAsync(path).ConfigureAwait(false);

            (
                await act.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false)
            ).WithMessage("*service 'hub' names secret 'Smtp__Password'*does not list*");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static DeployFile KubernetesFile()
    {
        var file = DeployKubernetesTests.File_();
        file.Secrets = ["Stripe__ApiKey", "Smtp__Password"];
        file.Services["worker"].Secrets = ["Smtp__Password"];
        file.Services["reports"].Secrets = [];
        return file;
    }

    private static List<string> SecretRefs(V1PodSpec pod, string container) =>
        [
            .. pod
                .Containers.Single(c => string.Equals(c.Name, container, StringComparison.Ordinal))
                .Env.Where(e => e.ValueFrom?.SecretKeyRef is not null)
                .Select(e => e.Name),
        ];

    [Test]
    public void On_a_cluster_each_container_references_only_its_services_secrets()
    {
        var m = KubernetesTarget.Render(
            KubernetesFile(),
            "staging",
            DeployKubernetesTests.Exports(),
            Tag
        );
        V1PodSpec Pod(string name) =>
            m
                .Services.OfType<V1Deployment>()
                .Single(d => string.Equals(d.Metadata.Name, name, StringComparison.Ordinal))
                .Spec.Template.Spec;

        SecretRefs(Pod("hub"), "hub").Should().Contain(["Stripe__ApiKey", "Smtp__Password"]);
        SecretRefs(Pod("worker"), "worker")
            .Should()
            .Contain("Smtp__Password")
            .And.NotContain("Stripe__ApiKey");
        SecretRefs(Pod("reports"), "reports")
            .Should()
            .NotContain(["Stripe__ApiKey", "Smtp__Password"]);
        // The database password still reaches every one.
        SecretRefs(Pod("reports"), "reports").Should().Contain("PGPASSWORD");
    }

    private static DeployFile EksFile()
    {
        var file = EksDeployTests.File_();
        file.Secrets = ["Stripe__ApiKey", "Smtp__Password"];
        file.Services["worker"].Secrets = ["Smtp__Password"];
        return file;
    }

    private static JsonObject EksResources() =>
        AwsStack
            .EksFoundation(EksFile(), "staging", "orders-staging", nodeSecurityGroup: null)[
                "Resources"
            ]
            .NotNull()
            .AsObject();

    private static JsonObject Trust(JsonObject resources, string role) =>
        resources[role]
            .NotNull()["Properties"]
            .NotNull()["AssumeRolePolicyDocument"]
            .NotNull()["Statement"]
            .NotNull()[0]
            .NotNull()
            .AsObject();

    [Test]
    public void On_eks_a_service_that_names_its_secrets_is_bound_to_a_pod_role_of_its_own()
    {
        var resources = EksResources();

        string RoleOf(string service) =>
            resources[$"{AwsStack.LogicalId(service)}PodIdentity"]
                .NotNull()["Properties"]
                .NotNull()["RoleArn"]
                .NotNull()["Fn::GetAtt"]
                .NotNull()[0]
                .NotNull()
                .GetValue<string>();

        RoleOf("worker").Should().Be("WorkerPodRole", Adr);
        RoleOf("hub").Should().Be("PodRole");
        RoleOf("reports").Should().Be("PodRole");
        var worker = ReadableSecrets(
            new JsonObject { ["Resources"] = resources.DeepClone() },
            "WorkerPodRole"
        );
        worker.Should().HaveCount(2);
        worker
            .Should()
            .Contain(r =>
                r.Contains("orders-staging/app/Smtp__Password-??????", StringComparison.Ordinal)
            );
        worker.Should().NotContain(r => r.Contains("/app/*", StringComparison.Ordinal));
    }

    [Test]
    public void A_pod_role_trusts_pod_identity_only_for_its_service_accounts_namespace_and_cluster()
    {
        var resources = EksResources();

        var shared = Trust(resources, "PodRole");
        shared["Principal"]
            .NotNull()["Service"]
            .NotNull()
            .GetValue<string>()
            .Should()
            .Be("pods.eks.amazonaws.com");
        var tags = shared["Condition"].NotNull()["StringEquals"].NotNull();
        tags["aws:RequestTag/eks-cluster-arn"]
            .NotNull()["Fn::Sub"]
            .NotNull()
            .GetValue<string>()
            .Should()
            .Be("arn:${AWS::Partition}:eks:${AWS::Region}:${AWS::AccountId}:cluster/apps");
        tags["aws:RequestTag/kubernetes-namespace"]
            .NotNull()
            .GetValue<string>()
            .Should()
            .Be("orders-staging");
        tags["aws:RequestTag/kubernetes-service-account"]
            .NotNull()
            .AsArray()
            .Select(a => a.NotNull().GetValue<string>())
            .Should()
            .Equal("hub", "reports");

        Trust(resources, "WorkerPodRole")["Condition"]
            .NotNull()["StringEquals"]
            .NotNull()["aws:RequestTag/kubernetes-service-account"]
            .NotNull()
            .AsArray()
            .Select(a => a.NotNull().GetValue<string>())
            .Should()
            .Equal("worker");
    }

    [Test]
    public void On_eks_a_pod_follows_secrets_manager_entries_only_for_its_services_secrets()
    {
        var target = new EksTarget(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["hub"] = "123.dkr.ecr.us-east-1.amazonaws.com/trax/orders-staging/hub:t",
                ["worker"] = "123.dkr.ecr.us-east-1.amazonaws.com/trax/orders-staging/worker:t",
                ["reports"] = "123.dkr.ecr.us-east-1.amazonaws.com/trax/orders-staging/reports:t",
            },
            "us-east-1",
            "db.example",
            "5432",
            "arn:db",
            "sg-client",
            "sg-cluster",
            PodSecurityGroups: true,
            EksDeployTests.Endpoint_
        );
        var m = KubernetesTarget.Render(
            EksFile(),
            "staging",
            EksDeployTests.Exports(),
            Tag,
            target
        );

        List<string> Followed(string name) =>
            [
                .. m
                    .Services.OfType<V1Deployment>()
                    .Single(d => string.Equals(d.Metadata.Name, name, StringComparison.Ordinal))
                    .Spec.Template.Spec.Containers.Single(c =>
                        string.Equals(c.Name, name, StringComparison.Ordinal)
                    )
                    .Env.Where(e => e.Name.EndsWith("__SecretId", StringComparison.Ordinal))
                    .Select(e => e.Value),
            ];

        Followed("worker").Should().Equal("arn:db", "orders-staging/app/Smtp__Password");
        Followed("hub")
            .Should()
            .Equal(
                "arn:db",
                "orders-staging/app/Smtp__Password",
                "orders-staging/app/Stripe__ApiKey"
            );
    }
}
