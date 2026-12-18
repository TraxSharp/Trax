using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Trax.Effect.Configuration.ClientExport;

namespace Trax.Effect.Broadcaster.RabbitMQ;

/// <summary>
/// Refuses to start a host outside Development when its broadcast signing key, or one of its
/// previous keys, carries <see cref="DemoKeyMarker"/>, the marker the Trax samples put on keys
/// published in the repository. A host with no <see cref="IHostEnvironment"/> counts as outside
/// Development. Registered by every <c>UseRabbitMq</c> call.
/// </summary>
/// <remarks>
/// It checks in <see cref="StartingAsync"/>, before any hosted service starts, and from
/// <see cref="StartAsync"/> when something starts hosted services without the lifecycle steps.
/// </remarks>
internal sealed class BroadcastDemoKeyCheck(
    RabbitMqBroadcasterOptions options,
    IServiceProvider services
) : IHostedLifecycleService, ITraxStartupCheck
{
    /// <summary>The text that marks a published demo key, read as UTF-8.</summary>
    internal const string DemoKeyMarker = "do-not-use-in-production";

    private bool _checked;

    /// <summary>Whether <paramref name="key"/>, read as UTF-8, carries <see cref="DemoKeyMarker"/>.</summary>
    internal static bool IsDemoKey(byte[]? key) =>
        key is not null
        && Encoding.UTF8.GetString(key).Contains(DemoKeyMarker, StringComparison.OrdinalIgnoreCase);

    public Task StartingAsync(CancellationToken cancellationToken)
    {
        _checked = true;
        var environment = services.GetService<IHostEnvironment>();
        if (environment?.IsDevelopment() == true)
            return Task.CompletedTask;

        if (IsDemoKey(options.SigningKey) || options.PreviousSigningKeys.Any(IsDemoKey))
            throw new InvalidOperationException(
                "UseRabbitMq() signs broadcasts with a key containing "
                    + $"'{DemoKeyMarker}', which marks a key published with a sample, and the "
                    + $"environment is '{environment?.EnvironmentName ?? "not set"}'. Such keys "
                    + "start only in Development. Give every process on the exchange a key of its "
                    + "own (openssl rand -base64 32) from a secret store."
            );
        return Task.CompletedTask;
    }

    public Task StartAsync(CancellationToken cancellationToken) =>
        _checked ? Task.CompletedTask : StartingAsync(cancellationToken);

    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
