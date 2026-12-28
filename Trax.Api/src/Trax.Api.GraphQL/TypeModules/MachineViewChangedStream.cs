using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using HotChocolate.Execution;
using Trax.Api.GraphQL.Subscriptions;
using Trax.StateMachine.Persistence;

namespace Trax.Api.GraphQL.TypeModules;

/// <summary>
/// One view's push to one caller: the view as it reads now, then again after each burst of writes the caller may see,
/// sent only when it reads differently from the last one sent. The watch is opened before the first read, so a write in
/// between is never lost. The watch and the caller's place under the limits are released once, when the stream ends or
/// HotChocolate disposes it.
/// </summary>
/// <param name="watch">The hub's watch on every row of the machines the view reads.</param>
/// <param name="lease">The caller's place under the push limits.</param>
/// <param name="read">Reads the view for the caller, in a scope of its own.</param>
/// <param name="concerns">Whether a change may alter what the view shows the caller.</param>
internal sealed class MachineViewChangedStream(
    SnapshotWatch watch,
    IDisposable lease,
    Func<CancellationToken, Task<JsonObject>> read,
    Func<SnapshotRowChange, bool> concerns
) : ISourceStream<JsonObject>
{
    private int _disposed;

    /// <summary>The view's readers and the endpoint policy, asked again while the stream is open.</summary>
    public SubscriptionRecheck? Recheck { get; init; }

    public IAsyncEnumerable<JsonObject> ReadEventsAsync() => Read<JsonObject>();

    IAsyncEnumerable<object?> ISourceStream.ReadEventsAsync() => Read<object?>();

    public ValueTask DisposeAsync() => ReleaseAsync();

    private async ValueTask ReleaseAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        await watch.DisposeAsync().ConfigureAwait(false);
        lease.Dispose();
    }

    private async IAsyncEnumerable<TOut> Read<TOut>(
        [EnumeratorCancellation] CancellationToken ct = default
    )
    {
        try
        {
            var views = Views(ct);
            if (Recheck is { } recheck)
                views = recheck.Until(views, ct: ct);
            await foreach (var view in views.WithCancellation(ct).ConfigureAwait(false))
                yield return (TOut)(object)view;
        }
        finally
        {
            await ReleaseAsync().ConfigureAwait(false);
        }
    }

    private async IAsyncEnumerable<JsonObject> Views(
        [EnumeratorCancellation] CancellationToken ct = default
    )
    {
        var first = await read(ct).ConfigureAwait(false);
        var last = first.ToJsonString();
        yield return first;
        while (await watch.Changes.WaitToReadAsync(ct).ConfigureAwait(false))
        {
            // A burst is read once: every change already waiting is taken before the view is read again.
            var concerned = false;
            while (watch.Changes.TryRead(out var change))
                concerned |= concerns(change);
            if (!concerned)
                continue;
            var next = await read(ct).ConfigureAwait(false);
            var text = next.ToJsonString();
            if (string.Equals(text, last, StringComparison.Ordinal))
                continue;
            last = text;
            yield return next;
        }
    }
}
