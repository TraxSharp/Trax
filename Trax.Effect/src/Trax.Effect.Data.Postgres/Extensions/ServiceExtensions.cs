using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Trax.Core.Exceptions;
using Trax.Effect.Configuration.ClientExport;
using Trax.Effect.Configuration.Deploy;
using Trax.Effect.Configuration.TraxEffectBuilder;
using Trax.Effect.Data.Postgres.Services.InvokedRunListener;
using Trax.Effect.Data.Postgres.Services.NulCharacterInterceptor;
using Trax.Effect.Data.Postgres.Services.PostgresContext;
using Trax.Effect.Data.Postgres.Services.PostgresContextFactory;
using Trax.Effect.Data.Postgres.Services.QueuedWorkListener;
using Trax.Effect.Data.Postgres.Services.SnapshotNotices;
using Trax.Effect.Data.Postgres.Services.SqlDialect;
using Trax.Effect.Data.Postgres.Utils;
using Trax.Effect.Data.Services.DataContext;
using Trax.Effect.Data.Services.DataContextLoggingProvider;
using Trax.Effect.Data.Services.FeatureDbConfigurator;
using Trax.Effect.Data.Services.IDataContextFactory;
using Trax.Effect.Data.Services.InvokedRunListener;
using Trax.Effect.Data.Services.QueuedWorkListener;
using Trax.Effect.Data.Services.SnapshotNotices;
using Trax.Effect.Data.Services.SqlDialect;
using Trax.Effect.Enums;
using Trax.Effect.Extensions;
using Trax.Effect.Models;
using TraxEffectBuilder = Trax.Effect.Configuration.TraxEffectBuilder.TraxEffectBuilder;

namespace Trax.Effect.Data.Postgres.Extensions;

/// <summary>
/// Provides extension methods for configuring Trax.Effect.Data.Postgres services in the dependency injection container.
/// </summary>
/// <remarks>
/// The ServiceExtensions class contains utility methods that simplify the registration
/// of Trax.Effect.Data.Postgres services with the dependency injection system.
///
/// These extensions enable:
/// 1. Easy configuration of PostgreSQL database contexts
/// 2. Automatic database migration
/// 3. Integration with the Trax.Effect configuration system
///
/// By using these extensions, applications can easily configure and use the
/// Trax.Effect.Data.Postgres system with minimal boilerplate code.
/// </remarks>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/configuration/use-postgres">SDK reference</seealso>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/configuration/skip-migrations">SDK reference</seealso>
public static class ServiceExtensions
{
    /// <summary>
    /// Disables the automatic database migration that normally runs inside <see cref="UsePostgres(TraxEffectBuilder, string)"/>.
    /// When called before <c>UsePostgres()</c>, the schema migration step is skipped entirely.
    /// </summary>
    /// <remarks>
    /// Use this in AWS Lambda runners, serverless functions, or any environment where database
    /// migrations are managed externally (e.g., CI/CD pipelines, a dedicated migration Lambda,
    /// or the API/scheduler process on startup).
    ///
    /// Migrations can be run separately by calling <see cref="DatabaseMigrator.Migrate(string)"/> directly:
    /// <code>
    /// await DatabaseMigrator.Migrate(connectionString);
    /// </code>
    /// </remarks>
    /// <param name="builder">The effect builder.</param>
    /// <returns>The effect builder for chaining.</returns>
    public static TraxEffectBuilder SkipMigrations(this TraxEffectBuilder builder)
    {
        builder.MigrationsDisabled = true;
        return builder;
    }

