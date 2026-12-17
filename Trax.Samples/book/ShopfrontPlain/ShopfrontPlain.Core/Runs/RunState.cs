namespace ShopfrontPlain.Runs;

// A run's state, and a step's: a step is never Queued.
public enum RunState
{
    Queued = 0,
    Running = 1,
    Completed = 2,
    Failed = 3,
    Cancelled = 4,
}
