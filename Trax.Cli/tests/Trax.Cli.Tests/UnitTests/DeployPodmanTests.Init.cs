using AwesomeAssertions;
using k8s;
using k8s.Models;
using Trax.Cli.Deploy.Kubernetes;

namespace Trax.Cli.Tests.UnitTests;

/// <summary>
/// A Trax container runs under podman's init, not as the first process of its PID namespace: there the kernel drops
/// the SIGABRT an unhandled exception ends in, glibc's abort falls through to an instruction that faults, and the
/// container exits 139 as if it had crashed (podman 4.9 and 6.2 alike). Under the init it exits 134, and a stop's
/// SIGTERM is passed on. kube play reads the annotation from a Deployment's own metadata, not its template's.
/// </summary>
public partial class DeployPodmanTests
{
    [Test]
    public void Every_trax_container_runs_under_podmans_init()
    {
        var file = File_();
        file.EgressImage = DeployEgressTests.Image;
        file.Services["hub"].Egress = ["api.anthropic.com"];
        var files = Files(Render(file, rabbit: true));

        foreach (
            var (path, container) in new[]
            {
                ("orders-home-hub.yaml", "hub"),
                ("orders-home-worker.yaml", "worker"),
                ("orders-home-reports.yaml", "reports"),
                ("orders-home-migrate.yaml", "migrate"),
                ("orders-home-drain.yaml", "drain"),
                ("orders-home-resume.yaml", "resume"),
            }
        )
        {
            var annotations = Annotations(files[path]);
            annotations
                .Should()
                .ContainKey($"{PodmanTarget.InitAnnotation}/{container}", path)
                .WhoseValue.Should()
                .Be("true");
            annotations
                .Keys.Should()
                .NotContain(
                    k =>
                        k.StartsWith(
                            PodmanTarget.InitAnnotation + "/egress",
                            StringComparison.Ordinal
                        ),
                    "the egress reaps its own children when it is the first process"
                );
        }
        Annotations(files["orders-home-database.yaml"])
            .Keys.Should()
            .NotContain(
                k => k.StartsWith(PodmanTarget.InitAnnotation, StringComparison.Ordinal),
                "Postgres's image has its own entrypoint"
            );
    }

    private static IDictionary<string, string> Annotations(string yaml)
    {
        foreach (var doc in yaml.Split("\n---\n"))
        {
            var body = doc[doc.IndexOf("apiVersion", StringComparison.Ordinal)..];
            if (body.Contains("kind: Deployment", StringComparison.Ordinal))
                return KubernetesYaml.Deserialize<V1Deployment>(body).Metadata.Annotations
                    ?? new Dictionary<string, string>(StringComparer.Ordinal);
            if (body.Contains("kind: Pod\n", StringComparison.Ordinal))
                return KubernetesYaml.Deserialize<V1Pod>(body).Metadata.Annotations
                    ?? new Dictionary<string, string>(StringComparer.Ordinal);
        }
        throw new InvalidOperationException("no pod in the file");
    }
}
