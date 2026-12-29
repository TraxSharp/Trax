using AwesomeAssertions;
using Trax.Cli.Commands;
using Trax.Cli.Deploy;
using Trax.Cli.Deploy.Kubernetes;

namespace Trax.Cli.Tests.UnitTests;

/// <summary>
/// The app's network keeps other containers out where podman's network backend can: netavark 1.7 and later isolate a
/// network from every other with <c>isolate=strict</c> (measured on podman 5.7 with netavark 1.16 and podman 6.2 with
/// netavark 2.1). Netavark before 1.7 (podman 4.9 on Ubuntu 24.04 has 1.4) refuses <c>strict</c> when a container
/// starts, and its <c>isolate=true</c> separates the network only from other networks that set it, which every other
/// Trax stack does; a container on a network without it still reaches the app. A try environment deploys and says so;
/// a production one refuses unless its <c>acceptUnenforced</c> names <c>network-isolation</c>. Podman keeps a network
/// that exists as it was, so a release whose network changed removes it and creates it again.
/// </summary>
public partial class DeployPodmanTests
{
    [Test]
    public void The_apps_network_is_isolated_from_every_other_by_default()
    {
        Files(Render())["orders-home.network"]
            .Should()
            .Contain("[Network]\nNetworkName=orders-home\nOptions=isolate=strict\n");
    }

    [TestCase("netavark 2.1.0", "strict")]
    [TestCase("netavark 1.16.1", "strict")]
    [TestCase("netavark 1.7.0", "strict")]
    [TestCase("netavark 1.6.9", "true")]
    [TestCase("netavark 1.4.0", "true")]
    [TestCase("cni 1.1.2", "true")]
    [TestCase("", "true")]
    public void The_isolation_is_the_strongest_the_network_backend_takes(
        string backend,
        string isolate
    )
    {
        PodmanTarget.Isolation(backend).Should().Be(isolate);
    }

    [Test]
    public async Task A_deploy_on_an_old_network_backend_writes_what_it_takes_and_says_what_it_does_not_separate()
    {
        DeployKubernetesCommands.NetworkBackend = () => Task.FromResult("netavark 1.4.0");
        var path = await WriteAsync(File_()).ConfigureAwait(false);
        await File.WriteAllTextAsync(
                Path.Combine(_dir, ".env"),
                "POSTGRES_PASSWORD=pg\nStripe__ApiKey=sk\n"
            )
            .ConfigureAwait(false);
        using var stdout = new StringWriter();

        var exit = await DeployAsync(path, stdout).ConfigureAwait(false);

        exit.Should().Be(0, stdout.ToString());
        (
            await File.ReadAllTextAsync(
                    Path.Combine(_dir, ".trax", "deploy", "podman", Stack, $"{Stack}.network")
                )
                .ConfigureAwait(false)
        )
            .Should()
            .Contain("Options=isolate=true\n");
        stdout
            .ToString()
            .Should()
            .Contain("netavark 1.4.0")
            .And.Contain("isolate=strict")
            .And.Contain("a container on podman's default network");
    }

    private static DeployFile Production(params string[] accepted)
    {
        var file = DeployProductionScopesTests.Scoped(File_());
        var env = file.Environments["home"];
        env.Profile = DeployEnvironment.Production;
        env.Database = new DeployEnvironmentDatabase { Secret = "orders-db", Key = "OrdersDb" };
        env.AcceptUnenforced.AddRange(accepted);
        return file;
    }

    private async Task<string> WriteProductionAsync(params string[] accepted)
    {
        var path = await WriteAsync(Production(accepted)).ConfigureAwait(false);
        await File.WriteAllTextAsync(
                Path.Combine(_dir, ".env"),
                "OrdersDb=Host=db\nStripe__ApiKey=sk\n"
            )
            .ConfigureAwait(false);
        return path;
    }

    [Test]
    public async Task A_production_deploy_on_an_old_network_backend_is_refused_before_anything_is_built()
    {
        DeployKubernetesCommands.NetworkBackend = () => Task.FromResult("netavark 1.4.0");
        var path = await WriteProductionAsync().ConfigureAwait(false);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var exit = await DeployAsync(path, stdout, stderr).ConfigureAwait(false);

        exit.Should().Be(1, stdout.ToString());
        stderr
            .ToString()
            .Should()
            .Contain("netavark 1.4.0")
            .And.Contain("podman's default network")
            .And.Contain("\"acceptUnenforced\"")
            .And.Contain(DeployEnvironment.NetworkIsolation);
        ((KubernetesDeployerTests.FakeImages)DeployKubernetesCommands.Images)
            .Published.Should()
            .BeEmpty();
        Directory.Exists(Path.Combine(_dir, ".trax")).Should().BeFalse();
    }

