namespace Trax.Core.Decisions;

/// <summary>What kind of answer a <see cref="DataQuestion"/> asks for.</summary>
public enum DataQuestionKind
{
    /// <summary>One of the options, answered with a <see cref="ChoiceAnswer"/>.</summary>
    Choice,

    /// <summary>
    /// The probability of yes, answered with a <see cref="YesNoAnswer"/>. Its options, when it
    /// has any, are named <c>Yes</c> and <c>No</c>.
    /// </summary>
    YesNo,

    /// <summary>
    /// A place on the options, which are levels from lowest to highest, answered with a
    /// <see cref="ScoreAnswer"/>.
    /// </summary>
    Score,
}
