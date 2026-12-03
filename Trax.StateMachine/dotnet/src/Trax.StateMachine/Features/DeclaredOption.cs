namespace Trax.StateMachine.Features;

/// <summary>
/// One answer a declared decision may give: an option of a choice, <c>Yes</c> or <c>No</c>, or a level of a score.
/// <see cref="AtLeast"/> is the confidence in this answer below which it is not taken, and a <see cref="Costly"/>
/// one may only be taken on a rule that reads more than the judged field.
/// </summary>
internal sealed record DeclaredOption(
    string Name,
    string? Description,
    double? AtLeast,
    bool Costly
);
