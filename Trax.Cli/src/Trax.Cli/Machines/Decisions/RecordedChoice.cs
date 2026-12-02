namespace Trax.Cli.Machines.Decisions;

/// <summary>
/// A decider's answer as recorded: the option it comes to, how sure, and the probabilities and score when it gave them.
/// Never the decider's words.
/// </summary>
/// <param name="Choice">The option, level, or <c>Yes</c> or <c>No</c> the answer comes to.</param>
/// <param name="Confidence">How sure it was of <paramref name="Choice"/>, from 0 to 1.</param>
/// <param name="Probabilities">Each option's probability, by name, when it gave them.</param>
/// <param name="Score">For a score, the position it gave, from 0 (the lowest level).</param>
internal sealed record RecordedChoice(
    string Choice,
    double Confidence,
    IReadOnlyDictionary<string, double>? Probabilities,
    double? Score
);
