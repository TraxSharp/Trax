namespace Trax.StateMachine.Persistence.Decisions;

/// <summary>
/// The output of <see cref="IDecideTrain"/>, which a deciding state's outcomes route on.
/// </summary>
/// <param name="Choice">
/// The answer taken: an option of a choice, <c>Yes</c> or <c>No</c>, or a level of a score. Null when the decider was
/// unsure, its confidence below the answer's bar.
/// </param>
/// <param name="Confidence">How sure the decider was of the answer it gave, from 0 to 1.</param>
public sealed record DecisionChosen(string? Choice, double Confidence);
