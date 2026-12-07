namespace Trax.Cli.Deploy.Kubernetes;

/// <summary>Builds a service's image, and pushes it when the environment names a registry.</summary>
internal interface IContainerImagePublisher
{
    /// <summary>
    /// Publishes <paramref name="projectPath"/> as <c>[&lt;registry&gt;/]&lt;repository&gt;:&lt;tag&gt;</c>: to
    /// <paramref name="registry"/> when there is one, else to the local container runtime, which
    /// <paramref name="localRuntime"/> names when it must be podman. Returns the digest of the manifest it pushed
    /// (<c>sha256:...</c>), which the registry names it by for good, or null when it loaded the image locally.
    /// </summary>
    Task<string?> PublishAsync(
        string projectPath,
        string? registry,
        string repository,
        string tag,
        string? localRuntime = null
    );

    /// <summary>
    /// The user <paramref name="image"/>, already in <paramref name="localRuntime"/>, runs as: its config's
    /// <c>User</c>, as written (<c>uid</c>, <c>uid:gid</c>, a name, or empty for root).
    /// </summary>
    Task<string> UserAsync(string image, string localRuntime);
}
