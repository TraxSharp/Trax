namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Contributes.Contribute;

/// <summary>Answers Mutation.contribute. Send what the person pressed Send on to a session.</summary>
public interface IContributeTrain
    : global::Trax.Effect.Services.ServiceTrain.IServiceTrain<
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.ContributeInput,
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.ContributionResult
    >;
