using HotChocolate.Subscriptions;
using Trax.Api.Auth;
using Trax.Core.Junction;
using Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Mes.Me.Junctions;

public sealed class MeJunction(TraxCaller who) : Junction<MeInput, Person>
{
    public override Task<Person> Run(MeInput input) =>
        Task.FromResult(new Person { Login = OlloCaller.Login(who), Name = null });
}
