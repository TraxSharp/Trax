namespace Trax.StateMachine;

/// <summary>
/// The total result of an <see cref="SnapshotMachine{TState,TTrigger}.Advance(Snapshot, string, System.Text.Json.Nodes.JsonNode?)"/>. Exactly one of
/// <see cref="Transitioned"/> or <see cref="Rejected"/> — never an exception.
/// </summary>
public abstract record AdvanceResult
{
    /// <summary>The trigger was accepted; <see cref="Snapshot"/> is the validated successor.</summary>
    public sealed record Transitioned(Snapshot Snapshot) : AdvanceResult;

    /// <summary>The trigger was declined; <see cref="Reason"/> says why.</summary>
    public sealed record Rejected(RefusalCode Reason, string? Detail = null) : AdvanceResult
    {
        /// <summary>The exception behind an <c>INTERNAL_ERROR</c>, kept for the server's log and never in <see cref="Detail"/>.</summary>
        internal Exception? Exception { get; init; }
    }

    // Private ctor seals the hierarchy to the two nested cases above.
    private AdvanceResult() { }
}
