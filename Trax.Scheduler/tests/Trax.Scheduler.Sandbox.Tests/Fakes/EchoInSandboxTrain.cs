using Trax.Core.Functional;
using Trax.Effect.Services.ServiceTrain;
using Trax.Scheduler.Services.Sandbox;

namespace Trax.Scheduler.Sandbox.Tests.Fakes;

/// <summary>
/// A [TraxSandbox] train that needs nothing a sandbox provides, so it would succeed if a hub ran
/// it in-process. <see cref="Ran"/> counts the times its junction ran.
/// </summary>
[TraxSandbox("escape", cpuMillicores: 500, memoryMiB: 192, diskMiB: 8, timeoutSeconds: 30)]
public sealed class EchoInSandboxTrain : ServiceTrain<EchoRequest, string>, IEchoInSandboxTrain
{
    private static int _ran;

    /// <summary>How many times the junction ran in this process.</summary>
    public static int Ran => Volatile.Read(ref _ran);

    internal static void CountRun() => Interlocked.Increment(ref _ran);

    /// <inheritdoc />
    protected override Task<Either<Exception, string>> Junctions() =>
        Chain<EchoInSandbox>().Resolve();
}
