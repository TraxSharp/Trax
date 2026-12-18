using System.Text.Json.Nodes;

namespace Trax.StateMachine.Features;

/// <summary>
/// A lookup a machine's rules read: its name, the full name of its <c>IMachineLookup</c> class (server-only, written to
/// the host file), and the value an in-memory run gives in its place.
/// </summary>
internal sealed record GlossaryLookup(string Name, string Type, JsonNode? Example);
