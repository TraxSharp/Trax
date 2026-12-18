using System.Text.Json.Nodes;

namespace Trax.StateMachine;

/// <summary>
/// The language-neutral, serializable state of a machine instance — the only thing that
/// crosses the wire or lands in a database row. Both the C# backend and a TypeScript client
/// read and write this exact shape:
///
/// <code>
/// { "machine": "turnstile", "version": 1, "state": "Locked", "context": { } }
/// </code>
///
/// <para><b>State</b> is the machine's state token as a string (an enum name on the C# side,
/// a string-literal union member on the TypeScript side). <b>Context</b> is the per-state data,
/// discriminated by <see cref="State"/> — the mechanism that makes an illegal (state, data)
/// pair unrepresentable. A snapshot is only ever produced by
/// <see cref="SnapshotMachine{TState,TTrigger}.Rehydrate"/> (which validates it) or by
/// <see cref="SnapshotMachine{TState,TTrigger}.Advance(Snapshot, string, System.Text.Json.Nodes.JsonNode?)"/> (which produces a validated successor),
/// so a <see cref="Snapshot"/> in hand is always well-formed for its definition.</para>
/// </summary>
public sealed record Snapshot
{
    /// <summary>Identifier of the machine definition this snapshot belongs to.</summary>
    public required string Machine { get; init; }

    /// <summary>Definition version the snapshot was produced against (drives migration decisions).</summary>
    public required int Version { get; init; }

    /// <summary>The current state token.</summary>
    public required string State { get; init; }

    /// <summary>The per-state context data. Shape is discriminated by <see cref="State"/>.</summary>
    public required JsonObject Context { get; init; }

    /// <summary>
    /// What writing this snapshot does to its row's timer: set by the engine on a snapshot a transition produced, and
    /// by the draft service on one it writes. Null when nothing said, so a store decides from the machine's timers.
    /// Never part of the wire or of equality.
    /// </summary>
    internal SnapshotTimer? Timer { get; init; }

    /// <summary>
    /// Whether the write of this snapshot is the server's (true) or a client's (false), which the store records on the
    /// row; null leaves what the row records. Set by the draft service on a snapshot it writes. Never part of the wire
    /// or of equality.
    /// </summary>
    internal bool? ServerRecord { get; init; }

    // A JsonObject compares by reference, which would break value equality for a record whose
    // whole point is data equality. Compare context structurally so two snapshots with equal
    // JSON are equal (this is what the conformance and round-trip tests assert on).
    /// <summary>
    /// Value equality over <see cref="Machine"/>, <see cref="Version"/>, <see cref="State"/> and a deep,
    /// structural comparison of <see cref="Context"/> (a <see cref="JsonObject"/> otherwise compares by
    /// reference).
    /// </summary>
    /// <param name="other">The snapshot to compare with.</param>
    public bool Equals([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] Snapshot? other) =>
        other is not null
        && string.Equals(Machine, other.Machine, StringComparison.Ordinal)
        && Version == other.Version
        && string.Equals(State, other.State, StringComparison.Ordinal)
        && JsonNode.DeepEquals(Context, other.Context);

    /// <summary>
    /// Hashes <see cref="Machine"/>, <see cref="Version"/> and <see cref="State"/> only; the context is left
    /// out so snapshots that are equal by <see cref="Equals(Snapshot)"/> always share a hash.
    /// </summary>
    public override int GetHashCode() => HashCode.Combine(Machine, Version, State);
}
