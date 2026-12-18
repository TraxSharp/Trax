using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Trax.StateMachine;

/// <summary>
/// Evaluates a declarative <see cref="Rule"/> against a context and input. Total: a missing or wrong-typed
/// field makes the predicate false, never throws. A <see cref="Rule.Custom"/> resolves through a supplied
/// handler map; an unregistered custom name is <see langword="false"/> (the server's authoritative reject), never a
/// crash.
/// </summary>
public static class RuleEvaluator
{
    /// <summary>Evaluates <paramref name="rule"/>; never throws.</summary>
    /// <param name="rule">The predicate to evaluate.</param>
    /// <param name="context">The snapshot context that <see cref="RuleSource.Context"/> fields read from.</param>
    /// <param name="input">The trigger input that <see cref="RuleSource.Input"/> fields read from; null when the trigger has none.</param>
    /// <param name="customGuards">Handlers for <see cref="Rule.Custom"/> by name; a missing name evaluates to false.</param>
    /// <returns>Whether the rule holds.</returns>
    public static bool Evaluate(
        Rule rule,
        JsonObject context,
        JsonNode? input,
        IReadOnlyDictionary<string, Func<JsonObject, JsonNode?, bool>>? customGuards = null
    ) => Evaluate(rule, context, input, customGuards, Facts.None);

    /// <summary>
    /// Evaluates <paramref name="rule"/> with what a move may read besides the context and the input; never throws.
    /// A <see cref="Rule.Age"/> with no <see cref="Facts.Now"/> is false.
    /// </summary>
    /// <param name="rule">The predicate to evaluate.</param>
    /// <param name="context">The snapshot context that <see cref="RuleSource.Context"/> fields read from.</param>
    /// <param name="input">The trigger input that <see cref="RuleSource.Input"/> fields read from; null when the trigger has none.</param>
    /// <param name="customGuards">Handlers for <see cref="Rule.Custom"/> by name; a missing name evaluates to false.</param>
    /// <param name="facts">The time of the move.</param>
    /// <returns>Whether the rule holds.</returns>
    public static bool Evaluate(
        Rule rule,
        JsonObject context,
        JsonNode? input,
        IReadOnlyDictionary<string, Func<JsonObject, JsonNode?, bool>>? customGuards,
        Facts facts
    ) => !LookupMissing(rule, facts) && Holds(rule, context, input, customGuards, facts);

    // A rule that reads a lookup the move was not given counts as a custom rule with no handler: false.
    private static bool LookupMissing(Rule rule, Facts facts) =>
        LeafOf(rule) is (RuleSource.Lookup, var field) && !facts.Lookups.ContainsKey(field);

    // The source and field a rule on one field reads; null for all, any and custom.
    internal static (RuleSource Source, string Field)? LeafOf(Rule rule) =>
        rule switch
        {
            Rule.Present r => (r.Source, r.Field),
            Rule.Absent r => (r.Source, r.Field),
            Rule.OfType r => (r.Source, r.Field),
            Rule.NonEmpty r => (r.Source, r.Field),
            Rule.OneOf r => (r.Source, r.Field),
            Rule.Compare r => (r.Source, r.Field),
            Rule.Count r => (r.Source, r.Field),
            Rule.Length r => (r.Source, r.Field),
            Rule.BoolEquals r => (r.Source, r.Field),
            Rule.ArrayOf r => (r.Source, r.Field),
            Rule.Age r => (r.Source, r.Field),
            _ => null,
        };

    // The field a rule on one field reads.
    internal static string FieldOf(Rule rule) =>
        LeafOf(rule) is { } leaf
            ? leaf.Field
            : throw new ArgumentException($"{rule.GetType().Name} reads no field.", nameof(rule));

    /// <summary>Whether <paramref name="rule"/> reads a lookup, itself or through a rule it holds.</summary>
    internal static bool ReadsLookup(Rule rule) =>
        rule switch
        {
            Rule.All a => a.Rules.Any(ReadsLookup),
            Rule.Any a => a.Rules.Any(ReadsLookup),
            _ => LeafOf(rule) is (RuleSource.Lookup, _),
        };

