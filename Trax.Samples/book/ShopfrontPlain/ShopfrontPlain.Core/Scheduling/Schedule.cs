using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ShopfrontPlain.Scheduling;

// A schedule as stored: what the code declares, written on every start, and the occurrence it
// last dealt with.
public sealed class Schedule
{
    [Key]
    public required string Name { get; set; }
    public required string RunName { get; set; }

    [Column(TypeName = "jsonb")]
    public required string Input { get; set; }
    public string? Cron { get; set; }
    public TimeSpan? Every { get; set; }
    public string? Parent { get; set; }
    public int MaxRetries { get; set; }
    public DateTime? LastOccurrenceAt { get; set; }
    public DateTime CreatedAt { get; set; }
}
