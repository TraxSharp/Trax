namespace Trax.Api.GraphQL.PersistedOperations.Broadcasting;

/// <summary>
/// The message ids of the signed invalidations this node has accepted, each kept until its
/// timestamp leaves the clock-skew window, after which the signature check refuses it as stale
/// anyway. A message whose id is still here is a replay and is dropped (Trax.Effect/docs/adr/0023, which binds this scheme too). In-process:
/// each node remembers what it accepted, which is what a replay to that node needs.
/// </summary>
/// <remarks>
/// Bounded at <see cref="Capacity"/> entries. Only a message whose signature matched is recorded,
/// so only a holder of the key can fill it; when it is full, the entry whose window closes first
/// is forgotten to make room.
/// </remarks>
internal sealed class InvalidationReplayCache
{
    /// <summary>The most message ids remembered at once.</summary>
    internal const int DefaultCapacity = 100_000;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, long> _seen = new(StringComparer.Ordinal);
    private readonly PriorityQueue<string, long> _expiry = new();

    public InvalidationReplayCache(int capacity = DefaultCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        Capacity = capacity;
    }

    /// <summary>The most message ids remembered at once.</summary>
    public int Capacity { get; }

    /// <summary>How many message ids are remembered now.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
                return _seen.Count;
        }
    }

    /// <summary>
    /// Records <paramref name="messageId"/> as accepted until <paramref name="expiresAt"/> (unix
    /// seconds), or returns false when it was already accepted and has not expired.
    /// </summary>
    public bool TryRecord(string messageId, long expiresAt, long now)
    {
        lock (_gate)
        {
            Forget(expiredBefore: now);
            if (_seen.ContainsKey(messageId))
                return false;

            while (_seen.Count >= Capacity && _expiry.TryDequeue(out var oldest, out var at))
                ForgetIfCurrent(oldest, at);

            _seen[messageId] = expiresAt;
            _expiry.Enqueue(messageId, expiresAt);
            return true;
        }
    }

    private void Forget(long expiredBefore)
    {
        while (_expiry.TryPeek(out var id, out var at) && at < expiredBefore)
        {
            _expiry.Dequeue();
            ForgetIfCurrent(id, at);
        }
    }

    private void ForgetIfCurrent(string id, long at)
    {
        if (_seen.TryGetValue(id, out var current) && current == at)
            _seen.Remove(id);
    }
}
