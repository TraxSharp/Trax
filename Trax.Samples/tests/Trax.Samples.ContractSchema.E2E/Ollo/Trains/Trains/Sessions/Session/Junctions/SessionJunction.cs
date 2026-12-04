using HotChocolate.Subscriptions;
using Trax.Api.Auth;
using Trax.Core.Junction;
using Models = Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Sessions.Session.Junctions;

public sealed class SessionJunction(OlloDesk desk, TraxCaller who)
    : Junction<SessionInput, Models.Session?>
{
    public override Task<Models.Session?> Run(SessionInput input) =>
        Task.FromResult(desk.Read(input.Id, OlloCaller.Login(who)));
}
