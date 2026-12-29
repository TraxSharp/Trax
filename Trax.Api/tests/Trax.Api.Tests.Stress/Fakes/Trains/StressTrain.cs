using Trax.Api.Tests.Stress.Fakes.Trains;
using Trax.Core.Functional;
using Trax.Effect.Services.ServiceTrain;

namespace Trax.Stress.Trains;

/// <summary>The implementation of <see cref="IStressTrain"/>. Never executed.</summary>
public class StressTrain : ServiceTrain<StressProbeInput, Unit>, IStressTrain
{
    protected override async Task<Either<Exception, Unit>> Junctions() => Resolve();
}
