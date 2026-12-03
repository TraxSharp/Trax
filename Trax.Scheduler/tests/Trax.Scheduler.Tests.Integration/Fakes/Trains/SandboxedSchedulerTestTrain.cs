using Trax.Core.Functional;
using Trax.Effect.Services.ServiceTrain;
using Trax.Scheduler.Services.Sandbox;

namespace Trax.Scheduler.Tests.Integration.Fakes.Trains;

/// <summary>
/// A [TraxSandbox] train whose junction needs nothing a sandbox provides, so it would succeed if a
/// hub ran it in-process.
/// </summary>
[TraxSandbox("default", cpuMillicores: 500, memoryMiB: 128, diskMiB: 8, timeoutSeconds: 30)]
public sealed class SandboxedSchedulerTestTrain
    : ServiceTrain<SandboxedSchedulerTestInput, Unit>,
        ISandboxedSchedulerTestTrain
{
    protected override Task<Either<Exception, Unit>> Junctions() =>
        Chain<SandboxedNoOp>().Resolve();
}
