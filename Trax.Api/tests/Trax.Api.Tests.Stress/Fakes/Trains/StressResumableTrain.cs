using Trax.Core.Functional;
using Trax.Effect.Services.ServiceTrain;

namespace Trax.Api.Tests.Stress.Fakes.Trains;

/// <summary>
/// <c>StressFetch → Checkpoint&lt;StressFetched&gt; → StressFinish</c>: a train with a checkpoint,
/// so the suite has a failed run that <c>resumeExecution</c> can resume. Run once by the resume
/// stress test, failing in <see cref="StressFinish"/>.
/// </summary>
public class StressResumableTrain : ServiceTrain<StressProbeInput, Unit>, IStressResumableTrain
{
    protected override Task<Either<Exception, Unit>> Junctions() =>
        Chain<StressFetch>().Checkpoint<StressFetched>().Chain<StressFinish>().Resolve();
}
