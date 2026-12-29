using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Trax.Effect.Configuration.ClientExport;
using Trax.Effect.Configuration.Deploy;
using Trax.Effect.Configuration.TraxEffectBuilder;
using Trax.Effect.Data.Services.DataContext;
using Trax.Effect.Data.Services.FeatureDbConfigurator;
using Trax.Effect.Data.Services.IDataContextFactory;
using Trax.Effect.Data.Services.QueuedWorkListener;
using Trax.Effect.Data.Services.SqlDialect;
using Trax.Effect.Data.Sqlite.Services.QueuedWorkListener;
using Trax.Effect.Data.Sqlite.Services.SqlDialect;
using Trax.Effect.Data.Sqlite.Services.SqliteContextFactory;
using Trax.Effect.Data.Sqlite.Utils;
using Trax.Effect.Extensions;
using TraxEffectBuilder = Trax.Effect.Configuration.TraxEffectBuilder.TraxEffectBuilder;

namespace Trax.Effect.Data.Sqlite.Extensions;

/// <summary>
/// Extension methods for configuring Trax.Effect with a SQLite data provider.
/// </summary>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/configuration/use-sqlite">SDK reference</seealso>
public static class ServiceExtensions
{
    /// <summary>
    /// Adds SQLite database support to the Trax.Effect system.
    /// </summary>
    /// <param name="configurationBuilder">The effect configuration builder.</param>
    /// <param name="connectionString">SQLite connection string (e.g., "Data Source=trax.db").</param>
    /// <returns>The promoted builder for chaining data-dependent extensions.</returns>
    /// <remarks>
    /// SQLite is a single-server provider: it supports full scheduling, persistence, and
    /// transactions but does not support multi-server coordination (advisory locks,
    /// FOR UPDATE SKIP LOCKED). Use Postgres for multi-server deployments.
    ///
    /// WAL mode is enabled automatically for better read/write concurrency.
    ///
    /// On Linux and macOS a database file that does not exist yet is created with mode 0600
    /// (owner read and write only) before SQLite opens it, so its <c>-wal</c> and <c>-shm</c>
    /// files get the same mode. A file that already exists keeps its mode.
    /// </remarks>
    public static TraxEffectBuilderWithData UseSqlite(
        this TraxEffectBuilder configurationBuilder,
        string connectionString
    )
    {
        // A process started to export its client manifest opens no database, and refuses to serve if it is not
        // exporting after all (TraxClientExport).
        // The same holds for a process exporting what it needs from its deployment (TraxDeployExport), and for one
        // started only to run its startup checks (TraxCheck).
        var export =
            TraxClientExport.SkipsDatabase(configurationBuilder.ServiceCollection)
            | TraxDeployExport.SkipsDatabase(configurationBuilder.ServiceCollection)
            | TraxCheck.SkipsDatabase(configurationBuilder.ServiceCollection);
        DeployFact.Add(configurationBuilder.ServiceCollection, DeployFact.Database, "sqlite");
        DeployFact.Add(
            configurationBuilder.ServiceCollection,
            DeployFact.MigratesOnStart,
            configurationBuilder.MigrationsDisabled ? "false" : "true"
        );

        if (!export)
            PrepareDatabaseAsync(configurationBuilder, connectionString).Wait();

        AddSqliteContext(configurationBuilder.ServiceCollection, connectionString);

        // Register the context provider factory
        configurationBuilder.AddEffect<IDataContextProviderFactory, SqliteContextProviderFactory>(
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

        // Register the SQL dialect
        configurationBuilder.ServiceCollection.AddSingleton<ISqlDialect, SqliteSqlDialect>();

        // Configure a feature's own DbContext, if it brings one, against this same SQLite database, so it needs no
        // host AddDbContext call. A feature table normally ships on IDataContext instead.
        configurationBuilder.ServiceCollection.AddSingleton<ITraxFeatureDbConfigurator>(
            new DelegateFeatureDbConfigurator(options => options.UseSqlite(connectionString))
        );

        configurationBuilder.HasDatabaseProvider = true;
        configurationBuilder.HasDataProvider = true;

        var promoted =
            configurationBuilder as TraxEffectBuilderWithData
            ?? new TraxEffectBuilderWithData(configurationBuilder);
        return promoted;
    }

    private static void AddSqliteContext(IServiceCollection services, string connectionString)
    {
        // The in-process notice a dispatcher in this host wakes on when a save commits queued
        // work. It watches every context the factory below builds.
        services.AddSingleton<SqliteQueuedWorkSignal>();
        services.AddSingleton<IQueuedWorkListener>(sp =>
            sp.GetRequiredService<SqliteQueuedWorkSignal>()
        );

        // Register the DbContextFactory
        services.AddDbContextFactory<Services.SqliteContext.SqliteContext>(
            (sp, options) =>
            {
                options
                    .UseSqlite(connectionString)
                    .UseLoggerFactory(new NullLoggerFactory())
                    .AddInterceptors(sp.GetRequiredService<SqliteQueuedWorkSignal>());
            }
        );

        // Register SqliteContext as scoped IDataContext (created from factory)
        services.AddScoped<IDataContext, Services.SqliteContext.SqliteContext>(sp =>
            sp.GetRequiredService<IDbContextFactory<Services.SqliteContext.SqliteContext>>()
                .CreateDbContext()
        );
    }

    // Creates a missing file owner-only, migrates it, and switches it to WAL mode, before anything
    // is registered.
    private static async Task PrepareDatabaseAsync(
        TraxEffectBuilder configurationBuilder,
        string connectionString
    )
    {
        // SQLite would create the file with the process's umask, and its -wal and -shm files with
        // the same mode.
        await SqliteDatabaseFile.CreateOwnerOnlyAsync(connectionString).ConfigureAwait(false);

        // Run migrations unless SkipMigrations() or TRAX_MIGRATIONS=skip says not to; a process
        // started with --trax-migrate always does (TraxMigrate). A host the EF tools build, to read
        // a context's model, does not.
        if (!EF.IsDesignTime && TraxMigrate.ShouldMigrate(configurationBuilder))
            await DatabaseMigrator.Migrate(connectionString).ConfigureAwait(false);

        // Enable WAL mode for better concurrent read/write performance
        var connection = new SqliteConnection(connectionString);
        await using (connection.ConfigureAwait(false))
        {
            await connection.OpenAsync().ConfigureAwait(false);
            var command = connection.CreateCommand();
            await using (command.ConfigureAwait(false))
            {
                command.CommandText = "PRAGMA journal_mode=WAL;";
                await command.ExecuteNonQueryAsync().ConfigureAwait(false);
            }
        }
    }
}
