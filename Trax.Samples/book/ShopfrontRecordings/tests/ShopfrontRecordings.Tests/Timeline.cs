using System.Text.Json.Nodes;

namespace ShopfrontRecordings;

// What one recording received, each event with `t`, the milliseconds since it started on the
// recorder's own clock. Pushes arrive on the sockets' threads, so every write takes the lock.
internal sealed class Timeline
{
    private readonly TimeProvider _clock;
    private readonly long _start;
    private readonly List<JsonObject> _events = [];
    private readonly Lock _lock = new();

    public Timeline(TimeProvider clock)
    {
        _clock = clock;
        _start = clock.GetTimestamp();
        StartedAt = clock.GetUtcNow();
    }

    public DateTimeOffset StartedAt { get; }

    public long Now => (long)_clock.GetElapsedTime(_start).TotalMilliseconds;

    // A moment the hub wrote down, such as when a step started, on the same scale.
    public long At(DateTimeOffset when) => (long)(when - StartedAt).TotalMilliseconds;

    public void Add(long t, string kind, JsonObject fields)
    {
        var e = new JsonObject { ["t"] = t, ["kind"] = kind };
        foreach (var (name, value) in fields.ToList())
        {
            fields.Remove(name);
            e[name] = value;
        }
        lock (_lock)
            _events.Add(e);
    }

    public void Add(string kind, JsonObject fields) => Add(Now, kind, fields);

    // The events in time order; those that arrived together keep the order they arrived in.
    public JsonArray Events()
    {
        lock (_lock)
            return new JsonArray([
                .. _events.OrderBy(e => e["t"]?.GetValue<long>() ?? 0).Select(e => e.DeepClone()),
            ]);
    }
}
