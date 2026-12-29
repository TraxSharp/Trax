namespace Trax.Mediator.Testing.Tests.Hosted;

/// <summary>What <see cref="FarewellJunction"/> needs, and what no test of <see cref="GreetTrain"/> registers.</summary>
public sealed class Farewell(string word)
{
    public string Word { get; } = word;
}
