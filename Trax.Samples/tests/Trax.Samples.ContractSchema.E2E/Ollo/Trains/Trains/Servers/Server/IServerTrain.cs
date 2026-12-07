namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Servers.Server;

/// <summary>Answers Query.server. Discovery. Needs no sign-in. Ollo keeps it 15 minutes.</summary>
public interface IServerTrain
    : global::Trax.Effect.Services.ServiceTrain.IServiceTrain<
        ServerInput,
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.Server
    >;
