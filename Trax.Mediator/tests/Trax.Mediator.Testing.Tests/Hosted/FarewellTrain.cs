namespace Trax.Mediator.Testing.Tests.Hosted;

// The real Trax types, imported here so they win over the stand-ins of the namespace this one is in.
using Trax.Core.Functional;
using Trax.Effect.Services.ServiceTrain;

/// <summary>
/// A train beside <see cref="GreetTrain"/> in this assembly, so a test of one shows the other's wiring is not its
/// concern.
/// </summary>
public sealed class FarewellTrain : ServiceTrain<FarewellInput, GreetOutput>, IFarewellTrain
{
    protected override Task<Either<Exception, GreetOutput>> Junctions() =>
        Chain<FarewellJunction>().Resolve();
}
