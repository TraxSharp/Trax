namespace Trax.Core.Decisions;

/// <summary>
/// The answer to a <see cref="DataQuestion"/>, put in Memory when it is decided. Memory holds one
/// at a time, so each <c>Decide</c> that asks a data question asks only that one.
/// </summary>
/// <param name="Key">The question's <see cref="DataQuestion.Key"/>.</param>
/// <param name="Choice">
/// The option the answer comes to: the chosen option of a choice, the level a score rounds to
/// (halves round up), or <c>Yes</c> or <c>No</c> for a yes/no question, by which side of 0.5 the
/// probability of yes falls (0.5 is yes).
/// </param>
/// <param name="Confidence">
/// How sure the decider was of <paramref name="Choice"/>, from 0 to 1. For a yes/no question it is
/// the probability of the side chosen: the probability of yes for <c>Yes</c>, one minus it for
/// <c>No</c>.
/// </param>
/// <param name="Unsure">
/// True when <paramref name="Confidence"/> is below the bar the chosen option requires (its own
/// <see cref="DataOption.RequireConfidence"/>, else the question's), so the choice is not to be
/// followed. The decision is still made and recorded; what an unsure decision does is the train's
/// to say.
/// </param>
/// <param name="Probabilities">
/// Each option's probability, by name, when the decider gave them. For a yes/no question, both
/// sides.
/// </param>
/// <param name="Model">The model that decided, as the decider named it, or null for one that is not a model.</param>
public sealed record DataDecision(
    string Key,
    string Choice,
    double Confidence,
    bool Unsure,
    IReadOnlyDictionary<string, double>? Probabilities,
    string? Model
)
{
    /// <summary>For a score, the position the decider gave, from 0 (the lowest level); else null.</summary>
    public double? Score { get; init; }
}
