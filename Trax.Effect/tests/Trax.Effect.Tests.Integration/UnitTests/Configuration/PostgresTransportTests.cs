using System.Collections.Concurrent;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Trax.Effect.Data.Extensions;
using Trax.Effect.Data.Postgres.Extensions;
using Trax.Effect.Data.Postgres.Utils;
using Trax.Effect.Extensions;

namespace Trax.Effect.Tests.Integration.UnitTests.Configuration;

/// <summary>
/// <c>UsePostgres</c> refuses a connection that does not verify the server's certificate
/// (<c>VerifyFull</c>, or <c>VerifyCA</c> with a root certificate) to a server that is not on this machine, unless the host opts out by name, the rule the RabbitMQ broadcaster applies to plain
/// <c>amqp://</c>.
///
/// <para>Enforces Trax.Effect/docs/adr/0024-a-postgres-server-off-this-machine-is-reached-over-verified-tls.md.</para>
/// </summary>
[TestFixture]
[Property(
    "adr",
    "docs/adr/0024-a-postgres-server-off-this-machine-is-reached-over-verified-tls.md"
)]
public class PostgresTransportTests
{
    private const string Adr =
        "docs/adr/0024-a-postgres-server-off-this-machine-is-reached-over-verified-tls.md";

    // RFC 5737 TEST-NET-1, port 1: nothing answers, so a test that connected would fail.
    private const string Remote =
        "Host=192.0.2.1;Port=1;Database=x;Username=x;Password=x;Timeout=1";

    private static readonly Func<string, string?> NoEnvironment = _ => null;

    [TestCase("Host=db.internal")]
    [TestCase("Host=db.internal;SSL Mode=Disable")]
    [TestCase("Host=db.internal;SSL Mode=Allow")]
    [TestCase("Host=db.internal;SSL Mode=Prefer")]
    [TestCase("Host=db.internal;SSL Mode=Require")]
    [TestCase("Host=db.internal:5433;SSL Mode=Require;Trust Server Certificate=true")]
    [TestCase("Host=10.0.0.5")]
    [TestCase("Host=[2001:db8::1]:5432")]
    [TestCase("Host=db.internal;SSL Mode=VerifyCA")]
    public void A_remote_server_without_a_verified_certificate_is_unverified(
        string connectionString
    ) =>
        PostgresTransport
            .UnverifiedRemoteHosts(connectionString, NoEnvironment)
            .Should()
            .HaveCount(1, Adr);

    [TestCase("Host=db.internal;SSL Mode=VerifyFull")]
    [TestCase("Host=db.internal;SSL Mode=VerifyCA;Root Certificate=/etc/trax/db-ca.pem")]
    [TestCase("Host=db.internal;sslmode=verifyfull")]
    [TestCase("Host=localhost")]
    [TestCase("Host=LOCALHOST;SSL Mode=Disable")]
    [TestCase("Host=127.0.0.1:5432")]
    [TestCase("Host=127.1.2.3")]
    [TestCase("Host=::1")]
    [TestCase("Host=[::1]:5432")]
    [TestCase("Host=/var/run/postgresql")]
    [TestCase("Host=@trax")]
    public void A_verified_or_local_connection_is_accepted(string connectionString) =>
        PostgresTransport
            .UnverifiedRemoteHosts(connectionString, NoEnvironment)
            .Should()
            .BeEmpty(Adr);

    [Test]
    public void VerifyCA_with_a_root_certificate_from_PGSSLROOTCERT_is_accepted() =>
        PostgresTransport
            .UnverifiedRemoteHosts(
                "Host=db.internal;SSL Mode=VerifyCA",
                name =>
                    string.Equals(name, "PGSSLROOTCERT", StringComparison.Ordinal)
                        ? "/etc/trax/db-ca.pem"
                        : null
            )
            .Should()
            .BeEmpty(Adr);

    [Test]
    public void Every_host_of_a_multi_host_string_is_checked() =>
        PostgresTransport
            .UnverifiedRemoteHosts("Host=localhost,replica.internal:5433", NoEnvironment)
            .Should()
            .Equal("replica.internal");

