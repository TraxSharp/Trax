namespace Trax.Mediator.Testing.Tests.Hosted;

using Trax.Core.Junction;

/// <summary>Greets the input's name with the word the container's <see cref="Greeter"/> holds.</summary>
public sealed class GreetJunction(Greeter greeter) : Junction<GreetInput, GreetOutput>
{
    public override Task<GreetOutput> Run(GreetInput input) =>
        Task.FromResult(new GreetOutput($"{greeter.Word}, {input.Name}"));
}
