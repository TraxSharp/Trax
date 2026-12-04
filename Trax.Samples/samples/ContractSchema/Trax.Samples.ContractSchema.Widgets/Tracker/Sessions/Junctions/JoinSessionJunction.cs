using HotChocolate.Subscriptions;
using Trax.Api.GraphQL.Contracts;
using Trax.Core.Extensions;
using Trax.Core.Junction;

namespace Trax.Samples.ContractSchema.Widgets.Tracker.Sessions.Junctions;

/// <summary>Joins the caller, tells the session's subscribers, and answers the session.</summary>
public sealed class JoinSessionJunction(Participations participations, ITopicEventSender sender)
    : Junction<JoinInput, SessionAnswer>
{
    public override async Task<SessionAnswer> Run(JoinInput input)
    {
        await participations.JoinAsync(input.Session, CancellationToken).ConfigureAwait(false);
        await sender
            .SendAsync(
                SessionBoard.TopicOf(input.Session),
                new ContractTopicEvent("joined"),
                CancellationToken
            )
            .ConfigureAwait(false);
        return (
            await participations.ReadAsync(input.Session, CancellationToken).ConfigureAwait(false)
        ).NotNull();
    }
}
