using System.Globalization;
using System.Text.Json.Nodes;
using Trax.StateMachine.Features;

namespace Trax.StateMachine.Gherkin;

/// <summary>
/// The time a scenario run in memory reads: a fixed instant when it starts, moved only by <c>When … pass</c>, so a
/// guard that compares an age answers the same on every run. Its facts carry each lookup's glossary example, unless a
/// Given set the instance's value.
/// </summary>
internal static class ScenarioClock
{
    /// <summary>The instant a scenario starts at.</summary>
    internal static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>The facts of a move at <paramref name="now"/>: the time, and the machine's lookups as arranged.</summary>
    internal static Facts At(
        DateTimeOffset now,
        GlossaryMachine? machine,
        IReadOnlyDictionary<string, JsonNode?>? arranged
    )
    {
        var lookups = new Dictionary<string, JsonNode?>(
            machine?.ExampleLookups ?? new Dictionary<string, JsonNode?>(StringComparer.Ordinal),
            StringComparer.Ordinal
        );
        foreach (
            var (name, value) in arranged
                ?? new Dictionary<string, JsonNode?>(StringComparer.Ordinal)
        )
            lookups[name] = value?.DeepClone();
        return new Facts(now) { Lookups = lookups };
    }

    /// <summary>An instant as a date-time field holds it: <c>2025-12-02T00:00:00Z</c>.</summary>
    internal static string Text(DateTimeOffset at) =>
        at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
