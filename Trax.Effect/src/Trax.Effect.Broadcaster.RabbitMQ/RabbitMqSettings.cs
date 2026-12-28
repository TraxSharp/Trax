using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace Trax.Effect.Broadcaster.RabbitMQ;

/// <summary>
/// Reads a broker from configuration: <c>ConnectionStrings:{name}</c>, or <c>{name}:Host</c> and
/// <c>{name}:Port</c>, with <c>{name}:UserName</c> and <c>{name}:Password</c> beside either.
/// </summary>
internal static class RabbitMqSettings
{
    public const int DefaultPort = 5672;

    public static (string ConnectionString, string? UserName, string? Password) Read(
        IConfiguration configuration,
        string name
    )
    {
        var section = configuration.GetSection(name);
        var connectionString = configuration.GetConnectionString(name);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            var host = section["Host"];
            if (string.IsNullOrWhiteSpace(host))
                throw new ArgumentException(
                    $"UseRabbitMq(configuration) found no broker: set ConnectionStrings:{name} to an "
                        + $"AMQP URI, or {name}:Host (with {name}:UserName and {name}:Password).",
                    nameof(configuration)
                );
            var port = DefaultPort;
            if (
                section["Port"] is { Length: > 0 } text
                && (
                    !int.TryParse(
                        text,
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out port
                    ) || port is < 1 or > 65535
                )
            )
                throw new ArgumentException(
                    $"{name}:Port is '{text}', which is not a TCP port.",
                    nameof(configuration)
                );
            connectionString = new UriBuilder("amqp", host.Trim(), port).Uri.ToString();
        }
        return (
            connectionString,
            NullIfEmpty(section["UserName"]),
            NullIfEmpty(section["Password"])
        );
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;

    /// <summary>
    /// Sets the signing keys and the transport opt-out from <c>{name}:SigningKey</c>,
    /// <c>{name}:PreviousSigningKeys</c> and <c>{name}:AllowInsecureTransport</c>, where they are
    /// set. A key is base64; the transport opt-out counts only as the word <see langword="true"/>.
    /// </summary>
    public static void ReadSigning(
        IConfiguration configuration,
        string name,
        RabbitMqBroadcasterOptions options
    )
    {
        var section = configuration.GetSection(name);
        if (section["SigningKey"] is { Length: > 0 } key)
            options.SigningKey = Decode(key, $"{name}:SigningKey", nameof(configuration));

        var previous = section.GetSection("PreviousSigningKeys");
        var texts = previous.GetChildren().Select(c => (c.Path, c.Value)).ToList();
        if (texts.Count == 0 && previous.Value is { Length: > 0 } single)
            texts.Add((previous.Path, single));
        foreach (var (path, text) in texts)
            if (!string.IsNullOrEmpty(text))
                options.PreviousSigningKeys.Add(Decode(text, path, nameof(configuration)));

        options.AllowInsecureTransport = string.Equals(
            section["AllowInsecureTransport"],
            "true",
            StringComparison.OrdinalIgnoreCase
        );
    }

    // The key itself never goes into the message.
    private static byte[] Decode(string text, string path, string parameterName)
    {
        try
        {
            return Convert.FromBase64String(text.Trim());
        }
        catch (FormatException notBase64)
        {
            throw new ArgumentException(
                $"{path} is not base64. Set it to the base64 of 32 or more random bytes "
                    + "(openssl rand -base64 32).",
                parameterName,
                notBase64
            );
        }
    }
}
