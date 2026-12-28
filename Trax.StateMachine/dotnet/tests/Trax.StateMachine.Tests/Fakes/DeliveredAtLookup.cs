using System.Text.Json.Nodes;

namespace Trax.StateMachine.Tests.Fakes;

/// <summary>The lookup machine's <c>deliveredAt</c>: the time the order the context names was delivered.</summary>
public sealed class DeliveredAtLookup : IMachineLookup
{
    public const string Delivered = "2026-11-20T12:00:00Z";

    public ValueTask<JsonNode?> LookAsync(
        JsonObject context,
        JsonNode? input,
        CancellationToken cancellationToken
    ) => ValueTask.FromResult<JsonNode?>(Delivered);
}
