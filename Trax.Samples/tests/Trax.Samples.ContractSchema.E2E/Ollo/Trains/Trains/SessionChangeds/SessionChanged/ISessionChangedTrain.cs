namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.SessionChangeds.SessionChanged;

/// <summary>Answers each event on the topic of Subscription.sessionChanged for its subscriber. Pushed when a session the caller has joined changes: its state, its targets, its actions, its people. Refused for a session the caller hasn't joined. Ollo re-reads `session` when the socket is refused or drops, and every 60 seconds while there is no socket.</summary>
public interface ISessionChangedTrain
    : global::Trax.Effect.Services.ServiceTrain.IServiceTrain<
        SessionChangedInput,
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.Session
    >;
