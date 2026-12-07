using HotChocolate.Subscriptions;
using Trax.Api.GraphQL.Contracts;
using Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

namespace Trax.Samples.ContractSchema.E2E.Ollo;

/// <summary>Moves a caller's participation in a session and tells the session's subscribers.</summary>
public static class OlloSessions
{
    public static async Task<SessionResult> MoveAsync(
        OlloDesk desk,
        ITopicEventSender sender,
        string session,
        string login,
        Participation to,
        CancellationToken cancellationToken
    )
    {
        if (desk.Read(session, login) is null)
            return new SessionResult
            {
                Problem = new Problem
                {
                    Code = "NO_SESSION",
                    Message = "There is no session by that id.",
                },
            };

        desk.Set(session, login, to);
        await sender
            .SendAsync(OlloDesk.TopicOf(session), new ContractTopicEvent(), cancellationToken)
            .ConfigureAwait(false);
        return new SessionResult { Session = desk.Read(session, login) };
    }
}
