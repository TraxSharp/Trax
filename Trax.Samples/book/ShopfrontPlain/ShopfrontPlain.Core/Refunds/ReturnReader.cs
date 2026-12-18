namespace ShopfrontPlain.Refunds;

// Reads a return's reason. It stands in for a model: a real shop registers one here. It reads only
// what it is handed, so the same return always gets the same answers.
public sealed class ReturnReader : IReturnReader
{
    private static readonly string[] OurMistakes =
    [
        "broken",
        "damaged",
        "cracked",
        "wrong",
        "late",
        "missing",
    ];

    public Task<ReturnReading> Read(
        string reason,
        decimal paid,
        CancellationToken cancellationToken
    )
    {
        var lower = reason.ToLowerInvariant();
        var ourMistake = OurMistakes.Any(word => lower.Contains(word, StringComparison.Ordinal));
        return Task.FromResult(
            new ReturnReading(
                ourMistake ? WhatWentWrong.OurMistake : WhatWentWrong.ChangedMind,
                paid <= 100m ? 0.93 : 0.35
            )
        );
    }
}