    /// <summary>
    /// Lets <see cref="UsePostgres(TraxEffectBuilder, string)"/>, called after it, reach a Postgres
    /// server that is not on this machine without a verified TLS connection (an SSL mode other than
    /// <c>VerifyFull</c>, or <c>VerifyCA</c> without a root certificate).
    /// </summary>
    /// <remarks>
    /// Without it, <c>UsePostgres</c> refuses such a connection string, because the password and
    /// every run's input, output and failure would cross the network unprotected or to a server
    /// nothing checked. Call it only when the network to the server is trusted, such as a database
    /// on a private network only the app can reach. A deployment can say the same with the
    /// environment variable <see cref="PostgresTransport.Variable"/> set to
    /// <see cref="PostgresTransport.AllowValue"/>. The data source logs a warning when it is built
    /// with a connection this let through. See Trax.Effect ADR 0024.
    /// </remarks>
    /// <param name="builder">The effect builder.</param>
    /// <returns>The effect builder for chaining.</returns>
    public static TraxEffectBuilder AllowInsecurePostgresTransport(this TraxEffectBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ServiceCollection.TryAddSingleton<InsecurePostgresTransportAllowed>();
        return builder;
    }

    /// <summary>
    /// Adds PostgreSQL database support to the Trax.Effect system.
    /// </summary>
    /// <param name="configurationBuilder">The Trax.Core effect configuration builder</param>
    /// <param name="connectionString">The connection string to the PostgreSQL database</param>
    /// <returns>The configuration builder for method chaining</returns>
    /// <remarks>
    /// This method configures the Trax.Effect system to use PostgreSQL for train metadata persistence.
    /// It performs the following operations:
    ///
    /// 1. Migrates the database schema to the latest version using the DatabaseMigrator
    /// 2. Creates a data source with the necessary enum mappings
    /// 3. Registers a DbContextFactory for creating PostgresContext instances
    /// 4. Enables data context logging
    /// 5. Registers the PostgresContextProviderFactory as an IDataContextProviderFactory
    ///
    /// The PostgreSQL implementation is suitable for production environments where
    /// persistent storage and advanced database features are required.
    ///
    /// Example usage:
    /// ```csharp
    /// services.AddTrax(trax => trax
    ///     .AddEffects(effects => effects.UsePostgres("Host=localhost;Database=trax;Username=postgres;Password=password"))
    /// );
    /// ```
    /// </remarks>
    public static TraxEffectBuilderWithData UsePostgres(
        this TraxEffectBuilder configurationBuilder,
        string connectionString
    ) => configurationBuilder.UsePostgres(connectionString, configureDataSource: null);

