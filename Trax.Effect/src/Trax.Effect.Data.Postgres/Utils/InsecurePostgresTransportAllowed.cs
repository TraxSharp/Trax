namespace Trax.Effect.Data.Postgres.Utils;

/// <summary>
/// Registered by <c>AllowInsecurePostgresTransport()</c>: <c>UsePostgres</c>, called after it,
/// accepts a connection below <c>SSL Mode=VerifyCA</c> to a server that is not on this machine.
/// </summary>
internal sealed class InsecurePostgresTransportAllowed;
