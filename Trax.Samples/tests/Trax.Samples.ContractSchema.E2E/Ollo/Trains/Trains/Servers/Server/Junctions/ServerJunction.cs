using HotChocolate.Subscriptions;
using Trax.Api.Auth;
using Trax.Core.Junction;
using Models = Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Servers.Server.Junctions;

public sealed class ServerJunction : Junction<ServerInput, Models.Server>
{
    public override Task<Models.Server> Run(ServerInput input) =>
        Task.FromResult(
            new Models.Server
            {
                Name = "Widgets",
                Version = 2,
                Features = ["filing", "sessions"],
            }
        );
}
