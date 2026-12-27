namespace Trax.Mediator.Tests.StateMachine.Integration.Fakes;

/// <summary>A class with a Run of its own and no junction base, whose parameters are bound one by one.</summary>
public sealed class BoundStep
{
    public Task<JobOutput> Run(BoundInput input, CancellationToken cancellationToken) =>
        Task.FromResult(new JobOutput());
}
