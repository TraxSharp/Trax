using Microsoft.EntityFrameworkCore;
using Trax.Effect.Data.Services.DataContext;
using MachineRead = Trax.Effect.Models.MachineRead.MachineRead;

namespace Trax.StateMachine.Persistence;

/// <summary>
/// Records reads of instances by callers who do not own them (<c>trax.machine_read</c>). Each is recorded before what
/// it read is returned, so a read whose record fails throws instead of being served.
/// </summary>
internal static class MachineReads
{
    /// <summary>One read: the machine, the instance and its row, whose it is, who read it and how.</summary>
    internal sealed record Read(
        string Machine,
        Guid Id,
        long RowId,
        string OwnerKey,
        string ReaderKey,
        string Via
    );

    /// <summary>Saves a row for each of <paramref name="reads"/>, all read at the same moment.</summary>
    internal static async Task Record(
        IDataContext db,
        IReadOnlyCollection<Read> reads,
        TimeProvider time,
        CancellationToken cancellationToken
    )
    {
        if (reads.Count == 0)
            return;
        var now = time.GetUtcNow();
        foreach (var read in reads)
            db.MachineReads.Add(
                new MachineRead
                {
                    Machine = read.Machine,
                    InstanceId = read.Id,
                    DraftRowId = read.RowId,
                    OwnerKey = read.OwnerKey,
                    ReaderKey = read.ReaderKey,
                    Via = read.Via,
                    ReadAt = now,
                }
            );
        await ((DbContext)db).SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}
