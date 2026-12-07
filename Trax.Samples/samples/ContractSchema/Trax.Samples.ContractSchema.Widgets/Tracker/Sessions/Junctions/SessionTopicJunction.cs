using Trax.Core.Junction;

namespace Trax.Samples.ContractSchema.Widgets.Tracker.Sessions.Junctions;

/// <summary>Answers the session's topic to a caller who has joined it, and refuses anyone else.</summary>
public sealed class SessionTopicJunction(Participations participations)
    : Junction<SessionTopicQuery, string>
{
    public override async Task<string> Run(SessionTopicQuery input) =>
        await participations.HasJoinedAsync(input.Id, CancellationToken).ConfigureAwait(false)
            ? SessionBoard.TopicOf(input.Id)
            : throw new UnauthorizedAccessException("Join the session to follow it.");
}
