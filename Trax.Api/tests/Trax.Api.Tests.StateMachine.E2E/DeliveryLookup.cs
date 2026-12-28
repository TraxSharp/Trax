using System.Text.Json.Nodes;
using Trax.StateMachine;

namespace Trax.Api.StateMachine.E2E;

/// <summary>The host's own lookup of a return's delivery: it reads the <see cref="DeliveryBook"/> and nothing else.</summary>
public sealed class DeliveryLookup(DeliveryBook book) : IMachineLookup
{
    /// <inheritdoc />
    public ValueTask<JsonNode?> LookAsync(
        JsonObject context,
        JsonNode? input,
        CancellationToken cancellationToken
    ) => ValueTask.FromResult(book.Delivered?.DeepClone());
}
