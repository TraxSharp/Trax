namespace ShopfrontRecordings;

// One row of trax.decision as the recorder reads it, its JSON columns as text.
internal sealed class DecisionRow
{
    public string QuestionKey { get; init; } = "";
    public string? Answer { get; init; }
    public string? Routes { get; init; }
    public string? Shadows { get; init; }
}
