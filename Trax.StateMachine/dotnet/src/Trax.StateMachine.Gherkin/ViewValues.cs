using System.Text.Json;
using System.Text.Json.Nodes;
using Trax.Core.Extensions;
using Trax.StateMachine.Features;

namespace Trax.StateMachine.Gherkin;

/// <summary>
/// What a view field shows a person (ADR <c>Trax.Docs/adr/0058</c>): read from that person's own instances of a user
/// machine the view reads, or from the system instance, never from anyone else's, unless the person's actor is one the
/// machine names under <c>Read by:</c>, who reads every owner's. A state shows its label when the view gives one. A
/// scenario's step and the replay read it the same way.
/// </summary>
internal static class ViewValues
{
    internal static IReadOnlyList<string> Shown(
        GlossaryView view,
        string field,
        string person,
        IEnumerable<(InstanceKey Key, string? State, JsonObject Context)> instances,
        bool readsAll = false
    )
    {
        var shown = view.Fields.First(f => string.Equals(f.Name, field, StringComparison.Ordinal));
        return instances
            .Where(i =>
                string.Equals(i.Key.Machine, shown.Machine, StringComparison.Ordinal)
                && (
                    i.Key.Owner is null
                    || readsAll
                    || string.Equals(i.Key.Owner, person, StringComparison.Ordinal)
                )
                && i.State is not null
            )
            .Select(i =>
                shown.IsState
                    ? shown.Labels?.GetValueOrDefault(i.State.NotNull()) ?? i.State.NotNull()
                    : Text(i.Context[shown.Source])
            )
            .ToList();
    }

    /// <summary>Whether <paramref name="actor"/> reads every owner's instances of the machine the field reads.</summary>
    internal static bool ReadsAll(Glossary glossary, GlossaryView view, string field, string actor)
    {
        var machine = view
            .Fields.First(f => string.Equals(f.Name, field, StringComparison.Ordinal))
            .Machine;
        return glossary.Machines.TryGetValue(machine, out var m)
            && m.ReadBy.Contains(actor, StringComparer.Ordinal);
    }

    private static string Text(JsonNode? value) =>
        value switch
        {
            null => "",
            JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
            _ => value.ToJsonString(),
        };
}
