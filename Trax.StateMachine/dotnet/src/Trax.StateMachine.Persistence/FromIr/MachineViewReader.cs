using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Trax.Effect.Data.Services.DataContext;
using Trax.Effect.Enums;
using Trax.StateMachine.Features;

namespace Trax.StateMachine.Persistence.FromIr;

/// <summary>
/// Reads one view for one caller: the caller's newest instances of each user machine it reads, at most a limit of them,
/// newest last, and the system instance of each system machine at its key. A caller in a role a machine lets read every
/// owner's instances (<c>ReadBy</c>) gets every owner's newest instead, and each row of another owner's instance is
/// recorded as a read (<c>trax.machine_read</c>, via <c>view:&lt;name&gt;</c>) before the view is returned. Each
/// instance is its id and the view's fields of that machine: a state as its label when the view gives one, a context
/// field as stored. The view's read rule is checked by the caller of this, before it reads; each user machine's own read
/// rule is checked here, as its <c>get</c> checks it, and a machine that admits the caller neither way reads as no
/// instances. A system machine declares no read rule of its own.
/// </summary>
[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(
    System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.All
)]
internal static class MachineViewReader
{
    /// <summary>
    /// The view as JSON: one key per machine it reads, a list of at most <paramref name="rowLimit"/> rows for a user
    /// machine and one row (or null) for a system machine. A push reads the view again after each write it may see, and
    /// passes the same <paramref name="recorded"/> to each read: a row of another owner's instance is recorded the first
    /// time the stream shows it, not on every read.
    /// </summary>
    internal static async Task<JsonObject> Read(
        IDataContext context,
        HostView view,
        Actor.Client caller,
        IReadOnlyDictionary<string, IMachine> machines,
        int rowLimit,
        TimeProvider time,
        CancellationToken cancellationToken,
        ISet<long>? recorded = null
    )
    {
        var result = new JsonObject();
        var reads = new List<MachineReads.Read>();
        foreach (var read in view.Reads)
        {
            var fields = view
                .Fields.Where(f => string.Equals(f.Machine, read.Machine, StringComparison.Ordinal))
                .ToList();
            result[read.Machine] = read.Key is { } key
                ? await ReadSystemRow(context, read.Machine, key, fields, cancellationToken)
                    .ConfigureAwait(false)
                : await ReadUserRows(
                        context,
                        (view.Name, read.Machine, fields),
                        caller,
                        machines,
                        rowLimit,
                        reads,
                        cancellationToken
                    )
                    .ConfigureAwait(false);
        }
        if (recorded is not null)
            reads = [.. reads.Where(r => recorded.Add(r.RowId))];
        await MachineReads.Record(context, reads, time, cancellationToken).ConfigureAwait(false);
        return result;
    }

    // The newest rows of one user machine the caller may read: its own, or every owner's for a caller the machine lets
    // read them all, whose rows of other owners' instances are added to reads.
    private static async Task<JsonArray> ReadUserRows(
        IDataContext context,
        (string View, string Machine, List<ViewField> Fields) at,
        Actor.Client caller,
        IReadOnlyDictionary<string, IMachine> machines,
        int rowLimit,
        List<MachineReads.Read> reads,
        CancellationToken cancellationToken
    )
    {
        // A machine served some other way than from features has no rules to hold the caller to: it is left out.
        if (
            !machines.TryGetValue(at.Machine, out var machine)
            || machine is not IMachineInternals internals
        )
            return [];
        var userKey = caller.UserKey;
        var across = await CallerRules
            .ReadsAcross(caller, internals.Rules, cancellationToken)
            .ConfigureAwait(false);
        if (
            !across
            && !await CallerRules
                .MayRead(caller, internals.Rules, cancellationToken)
                .ConfigureAwait(false)
        )
            return [];
        var rows = await context
            .SnapshotDrafts.AsNoTracking()
            .Where(d =>
                d.Machine == at.Machine
                && d.OwnerKind == SnapshotOwnerKind.User
                && d.UserKey != null
                && (across || d.UserKey == userKey)
            )
            .OrderByDescending(d => d.RowId)
            .Take(rowLimit)
            .Select(d => new
            {
                d.Id,
                d.RowId,
                d.UserKey,
                d.State,
                d.Context,
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        foreach (
            var r in rows.Where(r => !string.Equals(r.UserKey, userKey, StringComparison.Ordinal))
        )
            reads.Add(new(at.Machine, r.Id, r.RowId, r.UserKey ?? "", userKey, $"view:{at.View}"));
        // Read newest first to take the newest; listed oldest first, as a view always lists them.
        rows.Reverse();
        return new JsonArray(
            rows.Select(r => (JsonNode?)Row(r.Id, r.State, r.Context, at.Fields)).ToArray()
        );
    }

    // The one row of a system machine, at the key the view names; null before it is started.
    private static async Task<JsonNode?> ReadSystemRow(
        IDataContext context,
        string machine,
        string key,
        List<ViewField> fields,
        CancellationToken cancellationToken
    )
    {
        var id = SystemInstanceStarter.IdOf(machine, key);
        var row = await context
            .SnapshotDrafts.AsNoTracking()
            .Where(d =>
                d.Id == id && d.Machine == machine && d.OwnerKind == SnapshotOwnerKind.System
            )
            .Select(d => new
            {
                d.Id,
                d.State,
                d.Context,
            })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return row is null ? null : Row(row.Id, row.State, row.Context, fields);
    }

    private static JsonObject Row(
        Guid id,
        string state,
        string stored,
        IReadOnlyList<ViewField> fields
    )
    {
        var context = JsonNode.Parse(stored) as JsonObject ?? [];
        var row = new JsonObject { ["id"] = id.ToString() };
        foreach (var field in fields)
            row[field.Name] = field.IsState
                ? field.Labels?.GetValueOrDefault(state) ?? state
                : context[field.Source]?.DeepClone();
        return row;
    }
}
