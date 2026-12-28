using System.Text.Json.Nodes;

namespace Trax.StateMachine;

/// <summary>
/// What a move may read besides the context and the input: <see cref="Now"/>, the time of the move, which a
/// <see cref="Rule.Age"/> reads, and <see cref="Lookups"/>, the values the server's named lookups gave for it. Without
/// one, a rule that reads it counts as failed, as a custom rule with no handler does, so a prediction never guesses
/// past it and the server decides. The server passes the time from its <see cref="TimeProvider"/>.
/// </summary>
/// <param name="Now">The time of the move, or null when the caller has none.</param>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/statemachine-api/declarative-data-model">SDK reference</seealso>
public sealed record Facts(DateTimeOffset? Now)
{
    /// <summary>No facts: a rule that reads the time counts as failed.</summary>
    public static Facts None { get; } = new(Now: null);

    /// <summary>The values the move's lookups gave, by name; a rule with <see cref="RuleSource.Lookup"/> reads them.</summary>
    public IReadOnlyDictionary<string, JsonNode?> Lookups { get; init; } =
        new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
}