    [Test]
    public void A_host_named_only_by_PGHOST_is_checked() =>
        PostgresTransport
            .UnverifiedRemoteHosts(
                "Database=x",
                name =>
                    string.Equals(name, "PGHOST", StringComparison.Ordinal) ? "db.internal" : null
            )
            .Should()
            .Equal("db.internal");

    [Test]
    public void UsePostgres_refuses_an_unverified_remote_server_before_it_connects()
    {
        var act = () =>
            new ServiceCollection().AddTrax(trax =>
                trax.AddEffects(effects => effects.UsePostgres(Remote))
            );

        act.Should()
            .Throw<InvalidOperationException>(Adr)
            .WithMessage("*192.0.2.1*verified TLS*AllowInsecurePostgresTransport()*");
    }

    [Test]
    public void UsePostgres_accepts_it_after_AllowInsecurePostgresTransport()
    {
        var act = () =>
            new ServiceCollection().AddTrax(trax =>
                trax.AddEffects(effects =>
                    effects.SkipMigrations().AllowInsecurePostgresTransport().UsePostgres(Remote)
                )
            );

        act.Should().NotThrow(Adr);
    }

    [Test]
    public async Task The_opt_out_warning_does_not_wait_on_a_logger_that_writes_to_the_database()
    {
        // AddDataContextLogging's provider is built from the data source, so resolving the logger
        // factory builds the data source. The warning must not ask for the logger factory there.
        var services = new ServiceCollection().AddLogging();
        services.AddTrax(trax =>
            trax.AddEffects(effects =>
                effects
                    .SkipMigrations()
                    .AllowInsecurePostgresTransport()
                    .UsePostgres(Remote)
                    .AddDataContextLogging()
            )
        );
        await using var provider = services.BuildServiceProvider();

        var resolve = Task.Run(() =>
        {
            provider.GetRequiredService<ILoggerFactory>();
            return provider.GetRequiredService<NpgsqlDataSource>();
        });

        var wait = () => resolve.WaitAsync(TimeSpan.FromSeconds(20), TimeProvider.System);
        await wait.Should().NotThrowAsync(Adr);
    }

    [Test]
    public async Task The_opt_out_is_logged_as_a_warning_when_the_host_starts()
    {
        var logged = new CapturingLoggerProvider();
        var services = new ServiceCollection().AddLogging(logging => logging.AddProvider(logged));
        services.AddTrax(trax =>
            trax.AddEffects(effects =>
                effects.SkipMigrations().AllowInsecurePostgresTransport().UsePostgres(Remote)
            )
        );
        await using var provider = services.BuildServiceProvider();

        foreach (
            var hosted in provider
                .GetServices<IHostedService>()
                .OfType<InsecurePostgresTransportWarning>()
        )
            await hosted.StartAsync(CancellationToken.None);

        logged
            .Lines.Should()
            .ContainSingle(m => m.Contains("192.0.2.1", StringComparison.Ordinal), Adr);
    }

    [Test]
    public void UsePostgres_accepts_a_remote_server_over_VerifyFull()
    {
        var act = () =>
            new ServiceCollection().AddTrax(trax =>
                trax.AddEffects(effects =>
                    effects.SkipMigrations().UsePostgres(Remote + ";SSL Mode=VerifyFull")
                )
            );

        act.Should().NotThrow(Adr);
    }

    [TestCase("allow", true)]
    [TestCase(" Allow ", true)]
    [TestCase("true", false)]
    [TestCase("", false)]
    [TestCase(null, false)]
    public void The_environment_opts_out_only_with_allow(string? value, bool allowed) =>
        PostgresTransport
            .AllowedByEnvironment(name =>
                string.Equals(name, PostgresTransport.Variable, StringComparison.Ordinal)
                    ? value
                    : null
            )
            .Should()
            .Be(allowed, Adr);

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public ILogger CreateLogger(string categoryName) => new Capturing(Lines);

        public void Dispose() { }

        private sealed class Capturing(ConcurrentQueue<string> lines) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter
            ) => lines.Enqueue(formatter(state, exception));
        }
    }
}
