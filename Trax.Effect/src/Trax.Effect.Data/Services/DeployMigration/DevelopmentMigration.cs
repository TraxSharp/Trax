using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Trax.Effect.Configuration.ClientExport;
using Trax.Effect.Configuration.Deploy;

namespace Trax.Effect.Data.Services.DeployMigration;

/// <summary>
/// Brings <typeparamref name="TContext"/> up to date as a Development host starts, before any
/// hosted service starts, the way <c>--trax-migrate</c> does. Registered by
/// <c>Migrate&lt;TContext&gt;(atStartInDevelopment: true)</c>. Outside Development, or with no host
/// environment, it does nothing: a deployment's migrate step does it there. A process exporting its
/// client manifest or its deploy manifest, or running its startup checks, opens no database, so it
/// does nothing there either.
/// </summary>
internal sealed class DevelopmentMigration<TContext>(IServiceProvider services)
    : IHostedLifecycleService
    where TContext : DbContext
{
    private readonly DeployMigration<TContext> _migration = new();
    private bool _ran;

    public async Task StartingAsync(CancellationToken cancellationToken)
    {
        _ran = true;
        if (
            services.GetService<IHostEnvironment>()?.IsDevelopment() != true
            || TraxClientExport.Requested
            || TraxDeployExport.Requested
            || TraxCheck.Requested
        )
            return;

        var result = await _migration.RunAsync(services, cancellationToken).ConfigureAwait(false);
        services
            .GetService<ILoggerFactory>()
            ?.CreateLogger(typeof(DevelopmentMigration<TContext>))
            .LogInformation(
                "{Context}: {Result} (Development, at start).",
                _migration.ContextName,
                result
            );
    }

    public Task StartAsync(CancellationToken cancellationToken) =>
        _ran ? Task.CompletedTask : StartingAsync(cancellationToken);

    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
