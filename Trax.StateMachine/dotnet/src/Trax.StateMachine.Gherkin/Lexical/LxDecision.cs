namespace Trax.StateMachine.Gherkin.Lexical;

/// <summary>A <c>Decision:</c> block: the question, its kind and the lines under it.</summary>
internal sealed class LxDecision(string id, string question, string kind, int line)
{
    internal string Id { get; } = id;
    internal string Question { get; } = question;

    /// <summary><c>choice</c>, <c>yesNo</c> or <c>score</c>, as the glossary writes it.</summary>
    internal string Kind { get; } = kind;
    internal int Line { get; } = line;
    internal string? About { get; set; }
    internal int AboutLine { get; set; }
    internal List<LxOption> Options { get; } = [];
    internal double? AtLeast { get; set; }
    internal int AtLeastLine { get; set; }
    internal int RefusesLine { get; set; }
    internal double? Eval { get; set; }
    internal int EvalLine { get; set; }
    internal string? Decider { get; set; }
    internal int DeciderLine { get; set; }
}
