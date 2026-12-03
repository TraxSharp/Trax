using AwesomeAssertions;
using Trax.Cli.Commands;
using Trax.Cli.Deploy.Kubernetes;

namespace Trax.Cli.Tests.UnitTests;

/// <summary>
/// The rules let the egress uid out. On Kubernetes and compose the sidecar sees the app's processes and refuses to
/// serve beside one that runs as it; under podman kube play the pod cannot share its PID namespace, so the sidecar
/// cannot see them, and the deploy reads the user of each held service's image instead and refuses the egress uid.
/// </summary>
public partial class DeployPodmanTests
{
    private async Task<string> HeldAsync()
    {
        var file = File_();
        file.EgressImage = DeployEgressTests.Image;
        file.Services["hub"].Egress = ["api.anthropic.com"];
        var path = await WriteAsync(file).ConfigureAwait(false);
        await File.WriteAllTextAsync(
                Path.Combine(_dir, ".env"),
                "POSTGRES_PASSWORD=pg\nStripe__ApiKey=sk\n"
            )
            .ConfigureAwait(false);
        return path;
    }

    [TestCase("61000")]
    [TestCase("61000:61000")]
    [TestCase("61000:1000")]
    public async Task A_held_service_whose_image_runs_as_the_egress_uid_is_refused(string user)
    {
        var path = await HeldAsync().ConfigureAwait(false);
        var images = (KubernetesDeployerTests.FakeImages)DeployKubernetesCommands.Images;
        images.Users["orders-hub"] = user;
        using var stderr = new StringWriter();

        var exit = await DeployAsync(path, TextWriter.Null, stderr).ConfigureAwait(false);

        exit.Should().Be(1);
        stderr
            .ToString()
            .Should()
            .Contain("'hub'")
            .And.Contain("localhost/orders-hub:")
            .And.Contain("61000")
            .And.Contain("podman");
        images.UsersRead.Should().Equal("localhost/orders-hub:" + images.Tags.Single());
        Directory.Exists(Path.Combine(_dir, ".trax")).Should().BeFalse("nothing is written");
    }

    [TestCase("app")]
    [TestCase("app:app")]
    public async Task A_held_service_whose_image_names_its_user_is_refused(string user)
    {
        var path = await HeldAsync().ConfigureAwait(false);
        ((KubernetesDeployerTests.FakeImages)DeployKubernetesCommands.Images).Users["orders-hub"] =
            user;
        using var stderr = new StringWriter();

        var exit = await DeployAsync(path, TextWriter.Null, stderr).ConfigureAwait(false);

        exit.Should().Be(1);
        stderr.ToString().Should().Contain("'hub'").And.Contain("ContainerUser");
        Directory.Exists(Path.Combine(_dir, ".trax")).Should().BeFalse("nothing is written");
    }

    [TestCase("1654")]
    [TestCase("1654:1654")]
    [TestCase("")]
    public async Task A_held_service_whose_image_runs_as_another_uid_deploys(string user)
    {
        var path = await HeldAsync().ConfigureAwait(false);
        ((KubernetesDeployerTests.FakeImages)DeployKubernetesCommands.Images).Users["orders-hub"] =
            user;
        using var stdout = new StringWriter();

        var exit = await DeployAsync(path, stdout).ConfigureAwait(false);

        exit.Should().Be(0, stdout.ToString());
    }

    [Test]
    public async Task Only_held_services_have_their_image_user_read()
    {
        var path = await HeldAsync().ConfigureAwait(false);
        var images = (KubernetesDeployerTests.FakeImages)DeployKubernetesCommands.Images;
        images.Users["orders-worker"] = "61000";

        var exit = await DeployAsync(path, TextWriter.Null).ConfigureAwait(false);

        exit.Should().Be(0);
        images.UsersRead.Should().ContainSingle().Which.Should().StartWith("localhost/orders-hub:");
    }
}
