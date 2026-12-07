namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.SessionChangeds.SessionChanged;

/// <summary>Admits a subscriber to Subscription.sessionChanged and answers the topic it hears, which the host sends events on with ITopicEventSender. It runs again on the socket's re-check, and a subscriber it no longer admits, or refuses, is ended.</summary>
public interface ISessionChangedTopicTrain
    : global::Trax.Effect.Services.ServiceTrain.IServiceTrain<SessionChangedInput, string>;
