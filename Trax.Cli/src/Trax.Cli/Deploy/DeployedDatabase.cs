namespace Trax.Cli.Deploy;

/// <summary>
/// What a Trax service is given about the Postgres <c>trax deploy</c> runs beside it on compose, podman or
/// Kubernetes, which it reaches by name on the app's own network, without TLS.
/// </summary>
internal static class DeployedDatabase
{
    /// <summary>
    /// <c>PostgresTransport.Variable</c> in Trax.Effect.Data.Postgres, which the CLI does not reference: set to
    /// <see cref="AllowValue"/>, it lets <c>UsePostgres</c> reach a server that is not loopback below
    /// <c>SSL Mode=VerifyCA</c>. Set only for the database the deployment runs, never for one the app names itself or
    /// for RDS, which is reached with <c>VerifyFull</c>.
    /// </summary>
    public const string InsecureTransportVariable = "TRAX_POSTGRES_INSECURE_TRANSPORT";

    /// <summary><c>PostgresTransport.AllowValue</c>.</summary>
    public const string AllowValue = "allow";
}
