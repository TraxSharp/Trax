using System.Text.Json.Nodes;

namespace Trax.StateMachine.Features;

/// <summary>
/// A lookup a machine's rules read: its name, the full name of its <c>IMachineLookup</c> class (server-only, written to
/// the host file) or the context fields the delegate the host registers under its name is given, and the value an
/// in-memory run gives in its place. It has a class or fields, never both.
/// </summary>
internal sealed record GlossaryLookup(string Name, string? Type, JsonNode? Example)
{
    /// <summary>The context fields a delegate lookup is given, in order; null for a lookup bound to a class.</summary>
    internal IReadOnlyList<string>? From { get; init; }
}
