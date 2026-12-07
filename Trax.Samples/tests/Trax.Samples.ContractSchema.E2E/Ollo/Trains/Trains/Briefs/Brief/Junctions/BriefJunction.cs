using HotChocolate.Subscriptions;
using Trax.Api.Auth;
using Trax.Core.Junction;
using Models = Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Briefs.Brief.Junctions;

public sealed class BriefJunction : Junction<BriefInput, Models.Brief>
{
    public override Task<Models.Brief> Run(BriefInput input) =>
        Task.FromResult(new Models.Brief { Items = [], Errors = [] });
}
