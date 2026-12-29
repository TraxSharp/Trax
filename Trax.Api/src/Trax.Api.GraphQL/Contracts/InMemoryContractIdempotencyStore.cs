using System.Text.Json;

namespace Trax.Api.GraphQL.Contracts;

/// <summary>
/// The default <see cref="IContractIdempotencyStore"/>: answers kept in memory for
/// <see cref="Retention"/>, on the host's clock, at most <paramref name="maxAnswersPerCaller"/>
/// for one caller and <paramref name="maxAnswers"/> in all. A new key past either limit is
/// refused with <see cref="ContractIdempotencyLimitException"/>; no answer is dropped to make room,
/// since a key whose answer was dropped would run its train a second time.
/// </summary>
/// <remarks>
/// Answers are kept in the order they were first asked for, which is the order they expire in, so
/// each call removes only the expired answers at the front rather than reading them all. The
/// caller is the part of the key before its first <c>U+001F</c>, as
/// <see cref="ContractResolvers"/> builds it.
/// </remarks>
internal sealed class InMemoryContractIdempotencyStore(
    TimeProvider time,
    int maxAnswersPerCaller = InMemoryContractIdempotencyStore.DefaultMaxAnswersPerCaller,
    int maxAnswers = InMemoryContractIdempotencyStore.DefaultMaxAnswers
) : IContractIdempotencyStore
{
    /// <summary>How long an answer is kept: the 24 hours a client may retry within.</summary>
    public static readonly TimeSpan Retention = TimeSpan.FromHours(24);

    /// <summary>The answers one caller may have kept at a time unless the host changes it.</summary>
    public const int DefaultMaxAnswersPerCaller = 1_000;

    /// <summary>The answers kept at a time, across every caller, unless the host changes it.</summary>
    public const int DefaultMaxAnswers = 100_000;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, LinkedListNode<Entry>> _entries = new(
        StringComparer.Ordinal
    );
    private readonly LinkedList<Entry> _byAge = new();
    private readonly Dictionary<string, int> _perCaller = new(StringComparer.Ordinal);

    /// <summary>The answers kept now, running ones included.</summary>
    /// <summary>How many kept answers the sweeps have looked at, for the tests that bound a call's cost.</summary>
    internal long SweepVisits { get; private set; }

    internal int Count
    {
        get
        {
            lock (_gate)
                return _entries.Count;
        }
    }

    public async ValueTask<JsonElement> AnswerOnceAsync(
        string key,
        Func<CancellationToken, Task<JsonElement>> run,
        CancellationToken ct
    )
    {
        var entry = Claim(key, run, time.GetUtcNow());

        // The run is not tied to one caller's wait: a second call with the key waits for the
        // first call's run, even if the first caller goes away.
        var answer = entry.Answer.Value;
        try
        {
            return await answer.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (Exception) when (answer.IsFaulted || answer.IsCanceled)
        {
            // A run that failed stores nothing: the key may be sent again.
            lock (_gate)
                Remove(entry);
            throw;
        }
    }

    /// <summary>
    /// The entry kept for <paramref name="key"/>, or a new one when the caller and the store have
    /// room for it.
    /// </summary>
    private Entry Claim(
        string key,
        Func<CancellationToken, Task<JsonElement>> run,
        DateTimeOffset now
    )
    {
        lock (_gate)
        {
            Sweep(now);
            if (_entries.TryGetValue(key, out var kept))
                return kept.Value;

            var caller = CallerOf(key);
            _perCaller.TryGetValue(caller, out var held);
            if (held >= maxAnswersPerCaller)
                throw new ContractIdempotencyLimitException(maxAnswersPerCaller);
            if (_entries.Count >= maxAnswers)
                throw new ContractIdempotencyLimitException(maxAnswers);

            var entry = new Entry(key, caller, new Lazy<Task<JsonElement>>(() => Start(run)), now);
            _entries[key] = _byAge.AddLast(entry);
            _perCaller[caller] = held + 1;
            return entry;
        }
    }

    /// <summary>
    /// Starts <paramref name="run"/>, turning an exception it throws before it returns a task
    /// into a faulted task, so the entry is removed like any failed run rather than kept as a
    /// <see cref="Lazy{T}"/> that throws on every read.
    /// </summary>
    private static Task<JsonElement> Start(Func<CancellationToken, Task<JsonElement>> run)
    {
        try
        {
            return run(CancellationToken.None);
        }
        catch (Exception ex)
        {
            return Task.FromException<JsonElement>(ex);
        }
    }

    // Under _gate. The oldest answers are at the front; the first one still fresh ends the sweep.
    private void Sweep(DateTimeOffset now)
    {
        while (_byAge.First is { } oldest)
        {
            SweepVisits++;
            if (now - oldest.Value.At < Retention)
                return;
            Remove(oldest.Value);
        }
    }

    // Under _gate. Removes the entry when it is still the one kept for its key.
    private void Remove(Entry entry)
    {
        if (!_entries.TryGetValue(entry.Key, out var node) || !ReferenceEquals(node.Value, entry))
            return;
        _entries.Remove(entry.Key);
        _byAge.Remove(node);
        if (_perCaller[entry.Caller] <= 1)
            _perCaller.Remove(entry.Caller);
        else
            _perCaller[entry.Caller]--;
    }

    private static string CallerOf(string key)
    {
        var end = key.IndexOf('\u001f', StringComparison.Ordinal);
        return end < 0 ? key : key[..end];
    }

    private sealed record Entry(
        string Key,
        string Caller,
        Lazy<Task<JsonElement>> Answer,
        DateTimeOffset At
    );
}
