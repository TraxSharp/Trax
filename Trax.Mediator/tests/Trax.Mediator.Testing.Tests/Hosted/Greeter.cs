namespace Trax.Mediator.Testing.Tests.Hosted;

/// <summary>What <see cref="GreetTrain"/> greets with, registered by the test.</summary>
public class Greeter(string word)
{
    public string Word { get; } = word;
}
