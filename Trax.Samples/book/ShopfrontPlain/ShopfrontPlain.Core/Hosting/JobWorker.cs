using Microsoft.Extensions.Hosting;

namespace ShopfrontPlain.Hosting;

// Runs every registered runner until the host stops, on as many loops as it is given: each runner
// in turn, and a second's wait whenever none of them had anything to do. The worker runs the queued
// work on it, the hub its scheduler.
public sealed class JobWorker(
    IEnumerable<IJobRunner> runners,
    TimeProvider clock,
    ILogger<JobWorker> logger,
    int loops = 1
) : BackgroundService
{
    private static readonly TimeSpan IdleDelay = TimeSpan.FromSeconds(1);

    private readonly TimeProvider clock = clock;
    private long lastPassTicks = clock.GetUtcNow().UtcTicks;

    // When a loop last finished a pass, for the liveness check.
    public DateTimeOffset LastPassAt => new(Interlocked.Read(ref lastPassTicks), TimeSpan.Zero);

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(Enumerable.Range(0, loops).Select(_ => Loop(stoppingToken)));

    private async Task Loop(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var worked = false;
            try
            {
                foreach (var runner in runners)
                    worked |= await runner.RunOnceAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                logger.LogError(e, "The work loop failed.");
            }
            Interlocked.Exchange(ref lastPassTicks, clock.GetUtcNow().UtcTicks);
            if (!worked)
                await Task.Delay(IdleDelay, clock, stoppingToken).ConfigureAwait(false);
        }
    }
}
