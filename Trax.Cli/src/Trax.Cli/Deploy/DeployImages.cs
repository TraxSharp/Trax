using System.Reflection;

namespace Trax.Cli.Deploy;

/// <summary>
/// The images trax deploy runs beside the app, as <c>Deploy/Images/Dockerfile</c> pins them: each by the
/// digest of its multi-arch index, so two deploys of one file run one image on any host. The build copies each pin
/// into the assembly's metadata (<c>PinDeployImages</c> in the project file) and Dependabot bumps the file, so it is the
/// one place any of them is named.
/// </summary>
internal static class DeployImages
{
    /// <summary>The prefix of the assembly metadata key each pin is written under, followed by its stage name.</summary>
    public const string MetadataKeyPrefix = "TraxDeployImage.";

    /// <summary>Postgres 17, for the database a compose, podman or try environment runs.</summary>
    public static string Postgres => Pin("postgres");

    /// <summary>RabbitMQ 4, for the broker a compose, podman or try environment runs when a host connects to one.</summary>
    public static string RabbitMq => Pin("rabbitmq");

    /// <summary>
    /// Caddy, for a tailnet exposure's edge on a cluster and under podman. Its binary carries only a permitted
    /// capability, so it runs with every one dropped.
    /// </summary>
    public static string Caddy => Pin("caddy");

    /// <summary>Tailscale, for a tailnet exposure's sidecar under podman.</summary>
    public static string Tailscale => Pin("tailscale");

    private static string Pin(string stage) =>
        typeof(DeployImages)
            .Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a =>
                string.Equals(a.Key, MetadataKeyPrefix + stage, StringComparison.Ordinal)
            )
            ?.Value
            is { Length: > 0 } image
            ? image
            : throw new InvalidOperationException(
                $"This trax was built without a pinned '{stage}' image (Deploy/Images/Dockerfile)."
            );
}
