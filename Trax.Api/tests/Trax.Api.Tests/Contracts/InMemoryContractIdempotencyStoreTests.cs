using System.Text.Json;
using AwesomeAssertions;
using Trax.Api.GraphQL.Contracts;

namespace Trax.Api.Tests.Contracts;

public class InMemoryContractIdempotencyStoreTests
{
    [Test]
    public async Task A_run_that_throws_before_it_starts_stores_nothing_and_the_key_runs_again()
    {
        var store = new InMemoryContractIdempotencyStore(TimeProvider.System);
        var answer = JsonDocument.Parse("\"filed\"").RootElement.Clone();

        // The run throws on the caller's thread, before it returns a task, as input that does not
        // fit the field does.
        var refused = () =>
            store
                .AnswerOnceAsync(
                    "K",
                    _ => throw new InvalidOperationException("does not fit"),
                    CancellationToken.None
                )
                .AsTask();
        await refused
            .Should()
            .ThrowAsync<InvalidOperationException>()
            .WithMessage("does not fit")
            .ConfigureAwait(false);

        var runs = 0;
        var retried = await store
            .AnswerOnceAsync(
                "K",
                _ =>
                {
                    runs++;
                    return Task.FromResult(answer);
                },
                CancellationToken.None
            )
            .ConfigureAwait(false);

        runs.Should().Be(1, "a run that failed stores nothing, so the key may be sent again");
        retried.GetString().Should().Be("filed");
    }
}
