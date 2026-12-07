namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

/// <summary>The protocol's machine, the same on every server: LISTED, JOINED, LEFT. The server's own session states stay its own; `waitsOn` says them in words.</summary>
// The host reads and writes each member in UPPER_SNAKE: PullRequest is PULL_REQUEST.
public enum Participation
{
    Listed,
    Joined,
    Left,
}
