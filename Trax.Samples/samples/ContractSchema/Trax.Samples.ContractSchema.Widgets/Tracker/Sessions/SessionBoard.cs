using System.Collections.Concurrent;
using System.Collections.Immutable;

namespace Trax.Samples.ContractSchema.Widgets.Tracker.Sessions;

/// <summary>The sessions Widgets runs, and who has joined each, in memory.</summary>
public sealed class SessionBoard
{
    private readonly ConcurrentDictionary<string, string> _names = new(StringComparer.Ordinal)
    {
        ["s1"] = "Restock review",
    };

    private readonly ConcurrentDictionary<string, ImmutableSortedSet<string>> _people = new(
        StringComparer.Ordinal
    );

    /// <summary>The session's name, or null when there is no session by that id.</summary>
    public string? NameOf(string id) => _names.GetValueOrDefault(id);

    /// <summary>Who has joined the session, in order.</summary>
    public IReadOnlyList<string> PeopleIn(string id) =>
        _people.GetValueOrDefault(id, ImmutableSortedSet<string>.Empty);

    /// <summary>Records that <paramref name="person"/> joined.</summary>
    public void Joined(string id, string person) =>
        _people.AddOrUpdate(
            id,
            static (_, p) => ImmutableSortedSet.Create(StringComparer.Ordinal, p),
            static (_, set, p) => set.Add(p),
            person
        );

    /// <summary>The topic a session's changes are sent to.</summary>
    public static string TopicOf(string id) => "widgets.tracker.session." + id;
}
