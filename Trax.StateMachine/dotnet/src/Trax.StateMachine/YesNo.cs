namespace Trax.StateMachine;

/// <summary>
/// The two answers of a yes or no decision, for
/// <see cref="IMachineBuilder{TState,TTrigger}.DecidesYesNo{TQuestion}"/>: where each goes, and its bar or its
/// <c>Costly</c> mark.
/// </summary>
public enum YesNo
{
    /// <summary>Yes: the decider found yes the likelier answer.</summary>
    Yes,

    /// <summary>No: the decider found no the likelier answer.</summary>
    No,
}
