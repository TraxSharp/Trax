using System.Text.Json.Nodes;

namespace Trax.Api.StateMachine.E2E;

/// <summary>
/// Where the host of <see cref="ArrangedLookupTests"/> keeps when its return's order was delivered: the data its lookup
/// reads, which a scenario arranges through the host's services.
/// </summary>
public sealed class DeliveryBook
{
    /// <summary>When the order was delivered, as the lookup gives it; null until something records it.</summary>
    public JsonNode? Delivered { get; set; }
}
