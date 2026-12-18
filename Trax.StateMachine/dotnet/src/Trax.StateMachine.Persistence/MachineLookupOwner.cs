using Trax.Effect.Enums;

namespace Trax.StateMachine.Persistence;

/// <summary>
/// The instance a lookup is run for, and who owns it. A lookup registered with
/// <see cref="StateMachineOptions.Lookup"/> runs for the instance's owner, not for whoever sent the move: a support
/// agent's move on a customer's return looks up the customer's order. A delegate that takes a parameter of this type
/// is given it; read the data as <see cref="UserKey"/>, never as the caller.
/// </summary>
/// <param name="Machine">The id of the machine whose move reads the lookup.</param>
/// <param name="InstanceId">The instance that moves.</param>
/// <param name="OwnerKind">Whether a user or the system owns the instance.</param>
/// <param name="UserKey">The owning user's key, or null when the system owns the instance.</param>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/statemachine-api/rules#behavior">SDK reference</seealso>
public sealed record MachineLookupOwner(
    string Machine,
    Guid InstanceId,
    SnapshotOwnerKind OwnerKind,
    string? UserKey
);
