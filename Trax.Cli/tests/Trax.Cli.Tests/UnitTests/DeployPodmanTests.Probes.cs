using AwesomeAssertions;
using Trax.Cli.Commands;

namespace Trax.Cli.Tests.UnitTests;

/// <summary>
/// A podman deploy asks the host two things it cannot know from the file: the network backend, for the isolation it
/// writes, and the user each held service's image runs as, for the egress uid check. Either failing refuses the deploy
/// and leaves nothing written, rather than deploying with less isolation or an unchecked image.
/// </summary>
public partial class DeployPodmanTests
{
    [Test]
    public async Task A_deploy_whose_network_backend_cannot_be_read_is_refused_and_writes_nothing()
    {
        DeployKubernetesCommands.NetworkBackend = () =>
            Task.FromException<string>(
                new InvalidOperationException(
                    "Could not ask podman for its network backend: cannot connect"
                )
            );
        var path = await HeldAsync().ConfigureAwait(false);
        using var stderr = new StringWriter();

        var exit = await DeployAsync(path, TextWriter.Null, stderr).ConfigureAwait(false);

        exit.Should().Be(1);
        stderr.ToString().Should().Contain("Could not ask podman for its network backend");
        ((KubernetesDeployerTests.FakeImages)DeployKubernetesCommands.Images)
            .Published.Should()
            .BeEmpty();
        Directory.Exists(Path.Combine(_dir, ".trax")).Should().BeFalse();
    }

    [Test]
    public async Task A_held_service_whose_image_user_cannot_be_read_is_refused_and_nothing_is_written()
    {
        var path = await HeldAsync().ConfigureAwait(false);
        ((KubernetesDeployerTests.FakeImages)DeployKubernetesCommands.Images).UserFailure =
            new InvalidOperationException("Could not read the user orders-hub runs as from podman");
        using var stderr = new StringWriter();

        var exit = await DeployAsync(path, TextWriter.Null, stderr).ConfigureAwait(false);

        exit.Should().Be(1);
        stderr.ToString().Should().Contain("Could not read the user orders-hub runs as");
        Directory.Exists(Path.Combine(_dir, ".trax")).Should().BeFalse();
    }

    [Test]
    public async Task An_image_user_inspect_that_fails_throws_rather_than_reading_as_no_user()
    {
        var publisher = new Trax.Cli.Deploy.Kubernetes.DotnetContainerPublisher();

        var act = () => publisher.UserAsync("orders-hub:missing", "/bin/false");

        (await act.Should().ThrowAsync<InvalidOperationException>()).WithMessage(
            "Could not read the user orders-hub:missing runs as from /bin/false*"
        );
    }
}
