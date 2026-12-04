namespace Trax.Samples.ContractSchema.E2E.Fixtures;

public sealed record JoinInputView(string IdempotencyKey, string Session);
