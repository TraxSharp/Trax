using Trax.Samples.ContractSchema.E2E.Ollo.Trains.FilingOffers.FilingOffers.Junctions;

namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.FilingOffers.FilingOffers;

/// <summary>Answers Query.filingOffers. The ways the server takes a meeting's work. Feature `filing`.</summary>
// [TraxAuthorize] admits any signed-in caller. Decide who may call this field: narrow it with Roles
// or Policy, or mark the train [TraxAllowAnonymous] instead if anyone may, as the schema may say.
[global::Trax.Effect.Attributes.TraxAuthorize]
public class FilingOffersTrain
    : global::Trax.Effect.Services.ServiceTrain.ServiceTrain<
        FilingOffersInput,
        global::System.Collections.Generic.IReadOnlyList<global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.FilingOffer>
    >,
        IFilingOffersTrain
{
    protected override global::System.Threading.Tasks.Task<global::Trax.Core.Functional.Either<
        global::System.Exception,
        global::System.Collections.Generic.IReadOnlyList<global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.FilingOffer>
    >> Junctions() => Chain<FilingOffersJunction>().Resolve();
}
