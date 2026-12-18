using System.Text.Json.Nodes;

namespace Trax.StateMachine.Persistence;

/// <summary>
/// A draft service the registry hands what gathers a move's <see cref="Facts"/>: the time from the host's clock and the
/// values of the lookups the move reads, so a guard that reads either is decided on the server.
/// </summary>
internal interface IMoveFactsSlot
{
    /// <summary>The facts of a move of the snapshot on the trigger with the input; null leaves every move without.</summary>
    Func<
        Snapshot,
        string,
        JsonNode?,
        MachineLookupOwner,
        CancellationToken,
        ValueTask<Facts>
    >? FactsFor { get; set; }
}
