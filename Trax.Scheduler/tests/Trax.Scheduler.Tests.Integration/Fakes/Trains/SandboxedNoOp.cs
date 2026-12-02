using Trax.Core.Functional;
using Trax.Core.Junction;

namespace Trax.Scheduler.Tests.Integration.Fakes.Trains;

/// <summary>Does nothing, successfully.</summary>
internal sealed class SandboxedNoOp : Junction<SandboxedSchedulerTestInput, Unit>
{
    public override Task<Unit> Run(SandboxedSchedulerTestInput input) =>
        Task.FromResult(Unit.Default);
}
