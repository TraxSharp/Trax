using Trax.Api.Auth;
using Trax.Core.Exceptions;
using Trax.Core.Junction;
using Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.SessionChangeds.SessionChanged.Junctions;

/// <summary>Reads the session afresh for each subscriber, on each event.</summary>
public sealed class SessionChangedJunction(OlloDesk desk, TraxCaller who)
    : Junction<SessionChangedInput, Session>
{
    public override Task<Session> Run(SessionChangedInput input) =>
        Task.FromResult(
            desk.Read(input.Id, OlloCaller.Login(who))
                ?? throw new TrainException("There is no session by that id.")
        );
}
