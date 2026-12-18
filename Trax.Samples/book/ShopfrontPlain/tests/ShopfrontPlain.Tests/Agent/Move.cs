namespace ShopfrontPlain.Tests.Agent;

// What one of the agent's moves did: the state it reached, or the hub's refusal.
internal sealed record Move(string? State, string? Problem, string? Message);
