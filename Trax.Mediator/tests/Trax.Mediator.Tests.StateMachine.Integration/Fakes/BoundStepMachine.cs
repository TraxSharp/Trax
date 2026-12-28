namespace Trax.Mediator.Tests.StateMachine.Integration.Fakes;

public sealed class BoundStepMachine : StageMachine<IBoundStepTrain, BoundInput, JobOutput>
{
    protected override string Id => "bound-step-stage";

    protected override BoundInput Input(string source) => new(source);
}
