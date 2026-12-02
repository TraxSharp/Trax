namespace Trax.Core.Decisions;

/// <summary>
/// One option, level, or yes or no of a <see cref="DataQuestion"/>.
/// </summary>
/// <param name="Name">
/// The name an answer uses: 1 to <see cref="QuestionKey.MaxLength"/> ASCII letters, digits,
/// <c>_</c>, <c>-</c> or <c>.</c>. A yes/no question's options are named <c>Yes</c> and <c>No</c>.
/// </param>
/// <param name="Description">What the option means, as the decider is told it.</param>
/// <param name="RequireConfidence">
/// The confidence, from 0 to 1, an answer needs for this option to be taken, overriding
/// <see cref="DataQuestion.RequireConfidence"/>. Give the option with the gravest consequence the
/// highest bar.
/// </param>
public sealed record DataOption(
    string Name,
    string? Description = null,
    double? RequireConfidence = null
);
