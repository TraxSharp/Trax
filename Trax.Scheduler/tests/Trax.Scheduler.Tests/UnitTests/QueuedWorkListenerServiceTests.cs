using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Trax.Effect.Data.Services.QueuedWorkListener;
using Trax.Scheduler.Services.JobDispatcherPollingService;
using Trax.Scheduler.Services.QueuedWorkListenerService;

namespace Trax.Scheduler.Tests.UnitTests;

/// <summary>
/// The first subscription that opens after a failed one wakes the dispatcher once, since work
/// committed while nothing was listening was not heard, and that holds for a first subscribe that
/// failed at startup too. A first subscribe that succeeds wakes nothing: there was nothing to miss.
/// </summary>
[TestFixture]
public class QueuedWorkListenerServiceTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    [Test]
    public async Task The_first_subscription_after_a_failed_first_attempt_wakes_the_dispatcher()
    {
        var listener = new FlakyListener(failures: 1);
        var wake = new DispatcherWake();
        var clock = new ImmediateDelays();
        using var service = Build(listener, wake, clock);
        var subscribed = SubscribedOnce(service);

        await service.StartAsync(CancellationToken.None);
        await subscribed.WaitAsync(Patience, TimeProvider.System, CancellationToken.None);

        var woken = wake.WaitAsync(CancellationToken.None)
            .WaitAsync(Patience, TimeProvider.System, CancellationToken.None);
        await woken;
        woken.IsCompletedSuccessfully.Should().BeTrue();
        listener.Attempts.Should().Be(2);
        clock.Requested.Should().Equal(QueuedWorkListenerService.FirstBackoff);

        await service.StopAsync(CancellationToken.None);
    }

    [Test]
    public async Task A_first_subscription_that_succeeds_wakes_nothing()
    {
        var listener = new FlakyListener(failures: 0);
        var wake = new DispatcherWake();
        using var service = Build(listener, wake, TimeProvider.System);
        var subscribed = SubscribedOnce(service);

        await service.StartAsync(CancellationToken.None);
        await subscribed.WaitAsync(Patience, TimeProvider.System, CancellationToken.None);

        wake.WaitAsync(CancellationToken.None)
            .IsCompleted.Should()
            .BeFalse("no notice could have been missed before the first subscription");

        await service.StopAsync(CancellationToken.None);
    }

    private static QueuedWorkListenerService Build(
        IQueuedWorkListener listener,
        DispatcherWake wake,
        TimeProvider clock
    )
    {
        var services = new ServiceCollection().AddSingleton(listener).BuildServiceProvider();
        return new QueuedWorkListenerService(
            services,
            wake,
            NullLogger<QueuedWorkListenerService>.Instance
        )
        {
            Clock = clock,
        };
    }

    /// <summary>
    /// The system clock, except that a wait ends at once. Notes each wait asked for, so the test
    /// sees the backoff without sleeping through it.
    /// </summary>
    private sealed class ImmediateDelays : TimeProvider
    {
        private readonly List<TimeSpan> _requested = [];

        public IReadOnlyList<TimeSpan> Requested
        {
            get
            {
                lock (_requested)
                    return [.. _requested];
            }
        }

        public override ITimer CreateTimer(
            TimerCallback callback,
            object? state,
            TimeSpan dueTime,
            TimeSpan period
        )
        {
            lock (_requested)
                _requested.Add(dueTime);
            return TimeProvider.System.CreateTimer(callback, state, TimeSpan.Zero, period);
        }
    }

    private static Task SubscribedOnce(QueuedWorkListenerService service)
    {
        var subscribed = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        service.Subscribed += (_, _) => subscribed.TrySetResult();
        return subscribed.Task;
    }

    /// <summary>Fails its first <c>failures</c> subscribes, then opens one that stays quiet.</summary>
    private sealed class FlakyListener(int failures) : IQueuedWorkListener
    {
        private int _attempts;

        public int Attempts => Volatile.Read(ref _attempts);

        public Task<IQueuedWorkSubscription> SubscribeAsync(CancellationToken cancellationToken) =>
            Interlocked.Increment(ref _attempts) <= failures
                ? Task.FromException<IQueuedWorkSubscription>(
                    new InvalidOperationException("The database is not reachable yet.")
                )
                : Task.FromResult<IQueuedWorkSubscription>(new QuietSubscription());
    }

    /// <summary>A subscription that hears nothing until it is cancelled.</summary>
    private sealed class QuietSubscription : IQueuedWorkSubscription
    {
        public Task WaitAsync(CancellationToken cancellationToken) =>
            new TaskCompletionSource().Task.WaitAsync(cancellationToken);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
