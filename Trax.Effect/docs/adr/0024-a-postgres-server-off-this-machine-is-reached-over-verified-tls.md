---
authors: [Theauxm]
areas: [auth, providers]
status: accepted
---

# A Postgres server off this machine is reached over verified TLS

`UsePostgres` refuses a connection string that does not verify the server's certificate when any
of its hosts is not on this machine (loopback, or a Unix socket), before it migrates or opens
anything. `VerifyFull` verifies it; `VerifyCA` does only with a root certificate (`Root
Certificate`, or `PGSSLROOTCERT`), because it checks the chain and not the name. A host
reaches such a server only by saying so by name: `AllowInsecurePostgresTransport()` in code, or
`TRAX_POSTGRES_INSECURE_TRANSPORT=allow` in its environment. It is the rule
[0023](./0023-a-broadcast-message-is-signed-with-a-key-every-process-shares.md) applies to plain
`amqp://`: refused at startup in every environment, loopback decided the same way, an opt-out that
names what it allows, and a warning while it is in use.

## Status

**Accepted.**

## Why this is written down

Npgsql's default SSL mode is `Prefer`: TLS if the server offers it, cleartext if it does not, and
the server's certificate never checked. A connection string that says nothing about TLS, the usual
kind, sent the password and every run's input, output and failure to whoever answered on the way.
Nobody chose that; it was what happened when the connection string left it out.

## Considered options

**Refuse only a connection string that leaves the SSL mode out, and accept any mode named in it.**
That fixes the default and nothing else: `SSL Mode=Require` encrypts without checking who
answered, so it protects against a passive reader only, and `SSL Mode=Disable` to a remote host is
the same as plain `amqp://`, which 0023 refuses even though the scheme names it.

**Warn instead of refusing, or refuse only outside Development.** Rejected for the reason 0023
gives: Trax refuses an unsafe posture at startup, and a warning on a long-running host is read by
nobody. A developer's database is on loopback, which needs nothing.

**Treat a name on the host's own network (a compose service, a cluster service) as local.** Trax
cannot tell a private network from any other by the name. The deploy tool that put the database
there can, which is what the environment variable is for.

**Accept `VerifyCA` as `VerifyFull` is accepted.** `VerifyCA` checks that the certificate chains to
a trusted CA, not that it was issued for the host. Against the system's trusted CAs that is any
publicly issued certificate, for any name. Against a root certificate the host named (its own CA,
or RDS's bundle) it is the server's CA, which is the reason to use the mode. So `VerifyCA` counts
only with a root certificate.

**A code opt-out only, as 0023 has.** Every app `trax deploy` runs on compose, podman or
Kubernetes reaches the Postgres it runs beside by name (`Host=database`), on the app's own network,
without TLS. A code-only opt-out would have made every such app change its `Program.cs` to read a
setting. The deploy tool sets the variable for the database it runs, and only for that one: a
database the app names itself, and RDS, which `trax deploy` reaches with `SSL Mode=VerifyFull`, get
nothing.

## Consequences

- Upgrading a host whose connection string reaches a remote server without `VerifyFull`, or
  `VerifyCA` with a root certificate, stops it at startup until it sets the mode or opts out. A
  host that used `VerifyCA` with no root certificate (accepted up to 1.73.0) moves to `VerifyFull`
  or names its CA. A managed Postgres that
  gives no CA to verify against (`Require` with `Trust Server Certificate`) needs the opt-out.
- The check reads the connection string only. A mode set in `configureDataSource` is not seen,
  because the migration runs on the connection string before any data source is built.
- `PGHOST` is read when the connection string names no host, and `PGSSLROOTCERT` when it names no
  root certificate; Npgsql reads both. `PGSSLMODE` is not, so a mode set
  only there is refused rather than trusted on a version of Npgsql that might ignore it.
- `DatabaseMigrator.Migrate` and `ModelBuilderExtensions.BuildDataSource`, called directly, are not
  checked: they are the host's own calls, with the host's own connection string.

## Exemplars

- `PostgresTransportTests` pins which hosts and modes are refused and accepted, that `UsePostgres`
  refuses before it connects, and both opt-outs.
- [UsePostgres: Transport security](/docs/sdk-reference/configuration/use-postgres#transport-security)
  is the rule this produces.

Not covered: nothing checks that the network an opted-out host uses is in fact private.

## Changelog

- **2026-12-04**: Recorded.
- **2026-12-08**: `VerifyCA` counts only with a root certificate.
