using HotChocolate.Execution;

namespace Trax.Api.GraphQL.Contracts;

/// <summary>A contract subscription's events, read until the subscriber's re-check fails.</summary>
internal sealed class ContractSourceStream(
    ISourceStream<ContractTopicEvent> source,
    IAsyncEnumerable<ContractTopicEvent> events
) : ISourceStream
{
    public IAsyncEnumerable<object?> ReadEventsAsync() => Read();

    private async IAsyncEnumerable<object?> Read()
    {
        await foreach (var message in events.ConfigureAwait(false))
            yield return message;
    }

    public ValueTask DisposeAsync() => source.DisposeAsync();
}
