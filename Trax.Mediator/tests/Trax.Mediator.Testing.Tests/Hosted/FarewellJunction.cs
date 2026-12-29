namespace Trax.Mediator.Testing.Tests.Hosted;

using Trax.Core.Junction;

/// <summary>Says goodbye with the word the container's <see cref="Farewell"/> holds.</summary>
public sealed class FarewellJunction(Farewell farewell) : Junction<FarewellInput, GreetOutput>
{
    public override Task<GreetOutput> Run(FarewellInput input) =>
        Task.FromResult(new GreetOutput($"{farewell.Word}, {input.Name}"));
}
