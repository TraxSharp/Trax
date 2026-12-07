using HotChocolate.Subscriptions;
using Trax.Api.Auth;
using Trax.Core.Junction;
using Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.JoinSessions.JoinSession.Junctions;

public sealed class JoinSessionJunction(OlloDesk desk, TraxCaller who, ITopicEventSender sender)
    : Junction<JoinInput, SessionResult>
{
    public override async Task<SessionResult> Run(JoinInput input) =>
        await OlloSessions
            .MoveAsync(
                desk,
                sender,
                input.Session,
                OlloCaller.Login(who),
                Participation.Joined,
                CancellationToken
            )
            .ConfigureAwait(false);
}
