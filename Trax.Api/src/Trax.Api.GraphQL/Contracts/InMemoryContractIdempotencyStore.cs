using System.Collections.Concurrent;
using System.Text.Json;

namespace Trax.Api.GraphQL.Contracts;

/// <summary>
/// The default <see cref="IContractIdempotencyStore"/>: answers kept in memory for
/// <see cref="Retention"/>, on the host's clock, and swept as they expire.
/// </summary>
internal sealed class InMemoryContractIdempotencyStore(TimeProvider time)
    : IContractIdempotencyStore
{
    /// <summary>How long an answer is kept: the 24 hours a client may retry within.</summary>
    public static readonly TimeSpan Retention = TimeSpan.FromHours(24);

    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    public async ValueTask<JsonElement> AnswerOnceAsync(
        string key,
        Func<CancellationToken, Task<JsonElement>> run,
        CancellationToken ct
    )
    {
        var now = time.GetUtcNow();
        Sweep(now);

        // The run is not tied to one caller's wait: a second call with the key waits for the
        // first call's run, even if the first caller goes away.
        var entry = _entries.GetOrAdd(
            key,
            static (_, state) =>
                new Entry(new Lazy<Task<JsonElement>>(() => Start(state.Run)), state.Now),
            (Run: run, Now: now)
        );
        var answer = entry.Answer.Value;
        try
        {
            return await answer.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (Exception) when (answer.IsFaulted || answer.IsCanceled)
        {
            // A run that failed stores nothing: the key may be sent again.
            _entries.TryRemove(new KeyValuePair<string, Entry>(key, entry));
            throw;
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

    private void Sweep(DateTimeOffset now)
    {
        foreach (var (key, entry) in _entries)
            if (now - entry.At >= Retention)
                _entries.TryRemove(new KeyValuePair<string, Entry>(key, entry));
    }

    private sealed record Entry(Lazy<Task<JsonElement>> Answer, DateTimeOffset At);
}
