using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Trax.Effect.Data.Postgres.Utils;

/// <summary>
/// Logs, as the host starts, that <c>UsePostgres</c> reaches a server off this machine without a
/// verified TLS connection because the host opted out (Trax.Effect ADR 0024).
/// </summary>
/// <remarks>
/// It logs from a hosted service rather than where the data source is built: a logger provider
/// that writes to the database (<c>AddDataContextLogging</c>) is built from the data source, so
/// asking for the logger factory there waits on itself.
/// </remarks>
internal sealed class InsecurePostgresTransportWarning(
    ILogger<InsecurePostgresTransportWarning> logger,
    IReadOnlyList<string> hosts
) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        logger.LogWarning(
            "Postgres server {Hosts} is reached without a verified TLS connection "
                + "(AllowInsecurePostgresTransport or {Variable}): its password and every run's "
                + "data cross the network unprotected.",
            string.Join(", ", hosts),
            PostgresTransport.Variable
        );
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
