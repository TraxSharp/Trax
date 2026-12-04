namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.JoinSessions.JoinSession;

/// <summary>Answers Mutation.joinSession. Join a session, only when the person presses Join. Feature `sessions`.</summary>
public interface IJoinSessionTrain
    : global::Trax.Effect.Services.ServiceTrain.IServiceTrain<
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.JoinInput,
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.SessionResult
    >;
