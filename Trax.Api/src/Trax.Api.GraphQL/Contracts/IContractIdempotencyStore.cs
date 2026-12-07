using System.Text.Json;

namespace Trax.Api.GraphQL.Contracts;

/// <summary>
/// Where a contract schema keeps the answers of its idempotent mutations, so a repeated key is
/// answered without running the train again. The default keeps them in this process's memory for
/// 24 hours; a host with several nodes, or that must survive a restart, registers its own.
/// </summary>
public interface IContractIdempotencyStore
{
    /// <summary>
    /// Answers the first call made under <paramref name="key"/>: the stored answer when there is
    /// one, otherwise <paramref name="run"/>'s, stored. Calls under one key at the same time run
    /// <paramref name="run"/> once. A run that throws stores nothing, so the key may be sent again.
    /// </summary>
    /// <param name="key">The caller, the schema, the field and the key the caller sent.</param>
    /// <param name="run">Runs the train and returns its answer.</param>
    /// <param name="ct">Cancels the wait.</param>
    ValueTask<JsonElement> AnswerOnceAsync(
        string key,
        Func<CancellationToken, Task<JsonElement>> run,
        CancellationToken ct
    );
}
