using Trax.Effect.Services.ServiceTrain;

namespace Trax.Mediator.Tests.StateMachine.Integration.Fakes;

public interface IBoundStepTrain : IServiceTrain<BoundInput, JobOutput>;
