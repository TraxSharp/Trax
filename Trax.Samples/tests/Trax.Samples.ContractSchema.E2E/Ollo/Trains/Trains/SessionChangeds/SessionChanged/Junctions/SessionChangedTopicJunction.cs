using Trax.Api.Auth;
using Trax.Core.Exceptions;
using Trax.Core.Junction;

namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.SessionChangeds.SessionChanged.Junctions;

/// <summary>Admits a caller who has joined the session, under the participant id they hold; refuses anyone else.</summary>
public sealed class SessionChangedTopicJunction(OlloDesk desk, TraxCaller who)
    : Junction<SessionChangedInput, string>
{
    public override Task<string> Run(SessionChangedInput input)
    {
        var login = OlloCaller.Login(who);
        return
            desk.HasJoined(input.Id, login)
            && string.Equals(
                input.Participant,
                OlloDesk.ParticipantOf(input.Id, login),
                StringComparison.Ordinal
            )
            ? Task.FromResult(OlloDesk.TopicOf(input.Id))
            : throw new TrainException("Join the session first.");
    }
}
