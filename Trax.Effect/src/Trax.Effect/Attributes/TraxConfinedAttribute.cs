namespace Trax.Effect.Attributes;

/// <summary>
/// The base of an attribute that confines a train to the processes that registered a given
/// service. In any other process the train refuses to run and to run its queue hooks, so none of
/// its junctions, <c>OnStarted</c>, <c>QueueSubjectKey</c> or <c>OnQueue</c> executes there.
/// Trax.Scheduler's <c>[TraxSandbox]</c> is one: its train runs only inside a sandbox.
/// </summary>
/// <remarks>
/// The check is in <c>ServiceTrain</c> itself, so it holds on every path that reaches the train:
/// the mediator, the scheduler, a run started from the API, or the train injected and run
/// directly. It fails closed: a process without the service, including one with no container
/// at all, refuses. A class derived from a confined train is confined too.
/// </remarks>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/attributes/trax-confined">SDK reference</seealso>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public abstract class TraxConfinedAttribute : Attribute
{
    /// <summary>The service only the processes the train may run in register.</summary>
    public abstract Type Host { get; }

    /// <summary>The message the refusal carries, for a train of type <paramref name="train"/>.</summary>
    /// <param name="train">The train's class.</param>
    public abstract string Refusal(Type train);
}
