using Microsoft.EntityFrameworkCore;
using BaseModel = Trax.Effect.Models.MachineRead.MachineRead;

namespace Trax.Effect.Data.Models.MachineRead;

/// <summary>
/// Maps <c>trax.machine_read</c> (Postgres migration 093, Sqlite 052). No foreign key to snapshot_draft: the record of a
/// read outlives the instance it names.
/// </summary>
internal sealed class PersistentMachineRead : BaseModel
{
    internal static void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<BaseModel>(entity =>
        {
            entity.ToTable("machine_read", "trax");
            entity.HasKey(e => e.Id).HasName("pk_machine_read");
            // Whose instances were read, and what one reader read, each newest last.
            entity
                .HasIndex(e => new { e.OwnerKey, e.ReadAt })
                .HasDatabaseName("ix_machine_read_owner");
            entity
                .HasIndex(e => new { e.ReaderKey, e.ReadAt })
                .HasDatabaseName("ix_machine_read_reader");
        });
    }
}
