using System.Collections.Concurrent;
using Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

namespace Trax.Samples.ContractSchema.E2E.Ollo;

/// <summary>
/// What the Ollo fixture's trains answer from: one live session, who has joined it, and how many
/// times each kind of work was filed. Held in memory, one per host.
/// </summary>
public sealed class OlloDesk
{
    public const string SessionId = "s1";

    private readonly ConcurrentDictionary<string, Participation> _participation = new(
        StringComparer.Ordinal
    );

    private int _filed;

    /// <summary>The topic a session's subscribers hear.</summary>
    public static string TopicOf(string session) => "ollo.session." + session;

    /// <summary>The participant id a caller holds while joined.</summary>
    public static string ParticipantOf(string session, string login) => session + ":" + login;

    public int Filed => Volatile.Read(ref _filed);

    public int File() => Interlocked.Increment(ref _filed);

    public bool HasJoined(string session, string login) =>
        _participation.TryGetValue(Key(session, login), out var state)
        && state == Participation.Joined;

    public void Set(string session, string login, Participation state) =>
        _participation[Key(session, login)] = state;

    /// <summary>The session as <paramref name="login"/> sees it, or null when there is none by that id.</summary>
    public Session? Read(string session, string login)
    {
        if (!string.Equals(session, SessionId, StringComparison.Ordinal))
            return null;

        var state = _participation.GetValueOrDefault(Key(session, login), Participation.Listed);
        var people = _participation
            .Where(p =>
                p.Value == Participation.Joined
                && p.Key.StartsWith(session + "|", StringComparison.Ordinal)
            )
            .Select(p => p.Key[(session.Length + 1)..])
            .Order(StringComparer.Ordinal)
            .ToList();
        return new Session
        {
            Id = session,
            Shape = SessionShape.Spec,
            Name = "Widgets spec review",
            People = people,
            Participation = state,
            Participant = state == Participation.Joined ? ParticipantOf(session, login) : null,
            Actions =
                state == Participation.Joined
                    ? [SessionAction.Leave, SessionAction.Contribute]
                    : [SessionAction.Join],
            Targets = [],
        };
    }

    private static string Key(string session, string login) => session + "|" + login;
}
