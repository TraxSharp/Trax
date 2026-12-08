using System.Net;
using Npgsql;

namespace Trax.Effect.Data.Postgres.Utils;

/// <summary>
/// Whether a Postgres connection string reaches its server over a verified TLS connection, which
/// <c>UsePostgres</c> requires for a server that is not on this machine unless the host opts out.
/// </summary>
/// <remarks>
/// Without a verified certificate the password and every run's input, output and failure can be read
/// or changed on the way: <c>Disable</c> sends them in cleartext, <c>Allow</c> and <c>Prefer</c>
/// (Npgsql's default) fall back to cleartext when the server offers no TLS, and <c>Require</c>
/// encrypts without checking who answered. <c>VerifyFull</c> is verified. <c>VerifyCA</c> checks the
/// chain but not the name, so it counts only with a root certificate (<c>Root Certificate</c> or
/// <c>PGSSLROOTCERT</c>) that names the server's own CA; against the system store it would accept any
/// publicly issued certificate. A server on loopback (<c>localhost</c>, 127.0.0.0/8,
/// <c>::1</c>) or a Unix socket is not reached over a network, so any mode is accepted. The host opts
/// out with <c>AllowInsecurePostgresTransport()</c> or with <see cref="Variable"/> set to
/// <see cref="AllowValue"/>, which <c>trax deploy</c> sets for the database it runs beside the app on
/// the app's own network. The same rule as the RabbitMQ broadcaster's plain <c>amqp://</c>
/// (Trax.Effect ADR 0024).
/// </remarks>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/configuration/use-postgres#transport-security">SDK reference</seealso>
public static class PostgresTransport
{
    /// <summary>
    /// The environment variable that accepts an unverified connection to a server that is not on
    /// this machine. Its one accepted value is <see cref="AllowValue"/>; any other value
    /// leaves the connection refused.
    /// </summary>
    public const string Variable = "TRAX_POSTGRES_INSECURE_TRANSPORT";

    /// <summary>The value of <see cref="Variable"/> that accepts an unverified connection.</summary>
    public const string AllowValue = "allow";

    /// <summary>
    /// The hosts in <paramref name="connectionString"/> that it reaches without a verified TLS
    /// connection: empty when its SSL mode is <c>VerifyFull</c>, or <c>VerifyCA</c> with a root
    /// certificate, or every host is on this machine.
    /// </summary>
    /// <param name="connectionString">An Npgsql connection string.</param>
    /// <param name="environment">Reads an environment variable: <c>PGHOST</c> and
    /// <c>PGSSLROOTCERT</c>, which Npgsql falls back to when the connection string names no host or
    /// root certificate. Null reads the process's.</param>
    public static IReadOnlyList<string> UnverifiedRemoteHosts(
        string connectionString,
        Func<string, string?>? environment = null
    )
    {
        environment ??= Environment.GetEnvironmentVariable;
        var builder = new NpgsqlConnectionStringBuilder(connectionString);

        // Only the connection string's own SSL mode counts: whether Npgsql reads PGSSLMODE differs
        // between versions, and accepting it here when Npgsql ignored it would pass an unverified
        // connection.
        var mode = builder.SslMode;
        if (mode is SslMode.VerifyFull)
            return [];

        // VerifyCA checks the chain, not the name: it is verified only against a CA the host named.
        if (
            mode is SslMode.VerifyCA
            && !string.IsNullOrWhiteSpace(builder.RootCertificate ?? environment("PGSSLROOTCERT"))
        )
            return [];

        var hosts = string.IsNullOrWhiteSpace(builder.Host) ? environment("PGHOST") : builder.Host;
        return (hosts ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(WithoutPort)
            .Where(host => !IsLocal(host))
            .ToList();
    }

    /// <summary>Whether <see cref="Variable"/> is set to <see cref="AllowValue"/>.</summary>
    internal static bool AllowedByEnvironment(Func<string, string?>? environment = null) =>
        string.Equals(
            (environment ?? Environment.GetEnvironmentVariable)(Variable)?.Trim(),
            AllowValue,
            StringComparison.OrdinalIgnoreCase
        );

    /// <summary>The refusal <c>UsePostgres</c> throws for <paramref name="hosts"/>.</summary>
    internal static string Refusal(IReadOnlyList<string> hosts) =>
        $"The Postgres server {string.Join(", ", hosts)} is not reached over a verified TLS "
        + "connection, so its password and every run's data could be read or changed on the way. "
        + "Set SSL Mode=VerifyFull in the connection string, with Root Certificate naming the "
        + "server's CA when it is not in the system store (VerifyCA counts only with a Root "
        + "Certificate or PGSSLROOTCERT); or, when the network to the "
        + "server is trusted, call AllowInsecurePostgresTransport() before UsePostgres, or set "
        + $"{Variable}={AllowValue}.";

    // host, host:port, [v6]:port or a bare IPv6 address.
    private static string WithoutPort(string host)
    {
        if (host.StartsWith('['))
        {
            var close = host.IndexOf(']', StringComparison.Ordinal);
            return close > 0 ? host[1..close] : host;
        }

        var colon = host.IndexOf(':', StringComparison.Ordinal);
        return colon > 0 && colon == host.LastIndexOf(':') ? host[..colon] : host;
    }

    // A Unix socket directory or abstract socket, localhost, or a loopback address.
    private static bool IsLocal(string host) =>
        host.StartsWith('/')
        || host.StartsWith('@')
        || string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
        || (IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address));
}
