using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Trax.Core.Decisions;
using Trax.Effect.Configuration.ClientExport;

namespace Trax.StateMachine.Persistence.Decisions;

/// <summary>
/// Refuses to start a host that serves a decision whose decider it does not register: every key a decision in the
/// host file names ("default" when it names none) must have an <see cref="IDecider"/> registered under it
/// (<c>AddKeyedSingleton&lt;IDecider, T&gt;(key)</c>). The chain of <see cref="IDecideTrain"/> builds its question
/// when it runs, so the mediator's chain check cannot see which decider it needs; without this the first ticket
/// would fail instead of the host.
/// </summary>
/// <remarks>
/// It runs in <see cref="StartingAsync"/>, before any hosted service starts, as the other state-machine checks do.
/// </remarks>
internal sealed class DecidersStartupValidator(DecisionCatalog catalog, IServiceProvider services)
    : IHostedLifecycleService,
        ITraxStartupCheck
{
    private bool _checked;

    public Task StartingAsync(CancellationToken cancellationToken)
    {
        _checked = true;
        var problems = Problems(catalog, services);
        if (problems.Count > 0)
            throw new InvalidOperationException(
                $"{problems.Count} problem(s) stop this host from asking the decisions its machines make:"
                    + Environment.NewLine
                    + string.Join(Environment.NewLine, problems.Select(p => "  - " + p))
            );
        return Task.CompletedTask;
    }

    public Task StartAsync(CancellationToken cancellationToken) =>
        _checked ? Task.CompletedTask : StartingAsync(cancellationToken);

    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>One sentence per decider key no <see cref="IDecider"/> is registered under; empty when none.</summary>
    internal static IReadOnlyList<string> Problems(
        DecisionCatalog catalog,
        IServiceProvider services
    )
    {
        var keyed = services.GetService<IServiceProviderIsKeyedService>();
        var problems = new List<string>();
        foreach (var key in catalog.DeciderKeys)
        {
            if (keyed is not null && keyed.IsKeyedService(typeof(IDecider), key))
                continue;
            var decisions = catalog
                .Decisions.Where(d => string.Equals(d.Decider, key, StringComparison.Ordinal))
                .Select(d => $"'{d.Name}'");
            problems.Add(
                $"The decider '{key}' answers {string.Join(", ", decisions)}, and no IDecider is registered "
                    + $"under that key. Register one: AddKeyedSingleton<IDecider, YourDecider>(\"{key}\")."
            );
        }
        return problems;
    }
}
