using System.Text.Json.Nodes;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Trax.Core.Extensions;
using Trax.StateMachine.Persistence.Integration.Fakes;
using Trax.StateMachine.Persistence.Integration.Fixtures;

namespace Trax.StateMachine.Persistence.Integration;

/// <summary>
/// The outcome reconciler fires a timer when it is due, not at its next sweep, when the timer is set after the sweep
/// read the next one: a write on this host that arms a timer wakes it, and on Postgres so does a write on another host,
/// through the notice every write to an instance sends.
/// </summary>
[TestFixture(StoreProvider.Postgres)]
[TestFixture(StoreProvider.Sqlite)]
[NonParallelizable]
public class TimerWakeTests(StoreProvider provider)
{
    // Neither sweep interval comes round within a test: only a wake moves the timer in time.
    private static readonly TimeSpan Sweep = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    // The timer's own wait, the reconciler's shortest wake, and room for a slow machine.
    private static readonly TimeSpan OnTime =
        QuickTimerMachine.WaitFor + TimeSpan.FromSeconds(1) + TimeSpan.FromSeconds(4);

    private static void SlowSweeps(StateMachineOptions o)
    {
        o.InvokeOutcomeSweepInterval = Sweep;
        o.InvokeOutcomeSweepIntervalWhileListening = Sweep;
    }

    private static async Task<InvokeOutcomeReconciler> Started(InstanceHost host, bool listening)
    {
        var reconciler = host.Services.GetRequiredService<InvokeOutcomeReconciler>();
        await reconciler.StartAsync(CancellationToken.None).ConfigureAwait(false);
        await reconciler.FirstSweep.WaitAsync(Bound, TimeProvider.System).ConfigureAwait(false);
        if (listening)
            await Task.WhenAll(reconciler.Listening, reconciler.HearingWrites)
                .WaitAsync(Bound, TimeProvider.System)
                .ConfigureAwait(false);
        return reconciler;
    }

    private static async Task<Guid> Waiting(InstanceHost host, string user)
    {
        var id = Guid.NewGuid();
        await host.Seed(
                user,
                id,
                new Snapshot
                {
                    Machine = QuickTimerMachine.Id,
                    Version = 1,
                    State = nameof(QuickTimerState.Idle),
                    Context = new JsonObject(),
                }
            )
            .ConfigureAwait(false);
        using var scope = host.Scope();
        (
            await host.Service(scope, QuickTimerMachine.Id)
                .Advance(
                    DeskRoles.Client(user),
                    id,
                    nameof(QuickTimerTrigger.Wait),
                    input: null,
                    $"wait-{id:N}"
                )
                .ConfigureAwait(false)
        )
            .Should()
            .BeOfType<AdvanceOutcome.Advanced>();
        return id;
    }

    // How long the row took to reach Done from now, or null when it did not within the bound.
    private static async Task<TimeSpan?> UntilDone(InstanceHost host, Guid id)
    {
        // determinism: the real clock, since the timer under test fires on it.
        var clock = TimeProvider.System;
        var started = clock.GetTimestamp();
        while (clock.GetElapsedTime(started) < Bound)
        {
            var row = (await host.Rows(id).ConfigureAwait(false)).SingleOrDefault();
            if (string.Equals(row?.State, nameof(QuickTimerState.Done), StringComparison.Ordinal))
                return clock.GetElapsedTime(started);
            // determinism: polling the row for the state the timer moves it to, under the bound above.
            await Task.Delay(TimeSpan.FromMilliseconds(100), clock).ConfigureAwait(false);
        }
        return null;
    }

    [Test]
    public async Task A_timer_armed_on_this_host_after_the_sweep_fires_when_it_is_due()
    {
        using var host = InstanceHost.Create(provider, options: SlowSweeps);
        var reconciler = await Started(host, listening: provider == StoreProvider.Postgres)
            .ConfigureAwait(false);
        try
        {
            var id = await Waiting(host, $"u-{Guid.NewGuid():N}").ConfigureAwait(false);

            var took = await UntilDone(host, id).ConfigureAwait(false);
            took.Should().NotBeNull("the timer fires at all");
            took.NotNull()
                .Value.Should()
                .BeLessThan(
                    OnTime,
                    "the write that armed the timer woke the reconciler, rather than the next sweep a minute on"
                );
        }
        finally
        {
            await reconciler.StopAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    [Test]
    public async Task A_timer_armed_on_another_host_fires_when_it_is_due()
    {
        // ci-skip-allowed: the case does not exist for SQLite.
        if (provider != StoreProvider.Postgres)
            Assert.Ignore("SQLite has no notices: another host's timer waits for the sweep.");

        using var sweeping = InstanceHost.Create(provider, options: SlowSweeps);
        using var writing = InstanceHost.Create(provider, options: SlowSweeps);
        var reconciler = await Started(sweeping, listening: true).ConfigureAwait(false);
        try
        {
            var id = await Waiting(writing, $"u-{Guid.NewGuid():N}").ConfigureAwait(false);

            var took = await UntilDone(sweeping, id).ConfigureAwait(false);
            took.Should().NotBeNull("the timer fires at all");
            took.NotNull()
                .Value.Should()
                .BeLessThan(
                    OnTime,
                    "the other host's write sent a notice, which woke this reconciler to read the next timer"
                );
        }
        finally
        {
            await reconciler.StopAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }
}
