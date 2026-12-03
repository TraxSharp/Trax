namespace Trax.Cli.Machines.Decisions;

/// <summary>
/// One recorded answer in a features directory's answers file: what the decider said about one labelled case, and
/// what it was asked, so a later check can tell whether the answer still stands for the case as the features say it.
/// </summary>
/// <param name="Key">The case.</param>
/// <param name="Line">The line of its When when it was recorded, for a reader; never compared.</param>
/// <param name="Fingerprint">The decision's public fingerprint, as a host records it.</param>
/// <param name="Decider">The decider key the decision names.</param>
/// <param name="Model">The model that answered.</param>
/// <param name="Text">The SHA-256 of the judged text's UTF-8, as lowercase hex. Never the text.</param>
/// <param name="Answer">The answer, or null when there was none that fits.</param>
/// <param name="Failed">
/// Why there is no <paramref name="Answer"/>: <see cref="NoAnswer"/> or <see cref="Unfit"/>; null when there is one.
/// </param>
internal sealed record AnswerEntry(
    AnswerKey Key,
    long Line,
    string Fingerprint,
    string Decider,
    string Model,
    string Text,
    RecordedChoice? Answer,
    string? Failed
)
{
    /// <summary>The decider answered every question but this one.</summary>
    internal const string NoAnswer = "no-answer";

    /// <summary>The decider's answer does not fit the decision: not an option, or a confidence outside 0 to 1.</summary>
    internal const string Unfit = "unfit";
}
