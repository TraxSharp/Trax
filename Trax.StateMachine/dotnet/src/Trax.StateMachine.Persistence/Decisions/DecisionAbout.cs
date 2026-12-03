using Trax.Core.Decisions;

namespace Trax.StateMachine.Persistence.Decisions;

/// <summary>
/// What a decider is handed as the state of a decision <see cref="IDecideTrain"/> asks
/// (<see cref="DecisionRequest.State"/>): the value of the one context field the decision judges, and nothing else of
/// the instance.
/// </summary>
/// <param name="About">The judged field's value: the text of a string, the JSON of anything else.</param>
public sealed record DecisionAbout(string About)
{
    /// <summary>The question asked about it, read from the host file. Not serialized, so a model never sees it twice.</summary>
    internal DataQuestion? Question { get; init; }
}
