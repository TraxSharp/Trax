namespace Trax.StateMachine.Gherkin.Lexical;

/// <summary>
/// A <c>Lookup:</c> line: <c>Lookup: deliveredAt with Shop.Lookups.DeliveredAt, example "2026-11-20T12:00:00Z"</c>,
/// or <c>Lookup: orderedAt from orderId, example "2026-11-20T12:00:00Z"</c> for a delegate the host registers.
/// </summary>
internal sealed record LxLookup(string Name, string? Type, LxValue Example, int Line)
{
    /// <summary>The context fields a delegate lookup is given, in order; null for one bound to a class.</summary>
    internal IReadOnlyList<string>? From { get; init; }
}
