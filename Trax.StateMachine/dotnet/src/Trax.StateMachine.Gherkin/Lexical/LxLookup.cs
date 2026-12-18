namespace Trax.StateMachine.Gherkin.Lexical;

/// <summary>
/// A <c>Lookup:</c> line: <c>Lookup: deliveredAt with Shop.Lookups.DeliveredAt, example "2026-11-20T12:00:00Z"</c>.
/// </summary>
internal sealed record LxLookup(string Name, string Type, LxValue Example, int Line);
