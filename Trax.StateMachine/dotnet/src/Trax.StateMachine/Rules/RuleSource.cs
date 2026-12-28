namespace Trax.StateMachine;

/// <summary>Where a rule reads its field from: the snapshot's context, or the trigger's input.</summary>
public enum RuleSource
{
    /// <summary>The snapshot's context object.</summary>
    Context,

    /// <summary>The trigger's input; absent when the trigger was fired without input.</summary>
    Input,

    /// <summary>
    /// A value the server's named lookup gave for the move, read by its name from <see cref="Facts.Lookups"/>. A rule
    /// that reads a lookup the move was not given is false.
    /// </summary>
    Lookup,
}
