using Shopfront.Tests.Generated;

namespace Shopfront.Tests.Agent;

// What one of the agent's moves did: the state it reached, or the hub's refusal.
internal sealed record Move(OrderReturnMachineState? State, RefusalCode? Problem, string? Message);
