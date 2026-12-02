using Trax.Core.Functional;
using Trax.Effect.Services.ServiceTrain;

namespace Trax.Scheduler.Tests.Integration.Fakes.Trains;

/// <summary>Interface for the sandboxed scheduler test train.</summary>
public interface ISandboxedSchedulerTestTrain : IServiceTrain<SandboxedSchedulerTestInput, Unit>;
