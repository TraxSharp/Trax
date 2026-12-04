namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

// The host reads and writes each member in UPPER_SNAKE: PullRequest is PULL_REQUEST.
public enum BriefKind
{
    Review,
    Changes,
    Failing,
    Question,
    Handoff,
    Assigned,
    Other,
}