    /// <summary>
    /// Adds PostgreSQL database support to the Trax.Effect system with custom data source configuration.
    /// </summary>
    /// <param name="configurationBuilder">The Trax.Core effect configuration builder</param>
    /// <param name="connectionString">The connection string to the PostgreSQL database</param>
    /// <param name="configureDataSource">Optional action to configure the <see cref="NpgsqlDataSourceBuilder"/>
    /// after enum mappings. Use this to tune connection pool settings, enable multiplexing, or add custom type mappings.
    /// <code>
    /// effects.UsePostgres(connectionString, dataSource =>
    ///     dataSource.ConnectionStringBuilder.MaxPoolSize = 50);
    /// </code>
    /// </param>
    /// <returns>The configuration builder for method chaining</returns>
    /// <exception cref="InvalidOperationException">
    /// The connection string reaches a server that is not on this machine without a verified
    /// certificate (an SSL mode other than <c>VerifyFull</c>, or <c>VerifyCA</c> without a root
    /// certificate), and neither <see cref="AllowInsecurePostgresTransport"/> nor
    /// <see cref="PostgresTransport.Variable"/> allows it.
    /// </exception>
    public static TraxEffectBuilderWithData UsePostgres(
        this TraxEffectBuilder configurationBuilder,
        string connectionString,
        Action<NpgsqlDataSourceBuilder>? configureDataSource
    )
    {
        var migrates = MigratesOnStart(configurationBuilder, out var export);

        // Before anything opens a connection (Trax.Effect ADR 0024).
        var insecure = CheckTransport(configurationBuilder, connectionString, export);

        if (migrates)
            DatabaseMigrator.Migrate(connectionString).Wait();

        AddDataSource(
            configurationBuilder.ServiceCollection,
            connectionString,
            configureDataSource,
            insecure
        );

        AddPostgresContext(configurationBuilder.ServiceCollection);

        // Register the PostgresContextProviderFactory
        configurationBuilder.AddEffect<IDataContextProviderFactory, PostgresContextProviderFactory>(
            toggleable: false
        );

        // The rows a run's checkpoints are stored in and resumed from (Trax.Docs/adr/0047).
        configurationBuilder.ServiceCollection.TryAddSingleton<
            Trax.Effect.Services.Checkpoints.ICheckpointRows,
            Trax.Effect.Data.Checkpoints.CheckpointRows
        >();

        // The row this host rewrites every 15 seconds, so an idle host can be told from a dead one.
        Trax.Effect.Data.Services.HostHeartbeats.HostHeartbeatService.Register(
            configurationBuilder.ServiceCollection
        );

        // Register the SQL dialect for provider-specific raw SQL
        configurationBuilder.ServiceCollection.AddSingleton<ISqlDialect, PostgresSqlDialect>();

        AddNoticeListeners(
            configurationBuilder.ServiceCollection,
            connectionString,
            configureDataSource
        );

        // Configure a feature's own DbContext, if it brings one, against this same Postgres data source, so it needs no
        // host AddDbContext call. A feature table normally ships on IDataContext instead.
        configurationBuilder.ServiceCollection.AddSingleton<ITraxFeatureDbConfigurator>(sp =>
        {
            var dataSource = sp.GetRequiredService<NpgsqlDataSource>();
            return new DelegateFeatureDbConfigurator(options => options.UseNpgsql(dataSource));
        });

        configurationBuilder.HasDatabaseProvider = true;
        configurationBuilder.HasDataProvider = true;

        var promoted =
            configurationBuilder as TraxEffectBuilderWithData
            ?? new TraxEffectBuilderWithData(configurationBuilder);
        return promoted;
    }

    // The data source is built by the container, once per service provider, so the provider that
    // owns its connection pool disposes it. A pre-built instance registered with
    // AddSingleton(instance) is never disposed by the container, and a shared one would be closed
    // under every other provider built from the same collection when the first of them is
    // disposed. Everything else resolves it from the provider rather than capturing it.
    // The opt-out warning is logged by a hosted service, never here: a logger provider that writes
    // to the database is built from this data source, so asking for the logger factory here waits
    // on itself.
    private static void AddDataSource(
        IServiceCollection services,
        string connectionString,
        Action<NpgsqlDataSourceBuilder>? configureDataSource,
        IReadOnlyList<string> insecure
    )
    {
        if (insecure.Count > 0)
            services.AddHostedService(sp => new InsecurePostgresTransportWarning(
                sp.GetRequiredService<ILogger<InsecurePostgresTransportWarning>>(),
                insecure
            ));

        services.AddSingleton(_ =>
            ModelBuilderExtensions.BuildDataSource(connectionString, configureDataSource)
        );
    }

    // Refuses an unverified connection to a server that is not on this machine, unless the host
    // opted out; returns the hosts an opt-out let through, for the warning.
    // A process that only exports opens no database, so it checks nothing.
    private static IReadOnlyList<string> CheckTransport(
        TraxEffectBuilder configurationBuilder,
        string connectionString,
        bool export
    )
    {
        if (export)
            return [];

        var hosts = PostgresTransport.UnverifiedRemoteHosts(connectionString);
        if (hosts.Count == 0)
            return hosts;

        var allowed =
            configurationBuilder.ServiceCollection.Any(d =>
                d.ServiceType == typeof(InsecurePostgresTransportAllowed)
            ) || PostgresTransport.AllowedByEnvironment();
        return allowed
            ? hosts
            : throw new InvalidOperationException(PostgresTransport.Refusal(hosts));
    }

