namespace Trax.StateMachine.Gherkin.Lexical;

internal sealed class LxTrigger(string name, string phrase, int line)
{
    internal string Name { get; } = name;
    internal string Phrase { get; } = phrase;
    internal int Line { get; } = line;
    internal List<LxField> Input { get; } = [];
    internal LxReduce? Reduce { get; set; }
    internal string? Guard { get; set; }
    internal int GuardLine { get; set; }

    // The guards the move also needs after its guard, in order, with the line each is named on.
    internal List<(string Name, int Line)> Checks { get; } = [];
    internal LxEffect? Effect { get; set; }

    // The actors whose people fire it on every owner's instances, and the line that names them.
    internal List<string>? MovedBy { get; set; }
    internal int MovedByLine { get; set; }
}
