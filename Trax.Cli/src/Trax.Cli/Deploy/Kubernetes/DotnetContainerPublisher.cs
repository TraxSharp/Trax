using System.Diagnostics;

namespace Trax.Cli.Deploy.Kubernetes;

/// <summary>
/// Builds a service's image with <c>dotnet publish -t:PublishContainer</c> for linux-x64, from a locked restore
/// (<see cref="LockedPublish"/>): pushed to the registry when one is named, with whatever login docker or podman
/// holds for it, else loaded into the local container runtime. A push reports the digest of the manifest it pushed
/// (the SDK's <c>GeneratedContainerDigest</c>), so the manifests can name the image by what it is rather than by a
/// tag anyone with push access to the registry could move.
/// </summary>
internal sealed class DotnetContainerPublisher : IContainerImagePublisher
{
    /// <summary>The property <c>-t:PublishContainer</c> sets to the digest of the manifest it wrote.</summary>
    internal const string DigestProperty = "GeneratedContainerDigest";

    public async Task<string?> PublishAsync(
        string projectPath,
        string? registry,
        string repository,
        string tag,
        string? localRuntime = null
    )
    {
        var output = await LockedPublish
            .RunAsync(
                LockedPublish.Restore(projectPath),
                StartInfo(projectPath, registry, repository, tag, localRuntime),
                $"{repository}:{tag}"
            )
            .ConfigureAwait(false);
        return registry is null ? null : Digest(output, $"{repository}:{tag}");
    }

    /// <summary>
    /// The digest a publish run with <c>-getProperty</c> printed, which is all it prints. Throws when it printed
    /// anything else, since the deploy would otherwise fall back to a tag without saying so.
    /// </summary>
    internal static string Digest(string output, string what)
    {
        var digest = output.Trim();
        return IsDigest(digest)
            ? digest
            : throw new InvalidOperationException(
                $"Publishing {what} pushed it but reported no image digest ({DigestProperty}), so the manifests "
                    + $"cannot name it by digest. The publish printed: '{digest}'."
            );
    }

    public async Task<string> UserAsync(string image, string localRuntime)
    {
        var psi = new ProcessStartInfo(localRuntime) { UseShellExecute = false };
        foreach (var arg in new[] { "image", "inspect", "--format", "{{.Config.User}}", image })
            psi.ArgumentList.Add(arg);
        var (exit, stdout, stderr) = await ChildProcess.RunAsync(psi).ConfigureAwait(false);
        return exit == 0
            ? stdout.Trim()
            : throw new InvalidOperationException(
                $"Could not read the user {image} runs as from {localRuntime}: {stderr.Trim()}"
            );
    }

    /// <summary>
    /// The SDK's name for a local container runtime. It accepts only <c>Docker</c> and <c>Podman</c>, case and all
    /// (CONTAINER2002 otherwise), where trax.deploy.json writes them in lower case.
    /// </summary>
    internal static string LocalRegistry(string runtime) =>
        runtime switch
        {
            DeployEnvironment.Podman => "Podman",
            DeployEnvironment.Docker => "Docker",
            _ => throw new InvalidOperationException(
                $"'{runtime}' is not a container runtime the .NET SDK loads images into. Use podman or docker."
            ),
        };

    /// <summary>Whether <paramref name="value"/> is <c>sha256:</c> and 64 lower-case hex digits.</summary>
    internal static bool IsDigest(string value) =>
        value.Length == 71
        && value.StartsWith("sha256:", StringComparison.Ordinal)
        && value[7..].All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));

    internal static ProcessStartInfo StartInfo(
        string projectPath,
        string? registry,
        string repository,
        string tag,
        string? localRuntime = null
    )
    {
        var psi = LockedPublish.Publish(projectPath);
        string[] args =
        [
            "-t:PublishContainer",
            $"-p:ContainerRuntimeIdentifier={LockedPublish.Runtime}",
            $"-p:ContainerImageTags={tag}",
        ];
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);
        if (registry is null)
        {
            psi.ArgumentList.Add($"-p:ContainerRepository={repository}");
            // The SDK loads into docker when it finds one; a podman environment's units read podman's store.
            if (localRuntime is not null)
                psi.ArgumentList.Add($"-p:LocalRegistry={LocalRegistry(localRuntime)}");
        }
        else
        {
            // ghcr.io/acme is the registry ghcr.io and the repository acme/<image>.
            var slash = registry.IndexOf('/', StringComparison.Ordinal);
            psi.ArgumentList.Add(
                $"-p:ContainerRegistry={(slash < 0 ? registry : registry[..slash])}"
            );
            psi.ArgumentList.Add(
                $"-p:ContainerRepository={(slash < 0 ? "" : registry[(slash + 1)..] + "/")}{repository}"
            );
            // Prints the pushed manifest's digest, and nothing else, once the publish has run.
            psi.ArgumentList.Add($"-getProperty:{DigestProperty}");
        }
        return psi;
    }
}
