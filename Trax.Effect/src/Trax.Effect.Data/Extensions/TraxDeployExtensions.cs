using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Trax.Effect.Configuration.Deploy;
using Trax.Effect.Configuration.TraxEffectBuilder;
using Trax.Effect.Data.Services.DeployMigration;
using Trax.Effect.Data.Services.Drain;

namespace Trax.Effect.Data.Extensions;

/// <summary>
/// What a host does when a deployment starts it to migrate the database (<c>--trax-migrate</c>) rather than to serve.
/// </summary>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/configuration/trax-migrate">SDK reference</seealso>
public static class TraxDeployExtensions
{
    /// <summary>
    /// Has a process started with <c>--trax-migrate</c> bring <typeparamref name="TContext"/> up to date as well as
    /// Trax's own schema: its pending EF migrations are applied, or, when it has none, its missing tables are created
    /// the way <c>EnsureSchemaCreatedAsync</c> creates them. A host that serves does nothing with it.
    /// </summary>
    /// <typeparam name="TContext">
    /// A context registered with <c>AddDbContextFactory</c> or <c>AddDomainDataContext</c>.
    /// </typeparam>
    /// <param name="builder">The effect builder, after its data provider.</param>
    /// <returns>The same builder, for chaining.</returns>
    public static TraxEffectBuilderWithData MigrateOnDeploy<TContext>(
        this TraxEffectBuilderWithData builder
    )
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ServiceCollection.TryAddEnumerable(
            ServiceDescriptor.Singleton<IDeployMigration, DeployMigration<TContext>>()
        );
        return builder;
    }

    /// <summary>
    /// Has a process started with <c>--trax-migrate</c> bring <typeparamref name="TContext"/> up to date, as
    /// <see cref="MigrateOnDeploy{TContext}"/> does, and with <paramref name="atStartInDevelopment"/> also a
    /// Development host as it starts.
    /// </summary>
    /// <typeparam name="TContext">
    /// A context registered with <c>AddDbContextFactory</c> or <c>AddDomainDataContext</c>.
    /// </typeparam>
    /// <param name="builder">The effect builder, after its data provider.</param>
    /// <param name="atStartInDevelopment">
    /// Whether a host whose environment is Development applies the context's pending migrations (or creates its
    /// missing tables, when it has none) as it starts, before any hosted service starts and before it serves.
    /// Outside Development, or with no host environment, nothing happens at start: the deployment's migrate step does
    /// it. A process started to export its client manifest or its deploy manifest opens no database either way.
    /// </param>
    /// <returns>The same builder, for chaining.</returns>
    public static TraxEffectBuilderWithData Migrate<TContext>(
        this TraxEffectBuilderWithData builder,
        bool atStartInDevelopment
    )
        where TContext : DbContext
    {
        builder.MigrateOnDeploy<TContext>();
        if (atStartInDevelopment)
            builder.ServiceCollection.TryAddEnumerable(
                ServiceDescriptor.Singleton<IHostedService, DevelopmentMigration<TContext>>()
            );
        return builder;
    }

    /// <summary>
    /// Runs the host, as <c>host.RunAsync()</c> does, unless the process was started with
    /// <c>--trax-export-deploy &lt;path&gt;</c>, which runs the host's startup checks, writes its
    /// <see cref="DeployManifest"/> to the path and returns without serving; with <c>--trax-check</c>, which runs the
    /// same checks and returns without serving, so a refusal ends the process non-zero with its message (see
    /// <see cref="TraxCheck"/>); with <c>--trax-drain [timeout]</c>, which
    /// stops every host sharing the database from starting new work and waits for what is busy (see
    /// <see cref="TraxDrain"/>), or <c>--trax-resume</c>, which ends that (a drain that refuses logs why, disposes the
    /// host and throws, so the process ends non-zero whatever <c>Main</c> returns); or with <c>--trax-migrate</c>. Then
    /// Trax's schema has already been migrated while services were registered; this applies the migrations of every
    /// context named with <see cref="MigrateOnDeploy{TContext}"/>, in the order they were named, logs what each did,
    /// and returns without starting the host, so no hosted service runs and nothing listens.
    /// </summary>
    /// <param name="host">The built host.</param>
    /// <param name="args">
    /// The process's arguments. A flag counts when it is in these or in the process's own command line, so a host
    /// handed fewer arguments than it was started with still exits rather than serving; null reads only the command
    /// line.
    /// </param>
    /// <param name="cancellationToken">Stops the host, or the migration.</param>
    public static async Task RunTraxAsync(
        this IHost host,
        string[]? args = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(host);
        await host.RunTraxAsync(
                args,
                TraxDeployExport.Path,
                TraxMigrate.Requested,
                cancellationToken,
                Environment.GetCommandLineArgs(),
                Environment.GetEnvironmentVariable(TraxDrain.ForceVariable),
                Environment.GetEnvironmentVariable(TraxDrain.HoldVariable),
                TraxCheck.Requested
            )
            .ConfigureAwait(false);
    }

    /// <param name="host">The built host.</param>
    /// <param name="args">The arguments the host was handed; null when it was handed none.</param>
    /// <param name="processExportPath">The path the process's own <c>--trax-export-deploy</c> names, or null.</param>
    /// <param name="processMigrates">Whether the process was started with <c>--trax-migrate</c>.</param>
    /// <param name="cancellationToken">Stops the host, or the migration.</param>
    /// <param name="processArgs">The process's own command line, read for <c>--trax-drain</c> and <c>--trax-resume</c>.</param>
    /// <param name="forceVariable">The value of <c>TRAX_DRAIN_FORCE</c>.</param>
    /// <param name="holdVariable">The value of <c>TRAX_DRAIN_HOLD</c>.</param>
    /// <param name="processChecks">Whether the process was started with <c>--trax-check</c>.</param>
    internal static async Task RunTraxAsync(
        this IHost host,
        string[]? args,
        string? processExportPath,
        bool processMigrates,
        CancellationToken cancellationToken,
        IReadOnlyList<string>? processArgs = null,
        string? forceVariable = null,
        string? holdVariable = null,
        bool processChecks = false
    )
    {
        var exportPath = (args is null ? null : TraxDeployExport.PathIn(args)) ?? processExportPath;
        if (exportPath is not null)
        {
            await DeployManifestExport
                .WriteAsync(host, exportPath, cancellationToken)
                .ConfigureAwait(false);
            host.Services.GetService<ILoggerFactory>()
                ?.CreateLogger(typeof(TraxDeployExtensions))
                .LogInformation(
                    "Wrote the deploy manifest to {Path}.",
                    Path.GetFullPath(exportPath)
                );
            return;
        }

        if (processChecks || (args is not null && TraxCheck.RequestedIn(args)))
        {
            await CheckAsync(host, cancellationToken).ConfigureAwait(false);
            return;
        }

        var drainArgs =
            args is not null && TraxDrain.RequestedIn(args) ? args
            : processArgs is not null && TraxDrain.RequestedIn(processArgs) ? processArgs
            : null;
        if (drainArgs is not null)
        {
            await DrainOrResumeAsync(
                    host,
                    drainArgs,
                    forceVariable,
                    holdVariable,
                    cancellationToken
                )
                .ConfigureAwait(false);
            return;
        }

        var migrate = processMigrates || (args is not null && TraxMigrate.RequestedIn(args));
        if (!migrate)
        {
            await host.RunAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        var logger = host
            .Services.GetService<ILoggerFactory>()
            ?.CreateLogger(typeof(TraxDeployExtensions));
        foreach (var migration in host.Services.GetServices<IDeployMigration>())
        {
            var result = await migration
                .RunAsync(host.Services, cancellationToken)
                .ConfigureAwait(false);
            logger?.LogInformation("{Context}: {Result}.", migration.ContextName, result);
        }
        logger?.LogInformation("Migration finished; this process does not serve.");
    }

    /// <summary>
    /// Runs the startup checks of a process started with <c>--trax-check</c>. A refusal escapes, so the process ends
    /// non-zero with its message; the host is never started.
    /// </summary>
    private static async Task CheckAsync(IHost host, CancellationToken cancellationToken)
    {
        await TraxCheck.RunAsync(host.Services, cancellationToken).ConfigureAwait(false);
        host.Services.GetService<ILoggerFactory>()
            ?.CreateLogger(typeof(TraxDeployExtensions))
            .LogInformation("Every startup check passed; this process does not serve.");
    }

    /// <summary>
    /// Drains with the timeout <paramref name="drainArgs"/> name, or resumes when they ask for <c>--trax-resume</c>. A
    /// drain that refuses is logged as its message alone, so the log reads as a refusal rather than a crash, and then
    /// escapes. Setting the exit code instead would not do: a <c>Main</c> that returns its own overrides it, and the
    /// deploy would roll over the work the drain refused for. The host, never started, is disposed either way.
    /// </summary>
    private static async Task DrainOrResumeAsync(
        IHost host,
        IReadOnlyList<string> drainArgs,
        string? forceVariable,
        string? holdVariable,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await DrainOrResumeUndisposedAsync(
                    host,
                    drainArgs,
                    forceVariable,
                    holdVariable,
                    cancellationToken
                )
                .ConfigureAwait(false);
        }
        finally
        {
            // The never-started host's loggers write out what they hold, the forced drain's busy list and the
            // resume's note on an operator's drain among them, before the process ends.
            await DisposeAsync(host).ConfigureAwait(false);
        }
    }

    private static async Task DrainOrResumeUndisposedAsync(
        IHost host,
        IReadOnlyList<string> drainArgs,
        string? forceVariable,
        string? holdVariable,
        CancellationToken cancellationToken
    )
    {
        if (TraxDrain.TimeoutIn(drainArgs) is not { } timeout)
        {
            await DrainCommand.ResumeAsync(host.Services, cancellationToken).ConfigureAwait(false);
            return;
        }
        var hold = TraxDrain.HoldIn(holdVariable);
        var force = TraxDrain.ForceRequested(forceVariable);
        try
        {
            await DrainCommand
                .DrainAsync(
                    host.Services,
                    timeout,
                    hold,
                    force,
                    DrainCommand.Settle,
                    DrainCommand.Poll,
                    cancellationToken
                )
                .ConfigureAwait(false);
        }
        catch (DrainRefusedException refused)
        {
            host.Services.GetService<ILoggerFactory>()
                ?.CreateLogger(typeof(DrainCommand).FullName ?? nameof(DrainCommand))
                .LogError("{Refusal}", refused.Message);
            throw;
        }
    }

    private static async Task DisposeAsync(IHost host)
    {
        if (host is IAsyncDisposable async)
            await async.DisposeAsync().ConfigureAwait(false);
        else
            host.Dispose();
    }
}
