using System.ComponentModel.DataAnnotations.Schema;

namespace Trax.Effect.Models.MachineRead;

/// <summary>
/// One read of a state-machine instance by someone other than its owner (<c>trax.machine_read</c>): a caller in a role
/// the machine lets read every owner's instances opened one through <c>get</c>, the push, or a view. The store writes it
/// in the read itself, and a read it cannot record is not served. Unlike the other machine tables it names users: who
/// read (<see cref="ReaderKey"/>) and whose instance (<see cref="OwnerKey"/>). Nothing deletes a row.
/// </summary>
public class MachineRead
{
    /// <summary>The row's identity.</summary>
    [Column("id")]
    public long Id { get; set; }

    /// <summary>The machine read.</summary>
    [Column("machine")]
    public string Machine
    {
        get => field ?? string.Empty;
        set;
    }

    /// <summary>The instance read, by the id its owner knows it by.</summary>
    [Column("instance_id")]
    public Guid InstanceId { get; set; }

    /// <summary>The instance's row: the incarnation that was read. The record stays when the instance goes.</summary>
    [Column("draft_row_id")]
    public long DraftRowId { get; set; }

    /// <summary>Whose instance it is.</summary>
    [Column("owner_key")]
    public string OwnerKey
    {
        get => field ?? string.Empty;
        set;
    }

    /// <summary>Who read it.</summary>
    [Column("reader_key")]
    public string ReaderKey
    {
        get => field ?? string.Empty;
        set;
    }

    /// <summary>
    /// How: <c>get</c>, <c>changed</c> (the push), <c>view:&lt;name&gt;</c> for a row a view returned,
    /// <c>move:&lt;trigger&gt;</c> for a move by a trigger's <c>MovedBy</c> role, or <c>refused:&lt;trigger&gt;</c> for a
    /// reader refused a trigger that does not name their role.
    /// </summary>
    [Column("via")]
    public string Via
    {
        get => field ?? string.Empty;
        set;
    }

    /// <summary>When.</summary>
    [Column("read_at")]
    public DateTimeOffset ReadAt { get; set; }
}
