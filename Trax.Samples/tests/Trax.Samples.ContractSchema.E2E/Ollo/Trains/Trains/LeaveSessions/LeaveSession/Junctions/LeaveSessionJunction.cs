using HotChocolate.Subscriptions;
using Trax.Api.Auth;
using Trax.Core.Junction;
using Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.LeaveSessions.LeaveSession.Junctions;

public sealed class LeaveSessionJunction(OlloDesk desk, TraxCaller who, ITopicEventSender sender)
    : Junction<LeaveInput, SessionResult>
{
    public override async Task<SessionResult> Run(LeaveInput input) =>
        await OlloSessions
            .MoveAsync(
                desk,
                sender,
                input.Session,
                OlloCaller.Login(who),
                Participation.Left,
                CancellationToken
            )
            .ConfigureAwait(false);
}