    // Records the deploy facts, and whether this process migrates the database as it starts.
    private static bool MigratesOnStart(TraxEffectBuilder configurationBuilder, out bool export)
    {
        var services = configurationBuilder.ServiceCollection;

        // Migrate the database schema to the latest version, unless SkipMigrations() or TRAX_MIGRATIONS=skip says
        // not to; a process started with --trax-migrate always does (TraxMigrate).
        // A process started to export its client manifest opens no database, and refuses to serve if it is not
        // exporting after all (TraxClientExport).
        // The same holds for a process exporting what it needs from its deployment (TraxDeployExport), and for one
        // started only to run its startup checks (TraxCheck).
        export =
            TraxClientExport.SkipsDatabase(services)
            | TraxDeployExport.SkipsDatabase(services)
            | TraxCheck.SkipsDatabase(services);
        DeployFact.Add(services, DeployFact.Database, "postgres");
        DeployFact.Add(
            services,
            DeployFact.MigratesOnStart,
            configurationBuilder.MigrationsDisabled ? "false" : "true"
        );
        // The EF tools build the host to read a context's model, and migrate nothing: a host they
        // build skips the migration and nothing else.
        return !export && !EF.IsDesignTime && TraxMigrate.ShouldMigrate(configurationBuilder);
    }

    private static void AddPostgresContext(IServiceCollection services)
    {
        // Register the DbContextFactory
        services.AddDbContextFactory<PostgresContext>(
            (sp, options) =>
            {
                options
                    .UseNpgsql(
                        sp.GetRequiredService<NpgsqlDataSource>(),
                        o =>
                        {
                            o.MapEnum<TrainState>("train_state", "trax");
                            o.MapEnum<FailureClass>("failure_class", "trax");
                            o.MapEnum<LogLevel>("log_level", "trax");
                            o.MapEnum<ScheduleType>("schedule_type", "trax");
                            o.MapEnum<DeadLetterStatus>("dead_letter_status", "trax");
                            o.MapEnum<WorkQueueStatus>("work_queue_status", "trax");
                            o.MapEnum<MisfirePolicy>("misfire_policy", "trax");
                            o.MapEnum<JunctionRunKind>("junction_run_kind", "trax");
                            o.MapEnum<JunctionRunState>("junction_run_state", "trax");
                            o.MapEnum<SnapshotOwnerKind>("snapshot_owner_kind", "trax");
                            o.MapEnum<SnapshotTransitionKind>("snapshot_transition_kind", "trax");
                            o.MapEnum<SnapshotTransitionActor>("snapshot_transition_actor", "trax");
                        }
                    )
                    .UseLoggerFactory(new NullLoggerFactory())
                    .ConfigureWarnings(x => x.Log(CoreEventId.ManyServiceProvidersCreatedWarning))
                    .AddInterceptors(NulCharacterInterceptor.Instance);
            }
        );

        // Register PostgresContext directly for injection (created from the factory)
        services.AddScoped<IDataContext, PostgresContext>(sp =>
            sp.GetRequiredService<IDbContextFactory<PostgresContext>>().CreateDbContext()
        );
    }

    private static void AddNoticeListeners(
        IServiceCollection services,
        string connectionString,
        Action<NpgsqlDataSourceBuilder>? configureDataSource
    )
    {
        // The notice a dispatcher on any host wakes on when work is queued. Built by the container
        // so the provider that owns it disposes its data source.
        services.AddSingleton<IQueuedWorkListener>(_ => new PostgresQueuedWorkListener(
            connectionString,
            configureDataSource
        ));

        // The notice a state machine's outcome reconciler on any host wakes on when a run it waits on ends.
        services.AddSingleton<IInvokedRunListener>(_ => new PostgresInvokedRunListener(
            connectionString,
            configureDataSource
        ));

        // The notice a state-machine change listener hears for every committed write to an instance's row.
        services.AddSingleton<ISnapshotNoticeSource>(_ => new PostgresSnapshotNoticeSource(
            connectionString,
            configureDataSource
        ));
    }
}
