using Microsoft.EntityFrameworkCore;
using Trax.Effect.Configuration.Deploy;
using Trax.Effect.Data.Services.DataContext;
using Trax.Effect.Data.Utils;
using Trax.Effect.Enums;
using DrainRow = Trax.Effect.Models.Drain.Drain;

namespace Trax.Effect.Data.Services.Drain;

/// <summary>
/// Reads and writes the <c>trax.drain</c> row, and lists the work a drain waits on. Every caller goes through here:
/// the hosts that honour the drain, the operations service the console and the API share, and the process a deploy
/// starts with <c>--trax-drain</c>. Written in LINQ the three providers all run, compared on the caller's clock.
/// </summary>
internal static class DrainStore
{
    /// <summary>How many busy items a list carries at most; the total is counted apart.</summary>
    public const int BusyListCap = 50;

    /// <summary>The drain in force at <paramref name="now"/>, or null when there is none or it has lapsed.</summary>
    public static async Task<DrainRow?> ReadAsync(
        IDataContext context,
        DateTimeOffset now,
        CancellationToken ct
    )
    {
        var row = await context
            .Drains.AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == DrainRow.SingletonId, ct)
            .ConfigureAwait(false);
        return row is not null && DrainRow.Holds(row.Until, now) ? row : null;
    }

    /// <summary>Whether a drain is in force at <paramref name="now"/>.</summary>
    public static async Task<bool> IsDrainedAsync(
        IDataContext context,
        DateTimeOffset now,
        CancellationToken ct
    ) => await ReadAsync(context, now, ct).ConfigureAwait(false) is not null;

    /// <summary>
    /// Sets the drain to lapse at <paramref name="until"/>, replacing any drain already set, lapsed or not, and
    /// stamping it as started at <paramref name="now"/> by <paramref name="startedBy"/>.
    /// </summary>
    public static async Task SetAsync(
        IDataContext context,
        DateTimeOffset until,
        DateTimeOffset now,
        string startedBy,
        CancellationToken ct
    )
    {
        // Two callers setting it at once: the second insert hits the key and is retried as an update.
        for (var attempt = 0; ; attempt++)
        {
            var row = await context
                .Drains.FirstOrDefaultAsync(d => d.Id == DrainRow.SingletonId, ct)
                .ConfigureAwait(false);
            if (row is null)
            {
                row = new DrainRow();
                context.Drains.Add(row);
            }
            row.Until = until.UtcDateTime;
            row.StartedAt = now.UtcDateTime;
            row.StartedBy = startedBy;
            try
            {
                await context.SaveChanges(ct).ConfigureAwait(false);
                return;
            }
            catch (DbUpdateException) when (attempt == 0)
            {
                context.Reset();
            }
        }
    }

    /// <summary>
    /// Sets the drain as <see cref="SetAsync"/> does, unless a drain someone other than <paramref name="startedBy"/> set
    /// is in force at <paramref name="now"/>. Returns that drain, left as it is, or null when it set its own.
    /// </summary>
    /// <remarks>
    /// The update names who may be replaced in its condition, so an operator's drain set after a read is never
    /// overwritten. The in-memory provider translates no <c>ExecuteUpdate</c> and runs in one process; it reads and
    /// saves.
    /// </remarks>
    public static async Task<DrainRow?> SetUnlessHeldAsync(
        IDataContext context,
        DateTimeOffset until,
        DateTimeOffset now,
        string startedBy,
        CancellationToken ct
    )
    {
        var lapses = until.UtcDateTime;
        var started = now.UtcDateTime;
        for (var attempt = 0; ; attempt++)
        {
            if (
                Relational(context)
                && await ReplaceUnlessHeldAsync(context, lapses, started, startedBy, ct)
                    .ConfigureAwait(false)
            )
                return null;

            var row = await context
                .Drains.FirstOrDefaultAsync(d => d.Id == DrainRow.SingletonId, ct)
                .ConfigureAwait(false);
            if (
                row is not null
                && DrainRow.Holds(row.Until, now)
                && !string.Equals(row.StartedBy, startedBy, StringComparison.Ordinal)
            )
            {
                context.Reset();
                return row;
            }
            if (row is not null && Relational(context) && attempt < 2)
            {
                // Lapsed or its own since the update looked: the update replaces it, by its condition.
                context.Reset();
                continue;
            }
            if (row is null)
            {
                row = new DrainRow();
                context.Drains.Add(row);
            }
            row.Until = lapses;
            row.StartedAt = started;
            row.StartedBy = startedBy;
            try
            {
                await context.SaveChanges(ct).ConfigureAwait(false);
                return null;
            }
            // Another caller inserted or changed the row first: look again.
            catch (DbUpdateException) when (attempt < 2)
            {
                context.Reset();
            }
        }
    }

    /// <summary>
    /// Replaces the drain in one statement when it has lapsed at <paramref name="started"/> or
    /// <paramref name="startedBy"/> set it. Returns whether it did.
    /// </summary>
    private static async Task<bool> ReplaceUnlessHeldAsync(
        IDataContext context,
        DateTime lapses,
        DateTime started,
        string startedBy,
        CancellationToken ct
    ) =>
        await context
            .Drains.Where(d =>
                d.Id == DrainRow.SingletonId && (d.Until <= started || d.StartedBy == startedBy)
            )
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(d => d.Until, lapses)
                        .SetProperty(d => d.StartedAt, started)
                        .SetProperty(d => d.StartedBy, startedBy),
                ct
            )
            .ConfigureAwait(false) == 1;

    /// <summary>Ends the drain. Returns whether one was in force at <paramref name="now"/>; a lapsed row is deleted too.</summary>
    public static async Task<bool> ClearAsync(
        IDataContext context,
        DateTimeOffset now,
        CancellationToken ct
    )
    {
        var row = await context
            .Drains.FirstOrDefaultAsync(d => d.Id == DrainRow.SingletonId, ct)
            .ConfigureAwait(false);
        if (row is null)
            return false;
        var held = DrainRow.Holds(row.Until, now);
        context.Drains.Remove(row);
        try
        {
            await context.SaveChanges(ct).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another caller deleted it first; it is gone either way.
            context.Reset();
        }
        return held;
    }

    /// <summary>
    /// Ends the drain only when it is still <paramref name="owned"/>: started at the same time by the same actor. A drain
    /// set since by someone else is left as it is. Returns whether it ended one.
    /// </summary>
    /// <remarks>
    /// One statement with the owner in its condition, so a drain set between a read and the delete is never taken for
    /// this one. The in-memory provider translates no <c>ExecuteDelete</c> and runs in one process; it reads and deletes.
    /// </remarks>
    public static async Task<bool> ClearOwnedAsync(
        IDataContext context,
        DrainRow owned,
        CancellationToken ct
    )
    {
        if (Relational(context))
            return await Owned(context, owned).ExecuteDeleteAsync(ct).ConfigureAwait(false) == 1;

        var row = await Owned(context, owned).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        if (row is null)
            return false;
        context.Drains.Remove(row);
        try
        {
            await context.SaveChanges(ct).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            context.Reset();
            return false;
        }
        return true;
    }

    /// <summary>
    /// Ends the drain only when <paramref name="startedBy"/> set it, whenever that was. Returns the drain it ended, or
    /// the one it left because someone else set it, or neither when there was none.
    /// </summary>
    public static async Task<(DrainRow? Ended, DrainRow? Left)> ClearStartedByAsync(
        IDataContext context,
        string startedBy,
        CancellationToken ct
    )
    {
        // Each try ends only the drain it read, by its start and actor; one replaced in between is read again.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var row = await context
                .Drains.AsNoTracking()
                .FirstOrDefaultAsync(d => d.Id == DrainRow.SingletonId, ct)
                .ConfigureAwait(false);
            if (row is null)
                return (null, null);
            if (!string.Equals(row.StartedBy, startedBy, StringComparison.Ordinal))
                return (null, row);
            if (await ClearOwnedAsync(context, row, ct).ConfigureAwait(false))
                return (row, null);
            context.Reset();
        }
        return (null, null);
    }

    /// <summary>
    /// Sets the drain to lapse at <paramref name="until"/>, keeping when and by whom it was started, only when it is
    /// still <paramref name="owned"/>. Returns whether it did.
    /// </summary>
    /// <remarks>One statement with the owner in its condition, as <see cref="ClearOwnedAsync"/> is.</remarks>
    public static async Task<bool> HoldOwnedAsync(
        IDataContext context,
        DrainRow owned,
        DateTimeOffset until,
        CancellationToken ct
    )
    {
        var lapses = until.UtcDateTime;
        if (Relational(context))
            return await Owned(context, owned)
                    .ExecuteUpdateAsync(s => s.SetProperty(d => d.Until, lapses), ct)
                    .ConfigureAwait(false) == 1;

        var row = await Owned(context, owned).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        if (row is null)
            return false;
        row.Until = lapses;
        try
        {
            await context.SaveChanges(ct).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            context.Reset();
            return false;
        }
        return true;
    }

    /// <summary>The drain row, only while it is <paramref name="owned"/>: same start, same actor.</summary>
    private static IQueryable<DrainRow> Owned(IDataContext context, DrainRow owned)
    {
        // Postgres takes a timestamptz parameter only as UTC; a time read back from SQLite has no kind.
        var startedAt = DateTime.SpecifyKind(owned.StartedAt, DateTimeKind.Utc);
        var startedBy = owned.StartedBy;
        return context.Drains.Where(d =>
            d.Id == DrainRow.SingletonId && d.StartedAt == startedAt && d.StartedBy == startedBy
        );
    }

    private static bool Relational(IDataContext context) =>
        context is DbContext db && db.Database.IsRelational();

    /// <summary>
    /// Who an operator's drain is recorded as started by: <paramref name="startedBy"/>, unless it is the name a deploy's
    /// drain is recorded under (<see cref="TraxDrain.DeployActor"/>, in any case), which a deploy's resume ends and a
    /// deploy's drain replaces; then it is marked as an operator's.
    /// </summary>
    public static string OperatorActor(string startedBy) =>
        string.Equals(startedBy.Trim(), TraxDrain.DeployActor, StringComparison.OrdinalIgnoreCase)
            ? $"{startedBy.Trim()} (operator)"
            : startedBy;

    /// <summary>Whether <paramref name="row"/> is the drain <paramref name="other"/> was read as: same start, same actor.</summary>
    public static bool SameDrain(DrainRow row, DrainRow other) =>
        row.StartedAt == other.StartedAt
        && string.Equals(row.StartedBy, other.StartedBy, StringComparison.Ordinal);

    /// <summary>
    /// The work a drain waits on, at most <see cref="BusyListCap"/> items, runs first, with the total of each kind.
    /// </summary>
    /// <remarks>
    /// A run is busy while it is Pending or InProgress, unless it is one of <paramref name="ignoredTrains"/>, or it is
    /// Pending with its job still in the queue and claimed by no worker: that job waits in the database through the
    /// roll and the next hosts run it. A machine instance is busy while it is not at rest: an effect is in flight on
    /// it, or the run it invoked is busy.
    /// </remarks>
    public static async Task<(IReadOnlyList<DrainBusyItem> Items, int Total)> BusyAsync(
        IDataContext context,
        IReadOnlyCollection<string> ignoredTrains,
        CancellationToken ct
    )
    {
        var liveRuns = LiveRuns(context, ignoredTrains);
        var busyInstances = BusyInstances(context, ignoredTrains);

        var runTotal = await liveRuns.CountAsync(ct).ConfigureAwait(false);
        var instanceTotal = await busyInstances.CountAsync(ct).ConfigureAwait(false);

        var items = await BusyRunsAsync(liveRuns, ct).ConfigureAwait(false);
        var room = BusyListCap - items.Count;
        if (room > 0 && instanceTotal > 0)
            items.AddRange(await BusyInstancesAsync(busyInstances, room, ct).ConfigureAwait(false));

        return (items, runTotal + instanceTotal);
    }

    /// <summary>The runs a drain waits on: Pending or InProgress, less those <see cref="BusyAsync"/> leaves out.</summary>
    internal static IQueryable<Effect.Models.Metadata.Metadata> LiveRuns(
        IDataContext context,
        IReadOnlyCollection<string> ignoredTrains
    )
    {
        var ignored = ignoredTrains.ToList();
        return context.Metadatas.Where(m =>
            (m.TrainState == TrainState.Pending || m.TrainState == TrainState.InProgress)
            && !ignored.Contains(m.Name)
            && !(
                m.TrainState == TrainState.Pending
                && context.BackgroundJobs.Any(j => j.MetadataId == m.Id && j.FetchedAt == null)
            )
        );
    }

    /// <summary>The machine instances a drain waits on: an effect in flight, or the run it invoked is live.</summary>
    /// <remarks>
    /// The invoked run is found through <see cref="RunExternalId.Of"/>, so Postgres reads the text token as the run
    /// column's <c>character(32)</c> and each lookup uses <c>ix_metadata_external_id</c>. Compared as they are, the
    /// token and the column meet as text, which casts the run's column, and every instance holding a token read every
    /// live run. The plain comparison beside it keeps the match exact.
    /// </remarks>
    internal static IQueryable<Effect.Models.SnapshotDraft.SnapshotDraft> BusyInstances(
        IDataContext context,
        IReadOnlyCollection<string> ignoredTrains
    )
    {
        var liveRuns = LiveRuns(context, ignoredTrains);
        return context.SnapshotDrafts.Where(d =>
            d.EffectToken != null
            || (
                d.InvokeToken != null
                && liveRuns.Any(m =>
                    m.ExternalId == RunExternalId.Of(d.InvokeToken) && m.ExternalId == d.InvokeToken
                )
            )
        );
    }

    private static async Task<List<DrainBusyItem>> BusyRunsAsync(
        IQueryable<Effect.Models.Metadata.Metadata> liveRuns,
        CancellationToken ct
    )
    {
        var runs = await liveRuns
            .OrderBy(m => m.Id)
            .Take(BusyListCap)
            .Select(m => new
            {
                m.Id,
                m.Name,
                m.TrainState,
                m.StartTime,
                m.HostName,
            })
            .ToListAsync(ct)
            .ConfigureAwait(false);
        return runs.Select(r => new DrainBusyItem(
                DrainBusyItem.Run,
                r.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                r.Name,
                r.TrainState.ToString(),
                DateTime.SpecifyKind(r.StartTime, DateTimeKind.Utc),
                string.IsNullOrEmpty(r.HostName) ? null : r.HostName
            ))
            .ToList();
    }

    private static async Task<IEnumerable<DrainBusyItem>> BusyInstancesAsync(
        IQueryable<Effect.Models.SnapshotDraft.SnapshotDraft> busyInstances,
        int take,
        CancellationToken ct
    )
    {
        var instances = await busyInstances
            .OrderBy(d => d.RowId)
            .Take(take)
            .Select(d => new
            {
                d.Machine,
                d.Id,
                d.State,
                d.EffectToken,
                d.EffectTrigger,
                d.UpdatedAt,
            })
            .ToListAsync(ct)
            .ConfigureAwait(false);
        return instances.Select(i => new DrainBusyItem(
            DrainBusyItem.Instance,
            $"{i.Machine}/{i.Id}",
            i.Machine,
            i.EffectToken is null
                ? $"{i.State}, waiting on a run"
                : $"{i.State}, effect {i.EffectTrigger} in flight",
            i.UpdatedAt.UtcDateTime,
            Host: null
        ));
    }
}
