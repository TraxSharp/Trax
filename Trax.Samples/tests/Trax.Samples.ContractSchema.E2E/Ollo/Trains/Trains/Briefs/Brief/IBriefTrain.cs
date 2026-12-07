namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Briefs.Brief;

/// <summary>Answers Query.brief. What waits on the caller, in these repositories (none: everything). Feature `brief`.</summary>
public interface IBriefTrain
    : global::Trax.Effect.Services.ServiceTrain.IServiceTrain<
        BriefInput,
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.Brief
    >;
