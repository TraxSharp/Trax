using System.Text.Json.Nodes;

namespace Trax.StateMachine.Features;

/// <summary>
/// One machine of a host file. <see cref="SystemKey"/> is null for a machine its users own and for a keyed system
/// machine.
/// </summary>
internal sealed record HostMachine(
    string Id,
    string SchemaHash,
    string? SystemKey,
    AccessRule? Start,
    AccessRule? Read,
    IReadOnlyDictionary<string, TriggerAccess> Triggers,
    IReadOnlyDictionary<string, HostInvoke> Invokes
)
{
    /// <summary>
    /// A keyed system machine's key parts by name (<c>{ "system": { "keyedBy": [...] } }</c>): one instance per key,
    /// which host code starts and moves through <c>IMachineInstances</c>. The host starts none at startup.
    /// </summary>
    internal IReadOnlyList<string>? KeyedBy { get; init; }

    /// <summary>
    /// The roles whose callers read every owner's instances (<c>"readBy"</c>), or null when nobody reads an instance
    /// they do not own. It always names roles.
    /// </summary>
    internal AccessRule? ReadBy { get; init; }

    /// <summary>
    /// The triggers whose roles fire them on every owner's instances (<c>"movedBy"</c>), each one list of roles that
    /// <see cref="ReadBy"/> also names; empty when every trigger moves only the caller's own.
    /// </summary>
    internal IReadOnlyDictionary<string, AccessRule> MovedBy { get; init; } =
        new Dictionary<string, AccessRule>(StringComparer.Ordinal);

    /// <summary>
    /// The states the machine ends in when another machine's state spawned it, by state: <c>done</c> or
    /// <c>failed</c>.
    /// </summary>
    internal IReadOnlyDictionary<string, string> Ends { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Whether the system owns the machine's instances, at a fixed key or keyed.</summary>
    internal bool IsSystem => SystemKey is not null || KeyedBy is not null;

    /// <summary>The <c>ISnapshotEffect</c> interface each effect-bound trigger runs, by trigger, as a full name.</summary>
    internal IReadOnlyDictionary<string, string> Effects { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The <c>ICustomRule</c> type of each custom rule the IR names, by name, as a full name.</summary>
    internal IReadOnlyDictionary<string, string> Rules { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The <c>ICustomReduction</c> type of each custom reduction the IR names, by name, as a full name.</summary>
    internal IReadOnlyDictionary<string, string> Reductions { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The <c>IMachineLookup</c> class of each lookup the IR's rules read, by name, as a full name.</summary>
    internal IReadOnlyDictionary<string, string> Lookups { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// The context fields each lookup run as a delegate the host registers is given, in order, by name. A lookup is in
    /// this or in <see cref="Lookups"/>, not both.
    /// </summary>
    internal IReadOnlyDictionary<string, IReadOnlyList<string>> LookupParameters { get; init; } =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

    /// <summary>The <c>IMachineMigration</c> type of each version step, by the version it steps from.</summary>
    internal IReadOnlyDictionary<int, string> Migrations { get; init; } =
        new Dictionary<int, string>();
}
