using System.Text.Json.Nodes;

namespace Trax.StateMachine;

/// <summary>
/// A named lookup: a value the server fetches for a move, which a guard reads with
/// <see cref="Rules.Lookup(string)"/> (<c>"source": "lookup"</c> in the IR). It answers what the instance's context
/// does not hold, such as when the order a return names was delivered. The host resolves it from the request's
/// services, so it may read the database, and calls it before each move whose rules read it; a twin has no value for
/// it, so it leaves such a move to the server.
/// </summary>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/statemachine-api/rules">SDK reference</seealso>
public interface IMachineLookup
{
    /// <summary>The value for the move, or null when there is none; a rule then reads it as a missing field.</summary>
    /// <param name="context">The instance's context before the move; a copy.</param>
    /// <param name="input">The move's input, or null when it has none; a copy.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    ValueTask<JsonNode?> LookAsync(
        JsonObject context,
        JsonNode? input,
        CancellationToken cancellationToken
    );
}
