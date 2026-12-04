using HotChocolate.Subscriptions;
using Trax.Api.Auth;
using Trax.Core.Junction;
using Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Repositories.Repositories.Junctions;

public sealed class RepositoriesJunction : Junction<RepositoriesInput, IReadOnlyList<Repository>>
{
    public override Task<IReadOnlyList<Repository>> Run(RepositoriesInput input) =>
        Task.FromResult<IReadOnlyList<Repository>>([
            new Repository
            {
                Owner = "acme",
                Repo = "widgets",
                Spoken = ["widgets", "the widget repo"],
            },
        ]);
}
