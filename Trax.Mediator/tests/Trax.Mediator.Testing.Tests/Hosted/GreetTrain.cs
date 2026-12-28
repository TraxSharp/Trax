namespace Trax.Mediator.Testing.Tests.Hosted;

// The real Trax types, imported here so they win over the stand-ins of the namespace this one is in.
using Trax.Core.Functional;
using Trax.Effect.Services.ServiceTrain;

public sealed class GreetTrain : ServiceTrain<GreetInput, GreetOutput>, IGreetTrain
{
    protected override Task<Either<Exception, GreetOutput>> Junctions() =>
        Chain<GreetJunction>().Resolve();
}
