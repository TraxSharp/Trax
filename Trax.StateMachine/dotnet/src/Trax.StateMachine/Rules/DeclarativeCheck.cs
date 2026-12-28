namespace Trax.StateMachine;

/// <summary>
/// One <see cref="TransitionCheck"/> as data: its rule, or null when it was declared with a delegate, and its message.
/// </summary>
/// <param name="Rule">The check's rule, or null for a delegate check, which the IR cannot carry.</param>
/// <param name="Message">What the refusal says when this check fails.</param>
public sealed record DeclarativeCheck(Rule? Rule, string Message);
