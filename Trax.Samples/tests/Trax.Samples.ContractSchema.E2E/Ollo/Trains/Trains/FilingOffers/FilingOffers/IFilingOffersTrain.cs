namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.FilingOffers.FilingOffers;

/// <summary>Answers Query.filingOffers. The ways the server takes a meeting's work. Feature `filing`.</summary>
public interface IFilingOffersTrain
    : global::Trax.Effect.Services.ServiceTrain.IServiceTrain<
        FilingOffersInput,
        global::System.Collections.Generic.IReadOnlyList<global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.FilingOffer>
    >;
