using Trax.Samples.ContractSchema.E2E.Ollo.Trains.Servers.Server.Junctions;

namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Servers.Server;

/// <summary>Answers Query.server. Discovery. Needs no sign-in. Ollo keeps it 15 minutes.</summary>
// The schema says discovery needs no sign-in.
[global::Trax.Effect.Attributes.TraxAllowAnonymous]
// A host's own /trax/graphql needs a query of its own to start; this one is it.
[global::Trax.Effect.Attributes.TraxQuery(Namespace = "ollo")]
public class ServerTrain
    : global::Trax.Effect.Services.ServiceTrain.ServiceTrain<
        ServerInput,
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.Server
    >,
        IServerTrain
{
    protected override global::System.Threading.Tasks.Task<global::Trax.Core.Functional.Either<
        global::System.Exception,
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.Server
    >> Junctions() => Chain<ServerJunction>().Resolve();
}
