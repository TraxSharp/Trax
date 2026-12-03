using AwesomeAssertions;
using Trax.Cli.Commands;
using Trax.Cli.Deploy.Kubernetes;

namespace Trax.Cli.Tests.UnitTests;

/// <summary>
/// The app's network keeps other containers out where podman's network backend can: netavark 1.7 and later isolate a
/// network from every other with <c>isolate=strict</c> (measured on podman 5.7 with netavark 1.16 and podman 6.2 with
/// netavark 2.1). Netavark before 1.7 (podman 4.9 on Ubuntu 24.04 has 1.4) refuses <c>strict</c> when a container
/// starts, and its <c>isolate=true</c> separates the network only from other networks that set it, which every other
/// Trax stack does; a container on a network without it still reaches the app, and the deploy says so.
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
}