    [Test]
    public async Task A_production_deploy_that_accepts_peer_isolation_writes_it_and_says_what_it_leaves_open()
    {
        DeployKubernetesCommands.NetworkBackend = () => Task.FromResult("netavark 1.4.0");
        var path = await WriteProductionAsync(DeployEnvironment.NetworkIsolation)
            .ConfigureAwait(false);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var exit = await DeployAsync(path, stdout, stderr).ConfigureAwait(false);

        exit.Should().Be(0, stderr.ToString());
        (
            await File.ReadAllTextAsync(
                    Path.Combine(_dir, ".trax", "deploy", "podman", Stack, $"{Stack}.network")
                )
                .ConfigureAwait(false)
        )
            .Should()
            .Contain("Options=isolate=true\n");
        stdout.ToString().Should().Contain("a container on podman's default network");
    }

    [Test]
    public async Task A_production_deploy_on_a_current_network_backend_needs_no_acceptance()
    {
        var path = await WriteProductionAsync().ConfigureAwait(false);
        using var stderr = new StringWriter();

        (await DeployAsync(path, TextWriter.Null, stderr).ConfigureAwait(false))
            .Should()
            .Be(0, stderr.ToString());
    }

    [Test]
    public void An_unenforced_protection_trax_does_not_know_is_refused()
    {
        var file = Production("network");

        var act = () => file.Environment("home");

        act.Should()
            .Throw<InvalidOperationException>()
            .WithMessage(
                $"*acceptUnenforced names 'network'*{DeployEnvironment.NetworkIsolation}*"
            );
    }

    [Test]
    public async Task A_plan_on_an_old_network_backend_writes_what_a_deploy_would_and_says_so()
    {
        DeployKubernetesCommands.NetworkBackend = () => Task.FromResult("netavark 1.4.0");
        var path = await WriteAsync(File_()).ConfigureAwait(false);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var exit = await DeployAwsCommands
            .PlanAsync(
                path,
                "home",
                new DeployKubernetesTests.Exporter(DeployKubernetesTests.Exports(), _dir),
                stdout,
                stderr,
                CancellationToken.None
            )
            .ConfigureAwait(false);

        exit.Should().Be(0, stderr.ToString());
        (
            await File.ReadAllTextAsync(
                    Path.Combine(_dir, ".trax", "deploy", "podman", Stack, $"{Stack}.network")
                )
                .ConfigureAwait(false)
        )
            .Should()
            .Contain(
                "Options=isolate=true\n",
                "a deploy after the plan must not see the network change"
            );
        stdout.ToString().Should().Contain("a container on podman's default network");
    }

    [Test]
    public async Task A_production_plan_on_an_old_network_backend_is_refused_as_the_deploy_would_be()
    {
        DeployKubernetesCommands.NetworkBackend = () => Task.FromResult("netavark 1.4.0");
        var path = await WriteProductionAsync().ConfigureAwait(false);
        using var stderr = new StringWriter();

        var exit = await DeployAwsCommands
            .PlanAsync(
                path,
                "home",
                new DeployKubernetesTests.Exporter(DeployKubernetesTests.Exports(), _dir),
                TextWriter.Null,
                stderr,
                CancellationToken.None
            )
            .ConfigureAwait(false);

        exit.Should().Be(1);
        stderr.ToString().Should().Contain(DeployEnvironment.NetworkIsolation);
    }

    [Test]
    public void A_release_whose_network_changed_removes_the_network_after_the_drain_and_creates_it_again()
    {
        var before = Files(
            PodmanTarget.Render(
                File_(),
                "home",
                DeployKubernetesTests.Exports(),
                Tag,
                Dir,
                SecretPath,
                isolate: PodmanTarget.PeerIsolation
            )
        );
        var stack = Render();

        var release = stack.ReleaseFrom(before, secretsChanged: false);
        var hint = DeployKubernetesCommands.InstallHint(stack, Dir, release);

        release.RecreateNetwork.Should().BeTrue();
        var units = string.Join(' ', stack.Units.Select(u => $"{u}.service"));
        var recreate =
            $"systemctl --user stop {units} && {PodmanTarget.Podman} network rm -f {Stack} && "
            + $"systemctl --user restart {Stack}-network.service {units}";
        hint.Should().Contain(recreate).And.Contain("podman keeps a network that exists as it was");
        hint.IndexOf(recreate, StringComparison.Ordinal)
            .Should()
            .BeGreaterThan(
                hint.IndexOf(
                    $"{PodmanTarget.Podman} wait {Stack}-drain-pod-drain",
                    StringComparison.Ordinal
                ),
                "the old network goes only once the drain has exited 0"
            );
    }

    [Test]
    public void A_first_release_or_one_whose_network_is_as_it_was_leaves_the_network_alone()
    {
        var stack = Render();

        stack
            .ReleaseFrom(
                new Dictionary<string, string>(StringComparer.Ordinal),
                secretsChanged: true
            )
            .RecreateNetwork.Should()
            .BeFalse();
        var release = stack.ReleaseFrom(Files(stack), secretsChanged: true);
        release.RecreateNetwork.Should().BeFalse();
        DeployKubernetesCommands.InstallHint(stack, Dir, release).Should().NotContain("network rm");
    }
}