    private static bool Holds(
        Rule rule,
        JsonObject context,
        JsonNode? input,
        IReadOnlyDictionary<string, Func<JsonObject, JsonNode?, bool>>? customGuards,
        Facts facts
    ) =>
        rule switch
        {
            Rule.Present r => !IsNullOrMissing(Read(r.Source, r.Field, context, input, facts)),
            Rule.Absent r => IsNullOrMissing(Read(r.Source, r.Field, context, input, facts)),
            Rule.OfType r => MatchesType(Read(r.Source, r.Field, context, input, facts), r.Type),
            Rule.NonEmpty r => IsNonEmpty(Read(r.Source, r.Field, context, input, facts)),
            Rule.OneOf r => IsOneOf(Read(r.Source, r.Field, context, input, facts), r.Values),
            Rule.Compare r => TryNumber(Read(r.Source, r.Field, context, input, facts), out var d)
                && Compare(d, r.Op, r.Value),
            Rule.Count r => Read(r.Source, r.Field, context, input, facts) is JsonArray a
                && Compare(a.Count, r.Op, r.Value),
            Rule.Length r => Read(r.Source, r.Field, context, input, facts) is { } n
                && n.GetValueKind() == JsonValueKind.String
                && Compare(n.GetValue<string>().Length, r.Op, r.Value),
            Rule.BoolEquals r => Read(r.Source, r.Field, context, input, facts) is { } b
                && b.GetValueKind() == (r.Value ? JsonValueKind.True : JsonValueKind.False),
            Rule.ArrayOf r => Read(r.Source, r.Field, context, input, facts) is JsonArray arr
                && arr.All(e => MatchesType(e, r.ElementType)),
            Rule.Age r => facts.Now is { } now
                && Read(r.Source, r.Field, context, input, facts) is { } at
                && at.GetValueKind() == JsonValueKind.String
                && ValueFormats.InstantTicks(at.GetValue<string>()) is { } ticks
                && Compare(now.UtcTicks - ticks, r.Op, r.Duration.Ticks),
            Rule.All r => r.Rules.All(x => Evaluate(x, context, input, customGuards, facts)),
            Rule.Any r => r.Rules.Any(x => Evaluate(x, context, input, customGuards, facts)),
            Rule.Custom r => customGuards is not null
                && customGuards.TryGetValue(r.Name, out var g)
                && g(context, input),
            _ => false,
        };

    private static JsonNode? Read(
        RuleSource source,
        string field,
        JsonObject context,
        JsonNode? input,
        Facts facts
    )
    {
        if (source == RuleSource.Lookup)
            return facts.Lookups.GetValueOrDefault(field);
        var obj = source == RuleSource.Context ? context : input as JsonObject;
        return obj is not null && obj.TryGetPropertyValue(field, out var node) ? node : null;
    }

    private static bool IsNullOrMissing(JsonNode? node) =>
        node is null || node.GetValueKind() == JsonValueKind.Null;

    // One notion of "a value of this JSON type" for rules and schemas, in both engines.
    private static bool MatchesType(JsonNode? node, JsonFieldType type) =>
        SchemaValidator.Matches(node, type);

    private static bool IsNonEmpty(JsonNode? node) =>
        node switch
        {
            JsonArray a => a.Count > 0,
            not null when node.GetValueKind() == JsonValueKind.String =>
                node.GetValue<string>().Length > 0,
            _ => false,
        };

    private static bool IsOneOf(JsonNode? node, IReadOnlyList<string> values) =>
        node is not null
        && node.GetValueKind() == JsonValueKind.String
        && values.Contains(node.GetValue<string>(), StringComparer.Ordinal);

    // Numbers are read through the raw JSON text and parsed as double, matching the JSON-number-is-a-double
    // model the rest of the engine uses; this tolerates int/long/double/decimal backings without throwing.
    private static bool TryNumber(JsonNode? node, out double value)
    {
        value = 0;
        if (node is null || node.GetValueKind() != JsonValueKind.Number)
            return false;
        return double.TryParse(
            node.ToJsonString(),
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out value
        );
    }

    private static bool Compare(double actual, CompareOp op, double target) =>
        op switch
        {
            CompareOp.GreaterThan => actual > target,
            CompareOp.GreaterOrEqual => actual >= target,
            CompareOp.LessThan => actual < target,
            CompareOp.LessOrEqual => actual <= target,
            CompareOp.EqualTo => actual == target,
            _ => false,
        };

    // Exact, in ticks: a double cannot tell two ages a tick apart once they are years long.
    private static bool Compare(long actual, CompareOp op, long target) =>
        op switch
        {
            CompareOp.GreaterThan => actual > target,
            CompareOp.GreaterOrEqual => actual >= target,
            CompareOp.LessThan => actual < target,
            CompareOp.LessOrEqual => actual <= target,
            CompareOp.EqualTo => actual == target,
            _ => false,
        };
}
