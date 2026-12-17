namespace ShopfrontPlain.Runs;

// How long the worker's jobs may run, when the hub gives up on one whose worker died, and how far
// apart a failed scheduled run's retries come.
public sealed record RunTimings(
    TimeSpan RetryDelay,
    TimeSpan MaxRetryDelay,
    TimeSpan JobTimeout,
    TimeSpan StaleTimeout
)
{
    public static readonly RunTimings Default = new(
        RetryDelay: TimeSpan.FromMinutes(5),
        MaxRetryDelay: TimeSpan.FromHours(1),
        JobTimeout: TimeSpan.FromMinutes(20),
        StaleTimeout: TimeSpan.FromHours(1)
    );

    // Seconds apart, and a dead worker's run failed after a minute, to be watched.
    public static readonly RunTimings Development = new(
        RetryDelay: TimeSpan.FromSeconds(5),
        MaxRetryDelay: TimeSpan.FromSeconds(30),
        JobTimeout: TimeSpan.FromSeconds(30),
        StaleTimeout: TimeSpan.FromMinutes(1)
    );

    // Doubles with each failure, up to the cap.
    public TimeSpan RetryDelayAfter(int failures) =>
        TimeSpan.FromTicks(
            (long)
                Math.Min(
                    RetryDelay.Ticks * Math.Pow(2, Math.Max(0, failures - 1)),
                    MaxRetryDelay.Ticks
                )
        );

    // A run still inside its own timeout is never given up on.
    public TimeSpan StaleAfter => StaleTimeout > JobTimeout ? StaleTimeout : JobTimeout;
}
