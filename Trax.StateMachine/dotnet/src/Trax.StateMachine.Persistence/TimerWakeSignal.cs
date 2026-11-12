namespace Trax.StateMachine.Persistence;

/// <summary>
/// Wakes this host's <see cref="InvokeOutcomeReconciler"/> between sweeps for a timer it has not read: a write on this
/// host that arms one says how long until it is due (<see cref="Armed"/>), and a notice of a write on another host says
/// only that the next timer may have moved (<see cref="Changed"/>). Without it, a timer armed after the sweep read the
/// next due one waits for the sweep after that.
/// </summary>
internal sealed class TimerWakeSignal(TimeProvider clock)
{
    private readonly Lock _gate = new();

    // The soonest a timer armed since the last Take is due, as a timestamp of the host's clock; null when none was.
    private long? _soonest;

    // Whether a write on another host may have set an earlier timer since the last Take.
    private bool _changed;

    private TaskCompletionSource _signalled = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );

    /// <summary>A write armed a timer due <paramref name="after"/> from now. It may not have committed yet.</summary>
    public void Armed(TimeSpan after)
    {
        var at = clock.GetTimestamp() + Ticks(after);
        lock (_gate)
        {
            if (_soonest is { } soonest && soonest <= at)
                return;
            _soonest = at;
            _signalled.TrySetResult();
        }
    }

    /// <summary>A write committed somewhere that may have set an earlier timer: the next one is worth reading again.</summary>
    public void Changed()
    {
        lock (_gate)
        {
            _changed = true;
            _signalled.TrySetResult();
        }
    }

    /// <summary>Completes when <see cref="Armed"/> or <see cref="Changed"/> is called after the last <see cref="Take"/>.</summary>
    public Task Signalled
    {
        get
        {
            lock (_gate)
                return _signalled.Task;
        }
    }

    /// <summary>
    /// What was signalled since the last call, and resets it: how long until the soonest timer armed here is due (zero
    /// when it already is, null when none was), and whether a write elsewhere may have moved the next one.
    /// </summary>
    public (TimeSpan? Armed, bool Changed) Take()
    {
        lock (_gate)
        {
            var armed = _soonest is { } at
                ? TimeSpan.FromSeconds(
                    Math.Max(0, at - clock.GetTimestamp()) / (double)clock.TimestampFrequency
                )
                : (TimeSpan?)null;
            var changed = _changed;
            _soonest = null;
            _changed = false;
            if (_signalled.Task.IsCompleted)
                _signalled = new TaskCompletionSource(
                    TaskCreationOptions.RunContinuationsAsynchronously
                );
            return (armed, changed);
        }
    }

    // A duration as timestamp ticks, held to a range that cannot overflow when added to a timestamp.
    private long Ticks(TimeSpan duration)
    {
        var seconds = Math.Clamp(duration.TotalSeconds, 0, TimeSpan.FromDays(3650).TotalSeconds);
        return (long)(seconds * clock.TimestampFrequency);
    }
}
