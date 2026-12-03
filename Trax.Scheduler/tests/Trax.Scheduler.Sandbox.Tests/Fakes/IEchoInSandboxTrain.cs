using Trax.Effect.Services.ServiceTrain;

namespace Trax.Scheduler.Sandbox.Tests.Fakes;

/// <inheritdoc cref="EchoInSandboxTrain" />
public interface IEchoInSandboxTrain : IServiceTrain<EchoRequest, string>;
