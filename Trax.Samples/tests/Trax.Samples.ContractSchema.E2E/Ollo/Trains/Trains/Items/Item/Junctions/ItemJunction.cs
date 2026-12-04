using HotChocolate.Subscriptions;
using Trax.Api.Auth;
using Trax.Core.Junction;
using Models = Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Items.Item.Junctions;

public sealed class ItemJunction : Junction<ItemInput, Models.Item?>
{
    public override Task<Models.Item?> Run(ItemInput input) =>
        Task.FromResult(
            input is { Owner: "acme", Repo: "widgets", Number: 7 }
                ? new Models.Item
                {
                    Kind = Models.ItemKind.PullRequest,
                    Title = "Count the green widgets",
                    Notes = [],
                    Sessions = [],
                }
                : null
        );
}
