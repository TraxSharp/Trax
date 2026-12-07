using AwesomeAssertions;
using k8s.Models;
using Trax.Cli.Deploy;
using Trax.Cli.Deploy.Kubernetes;

namespace Trax.Cli.Tests.UnitTests;

/// <summary>
/// A kubernetes deploy that pushes to a registry runs each image by the digest its push reported, not by its tag,
/// which anyone who may push to the registry could move. Images loaded into the local runtime have no registry digest
/// and keep their tag.
/// </summary>
public class KubernetesImageDigestTests
{
    private const string Tag = "20261204-120000-abc";
    private const string Digest = KubernetesDeployerTests.FakeImages.FakeDigest;

    [Test]
    public void A_push_asks_the_sdk_for_the_digest_and_a_local_build_does_not()
    {
        DotnetContainerPublisher
            .StartInfo("/src/Orders/Orders.csproj", "ghcr.io/acme", "orders-hub", Tag)
            .ArgumentList.Should()
            .Contain("-getProperty:GeneratedContainerDigest");
        DotnetContainerPublisher
            .StartInfo("/src/Orders/Orders.csproj", registry: null, "orders-hub", Tag, "podman")
            .ArgumentList.Should()
            .NotContain(a => a.StartsWith("-getProperty", StringComparison.Ordinal));
    }

    [Test]
    public void The_digest_is_what_the_publish_printed_and_anything_else_is_refused()
    {
        DotnetContainerPublisher.Digest($"{Digest}\n", "orders-hub:t").Should().Be(Digest);

        var act = () => DotnetContainerPublisher.Digest("", "orders-hub:t");
        act.Should()
            .Throw<InvalidOperationException>()
            .WithMessage("*orders-hub:t*no image digest*");
        DotnetContainerPublisher.IsDigest("sha256:ABC").Should().BeFalse();
    }

    private static async Task<KubernetesDeployerTests.FakeCluster> DeployAsync(string? registry)
    {
        var cluster = new KubernetesDeployerTests.FakeCluster
        {
            SecretKeys = ["POSTGRES_PASSWORD", "Stripe__ApiKey"],
        };
        var file = DeployKubernetesTests.File_();
        file.Environments["staging"].Registry = registry;
        await new KubernetesDeployer(cluster, new KubernetesDeployerTests.FakeImages(), _ => { })
            .DeployAsync(
                file,
                "/src/trax.deploy.json",
                "staging",
                DeployKubernetesTests.Exports(),
                Tag,
                CancellationToken.None
            )
            .ConfigureAwait(false);
        return cluster;
    }

    private static IEnumerable<string> Images(KubernetesDeployerTests.FakeCluster cluster) =>
        cluster
            .Applied.OfType<V1Deployment>()
            .Where(d => d.Metadata.Name is "hub" or "worker" or "reports")
            .SelectMany(d => d.Spec.Template.Spec.Containers)
            .Where(c => c.Name is "hub" or "worker" or "reports")
            .Select(c => c.Image)
            .Concat(
                cluster.Jobs.SelectMany(j => j.Spec.Template.Spec.Containers).Select(c => c.Image)
            );

    [Test]
    public async Task A_pushed_image_runs_by_its_digest()
    {
        var cluster = await DeployAsync("ghcr.io/acme").ConfigureAwait(false);

        var images = Images(cluster).ToList();
        images.Should().NotBeEmpty();
        images.Should().OnlyContain(i => i.EndsWith($"@{Digest}", StringComparison.Ordinal));
        images.Should().Contain($"ghcr.io/acme/orders-hub@{Digest}");
    }

    [Test]
    public async Task An_image_loaded_locally_keeps_its_tag()
    {
        var cluster = await DeployAsync(registry: null).ConfigureAwait(false);

        Images(cluster).Should().OnlyContain(i => i.EndsWith($":{Tag}", StringComparison.Ordinal));
    }
}
