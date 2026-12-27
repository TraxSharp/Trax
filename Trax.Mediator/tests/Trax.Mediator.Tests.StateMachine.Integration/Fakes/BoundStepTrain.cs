using Trax.Core.Functional;
using Trax.Effect.Services.ServiceTrain;

namespace Trax.Mediator.Tests.StateMachine.Integration.Fakes;

/// <summary>An inline step and a class with a Run of its own: a service train runs both as EffectJunctions.</summary>
public class BoundStepTrain : ServiceTrain<BoundInput, JobOutput>, IBoundStepTrain
{
    protected override Task<Either<Exception, JobOutput>> Junctions() =>
        Chain("Checked", (BoundInput input) => input).Chain<BoundStep>().Resolve();
}
