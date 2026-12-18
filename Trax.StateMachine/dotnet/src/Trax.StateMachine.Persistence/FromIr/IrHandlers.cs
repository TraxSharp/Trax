using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Trax.Effect.Attributes;
using Trax.StateMachine.Features;

namespace Trax.StateMachine.Persistence.FromIr;

/// <summary>
/// The C# a host entry binds to what a machine's IR names (ADR <c>Trax.Docs/adr/0058</c>): the <c>ISnapshotEffect</c>
/// interface each effect-bound trigger runs, and the handler of each custom rule, custom reduction and version step.
/// </summary>
internal sealed record IrHandlers(
    IReadOnlyDictionary<string, Type> Effects,
    IReadOnlyDictionary<string, ICustomRule> Rules,
    IReadOnlyDictionary<string, ICustomReduction> Reductions,
    IReadOnlyDictionary<int, IMachineMigration> Migrations
)
{
    /// <summary>The context fields each lookup run as a registered delegate is given, by name.</summary>
    internal IReadOnlyDictionary<string, IReadOnlyList<string>> LookupParameters { get; init; } =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

    /// <summary>The <c>IMachineLookup</c> class each lookup the IR's rules read is bound to, by name.</summary>
    internal IReadOnlyDictionary<string, Type> Lookups { get; init; } =
        new Dictionary<string, Type>(StringComparer.Ordinal);

    internal static readonly IrHandlers None = new(
        new Dictionary<string, Type>(StringComparer.Ordinal),
        new Dictionary<string, ICustomRule>(StringComparer.Ordinal),
        new Dictionary<string, ICustomReduction>(StringComparer.Ordinal),
        new Dictionary<int, IMachineMigration>()
    );
}
