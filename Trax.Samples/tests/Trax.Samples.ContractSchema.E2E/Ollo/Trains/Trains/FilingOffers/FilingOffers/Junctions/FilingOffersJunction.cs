using HotChocolate.Subscriptions;
using Trax.Api.Auth;
using Trax.Core.Junction;
using Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.FilingOffers.FilingOffers.Junctions;

public sealed class FilingOffersJunction : Junction<FilingOffersInput, IReadOnlyList<FilingOffer>>
{
    public override Task<IReadOnlyList<FilingOffer>> Run(FilingOffersInput input) =>
        Task.FromResult<IReadOnlyList<FilingOffer>>([
            new FilingOffer
            {
                Kind = FilingKind.Action,
                How = "issue",
                Name = "An issue",
                Target = FilingTarget.Repository,
                Titled = true,
                Quotes = false,
                MaxLength = 0,
            },
        ]);
}
