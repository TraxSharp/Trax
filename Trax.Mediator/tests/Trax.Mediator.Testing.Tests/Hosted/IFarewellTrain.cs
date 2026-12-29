namespace Trax.Mediator.Testing.Tests.Hosted;

// The real Trax types, imported here so they win over the stand-ins of the namespace this one is in.
using Trax.Effect.Services.ServiceTrain;

public interface IFarewellTrain : IServiceTrain<FarewellInput, GreetOutput>;
