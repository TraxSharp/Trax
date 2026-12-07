namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Mes.Me;

/// <summary>Answers Query.me. Who Ollo is signed in as, shown in Settings.</summary>
public interface IMeTrain
    : global::Trax.Effect.Services.ServiceTrain.IServiceTrain<
        MeInput,
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.Person
    >;
