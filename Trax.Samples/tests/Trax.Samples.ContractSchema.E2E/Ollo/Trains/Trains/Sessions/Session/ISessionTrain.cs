namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Sessions.Session;

/// <summary>Answers Query.session. One live session as the caller sees it now, targets included. Ollo reads it on join, after each contribution, on refresh, and when the push is refused or lost. Feature `sessions`.</summary>
public interface ISessionTrain
    : global::Trax.Effect.Services.ServiceTrain.IServiceTrain<
        SessionInput,
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.Session?
    >;
