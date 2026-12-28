using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;
using ShopfrontPlain.Failures;

namespace ShopfrontPlain.Runs;

// One run of the shop's work: what it was given, how it ended and where it failed. A queued run
// is also the worker's job.
public sealed class Run
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public string? CustomerId { get; set; }
    public Guid? CheckoutId { get; set; }
    public RunState State { get; set; }

    [Column(TypeName = "jsonb")]
    public required string Input { get; set; }

    [Column(TypeName = "jsonb")]
    public string? Output { get; set; }
    public string? FailureStep { get; set; }
    public FailureClass? FailureClass { get; set; }
    public string? FailureException { get; set; }
    public string? FailureReason { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public string? ClaimedBy { get; set; }

    // The schedule that queued it, for a scheduled run.
    public string? ScheduleName { get; set; }

    // What only one run at a time may work on, such as one order's fulfilment.
    public string? SubjectKey { get; set; }

    // What the run stored to be resumed from, and the failed run a resume picks up.
    [Column(TypeName = "jsonb")]
    public string? Checkpoint { get; set; }
    public Guid? ResumedFrom { get; set; }

    // A run for the worker to take. The caller adds it to the context that saves whatever
    // queued it.
    public static Run Queued(
        string name,
        string? customerId,
        object input,
        DateTime now,
        Guid? checkoutId = null
    ) =>
        new()
        {
            Id = Guid.NewGuid(),
            Name = name,
            CustomerId = customerId,
            CheckoutId = checkoutId,
            State = RunState.Queued,
            Input = JsonSerializer.Serialize(input, RunJson.Options),
            CreatedAt = now,
        };

    // A new queued run with this one's input, for staff: from the top, or from this run's
    // checkpoint. This run stays as it ended.
    public Run Again(DateTime now, bool fromCheckpoint)
    {
        var again = Queued(Name, CustomerId, new { }, now);
        again.Input = Input;
        again.ScheduleName = ScheduleName;
        again.SubjectKey = SubjectKey;
        if (fromCheckpoint)
        {
            again.Checkpoint = Checkpoint;
            again.ResumedFrom = Id;
        }
        return again;
    }
}
