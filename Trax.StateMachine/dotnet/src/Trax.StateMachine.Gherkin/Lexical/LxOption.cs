namespace Trax.StateMachine.Gherkin.Lexical;

/// <summary>An <c>Option:</c> or a <c>Level:</c> line: the answer's name, what it means, its bar and whether it is costly.</summary>
internal sealed record LxOption(
    string Name,
    string? Description,
    double? AtLeast,
    bool Costly,
    bool Level,
    int Line
);
