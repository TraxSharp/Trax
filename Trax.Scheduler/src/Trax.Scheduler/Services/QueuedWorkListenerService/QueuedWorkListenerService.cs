using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Trax.Effect.Data.Services.QueuedWorkListener;
using Trax.Scheduler.Services.JobDispatcherPollingService;

namespace Trax.Scheduler.Services.QueuedWorkListenerService;

/// <summary>
/// Wakes the job dispatcher when the data provider reports that work was queued, so a run queued
/// on another host starts without waiting for the dispatcher's next poll.
/// </summary>
/// <remarks>
/// <para>The notice comes from the provider's <see cref="IQueuedWorkListener"/>: on Postgres a
/// <c>NOTIFY</c> sent when a transaction that queued work commits, heard from every host; on SQLite
/// an in-process notice. A provider that registers none leaves this service with nothing to do,
/// and the dispatcher polls as it always has.</para>
///
/// <para>The poll stays the fallback. When the subscription is lost (the connection is closed or
/// the database restarts) this logs it, waits a backoff that grows to <see cref="MaxBackoff"/>, and
/// subscribes again, while the dispatcher carries on polling. The first subscription that opens
/// after a failed or lost one signals one wake itself, because anything committed while nothing
/// was listening was not heard; that includes a first subscribe that failed at startup. Nothing
/// here stops the host.</para>
/// </remarks>
internal sealed class QueuedWorkListenerService(
    IServiceProvider serviceProvider,
    DispatcherWake wake,
    ILogger<QueuedWorkListenerService> logger
) : BackgroundService
{
    internal static readonly TimeSpan FirstBackoff = TimeSpan.FromSeconds(1);
    internal static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(30);

    /// <summary>The clock the backoff between subscribe attempts waits on. A test replaces it.</summary>
    internal TimeProvider Clock { get; init; } = TimeProvider.System;

    private int _subscriptions;
    private int _notices;

    /// <summary>How many times a subscription has been opened, the first one included.</summary>
    internal int Subscriptions => Volatile.Read(ref _subscriptions);

    /// <summary>How many notices have arrived across every subscription.</summary>
    internal int Notices => Volatile.Read(ref _notices);

    /// <summary>Raised after each subscription opens.</summary>
    internal event EventHandler? Subscribed;

    /// <summary>Raised after each notice, once the dispatcher has been signalled.</summary>
    internal event EventHandler? NoticeReceived;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var listener = serviceProvider.GetService<IQueuedWorkListener>();
        if (listener is null)
        {
            logger.LogDebug(
                "The data provider sends no notice of queued work; the job dispatcher polls only"
            );
            return;
        }

        var backoff = FirstBackoff;
        var missedNotices = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            IQueuedWorkSubscription? subscription = null;
            try
            {
                subscription = await listener.SubscribeAsync(stoppingToken).ConfigureAwait(false);

                OnSubscribed(missedNotices);
                missedNotices = false;
                backoff = FirstBackoff;
                Subscribed?.Invoke(this, EventArgs.Empty);

                await SignalEachNoticeAsync(subscription, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                missedNotices = true;
                logger.LogWarning(
                    ex,
                    "Lost the notice of queued work; the job dispatcher polls until it is back. "
                        + "Listening again in {Backoff}",
                    backoff
                );
            }
            finally
            {
                if (subscription is not null)
                    await DisposeQuietly(subscription).ConfigureAwait(false);
            }

            try
            {
                await Task.Delay(backoff, Clock, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            backoff = backoff * 2 < MaxBackoff ? backoff * 2 : MaxBackoff;
        }
    }

    /// <summary>
    /// Counts the subscription, and wakes the dispatcher once when notices may have been missed
    /// while nothing was listening.
    /// </summary>
    private void OnSubscribed(bool missedNotices)
    {
        Interlocked.Increment(ref _subscriptions);
        if (!missedNotices)
            return;
        logger.LogInformation("Listening for queued work again");
        wake.Signal();
    }

    private async Task SignalEachNoticeAsync(
        IQueuedWorkSubscription subscription,
        CancellationToken stoppingToken
    )
    {
        while (true)
        {
            await subscription.WaitAsync(stoppingToken).ConfigureAwait(false);
            Interlocked.Increment(ref _notices);
            wake.Signal();
            NoticeReceived?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task DisposeQuietly(IQueuedWorkSubscription subscription)
    {
        try
        {
            await subscription.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Closing a lost queued-work subscription failed");
        }
    }
}
