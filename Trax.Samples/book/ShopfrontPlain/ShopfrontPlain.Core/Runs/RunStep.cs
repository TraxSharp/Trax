using System.ComponentModel.DataAnnotations.Schema;
using ShopfrontPlain.Failures;

namespace ShopfrontPlain.Runs;

// One step of a run: when it ran, how it ended, and what it returned.
public sealed class RunStep
{
    public long Id { get; set; }
    public Guid RunId { get; set; }
    public required string Name { get; set; }
    public RunState State { get; set; }

    [Column(TypeName = "jsonb")]
    public string? Output { get; set; }
    public FailureClass? FailureClass { get; set; }
    public string? FailureException { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }
}
