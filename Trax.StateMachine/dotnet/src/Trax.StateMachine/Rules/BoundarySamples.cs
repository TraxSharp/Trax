using System.Text.Json.Nodes;

namespace Trax.StateMachine;

/// <summary>
/// The differential inputs a trigger's rules imply: one input whose every field holds a plain value of its type, then
/// that input with one field moved to each side of each rule over the input that reads it (an empty string and a
/// non-empty one, a length or a number just below, at and above its bound, each listed value, each boolean, a null).
/// Read when the machine is built, so the samples follow the rules when a bound moves.
/// </summary>
internal static class BoundarySamples
{
    // The longest string or list a sample holds; a bound past it gives no sample on its far side.
    internal const int MaxLength = 1024;

    // The largest whole number a double holds exactly, past which a number is written as a double.
    private const double MaxSafeInteger = 9007199254740991;

    internal static List<JsonObject> For(ContextSchema input, IEnumerable<Rule> rules)
    {
        var baseline = new JsonObject();
        foreach (var field in input.Fields)
            baseline[field.Name] = Plain(field);
        var samples = new List<JsonObject> { baseline };
        foreach (var rule in rules.SelectMany(Leaves))
        {
            if (RuleEvaluator.LeafOf(rule) is not (RuleSource.Input, var name))
                continue;
            var field = input.Fields.FirstOrDefault(f =>
                string.Equals(f.Name, name, StringComparison.Ordinal)
            );
            if (field is null)
                continue;
            foreach (var value in Sides(rule, field))
            {
                var sample = (JsonObject)baseline.DeepClone();
                sample[field.Name] = value;
                if (!samples.Exists(s => JsonNode.DeepEquals(s, sample)))
                    samples.Add(sample);
            }
        }
        return samples;
    }

    private static IEnumerable<Rule> Leaves(Rule rule) =>
        rule switch
        {
            Rule.All a => a.Rules.SelectMany(Leaves),
            Rule.Any a => a.Rules.SelectMany(Leaves),
            _ => [rule],
        };

    // The values on each side of a rule's bound, for its field.
    private static IEnumerable<JsonNode?> Sides(Rule rule, FieldSchema field) =>
        rule switch
        {
            Rule.Present or Rule.Absent => [null],
            Rule.NonEmpty when field.Type == JsonFieldType.String => [JsonValue.Create("")],
            Rule.NonEmpty when field.Type == JsonFieldType.Array => [new JsonArray()],
            Rule.OneOf r => r.Values.Select(v => (JsonNode?)JsonValue.Create(v)),
            Rule.Compare r => Around(r.Value, field),
            Rule.Length r => Near(r.Value)
                .Select(n => (JsonNode?)JsonValue.Create(new string('a', n))),
            Rule.Count r when Element(field) is { } element => Near(r.Value)
                .Select(n =>
                    (JsonNode?)
                        new JsonArray([.. Enumerable.Range(0, n).Select(_ => element.DeepClone())])
                ),
            Rule.BoolEquals => [JsonValue.Create(value: false), JsonValue.Create(value: true)],
            _ => [],
        };

    // A count or a length just below, at and just above a bound, none negative or past the longest a sample holds.
    private static IEnumerable<int> Near(int bound) =>
        new[] { bound - 1, bound, bound + 1 }.Where(n => n is >= 0 and <= MaxLength);

    // A number just below, at and just above a bound; for an integer field the whole numbers either side of it.
    private static IEnumerable<JsonNode?> Around(double bound, FieldSchema field)
    {
        var values =
            field.Type == JsonFieldType.Integer
                ? new[]
                {
                    Math.Floor(bound) - 1,
                    Math.Floor(bound),
                    Math.Ceiling(bound),
                    Math.Ceiling(bound) + 1,
                }
                : new[] { bound - 1, bound, bound + 1 };
        return values
            .Distinct()
            .Where(v =>
                (field.Minimum is not { } min || v >= min)
                && (field.Maximum is not { } max || v <= max)
            )
            .Select(v => Number(v, field));
    }

    private static JsonNode Number(double value, FieldSchema field) =>
        double.IsInteger(value) && Math.Abs(value) <= MaxSafeInteger
            ? JsonValue.Create((long)value)
            : JsonValue.Create(value);

    // One element of a list field, when its elements have a shape to fill.
    private static JsonNode? Element(FieldSchema field) =>
        field.Values is { } values ? Plain(values)
        : field.Fields is { } fields ? Record(fields)
        : null;

    // A plain value of a field's type, which its format and listed values accept.
    internal static JsonNode Plain(FieldSchema field)
    {
        if (field.Enum is [var first, ..])
            return JsonValue.Create(first);
        return field.Type switch
        {
            JsonFieldType.String => JsonValue.Create(PlainString(field.Format)),
            JsonFieldType.Number or JsonFieldType.Integer => Number(PlainNumber(field), field),
            JsonFieldType.Boolean => JsonValue.Create(value: false),
            JsonFieldType.Array => new JsonArray(),
            _ => field.Fields is { } fields ? Record(fields) : new JsonObject(),
        };
    }

    private static JsonObject Record(IReadOnlyList<FieldSchema> fields)
    {
        var record = new JsonObject();
        foreach (var field in fields)
            record[field.Name] = Plain(field);
        return record;
    }

    private static double PlainNumber(FieldSchema field) =>
        field.Minimum is { } min && min > 0 ? Math.Ceiling(min)
        : field.Maximum is { } max && max < 0 ? Math.Floor(max)
        : 0;

    private static string PlainString(string? format) =>
        format switch
        {
            ValueFormats.Uuid => "00000000-0000-0000-0000-000000000001",
            ValueFormats.DateTime or ValueFormats.DateTimeOffset => "2026-01-01T00:00:00Z",
            ValueFormats.Date => "2026-01-01",
            ValueFormats.Time => "00:00:00",
            ValueFormats.Duration => "PT1M",
            ValueFormats.Uri => "https://example.com/",
            _ => "a",
        };
}
