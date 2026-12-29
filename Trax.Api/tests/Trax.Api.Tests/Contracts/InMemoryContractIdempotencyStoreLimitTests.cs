using System.Globalization;
using System.Text.Json;
using AwesomeAssertions;
using Trax.Api.GraphQL.Contracts;

namespace Trax.Api.Tests.Contracts;

public class InMemoryContractIdempotencyStoreLimitTests
{
    private static readonly JsonElement Filed = JsonDocument.Parse("\"filed\"").RootElement.Clone();

    [Test]
    public async Task A_caller_at_their_limit_is_refused_a_new_key_and_keeps_every_answer()
    {
        var store = new InMemoryContractIdempotencyStore(
            TimeProvider.System,
            maxAnswersPerCaller: 2,
            maxAnswers: 100
        );
        await Answer(store, Key("kim", "k-1")).ConfigureAwait(false);
        await Answer(store, Key("kim", "k-2")).ConfigureAwait(false);

        var third = () => Answer(store, Key("kim", "k-3"));
        (await third.Should().ThrowAsync<ContractIdempotencyLimitException>().ConfigureAwait(false))
            .Which.Limit.Should()
            .Be(2);

        var runs = 0;
        await Answer(store, Key("kim", "k-1"), () => runs++).ConfigureAwait(false);
        runs.Should().Be(0, "a key already answered is answered again, not refused or run");
        await Answer(store, Key("sam", "k-1"), () => runs++).ConfigureAwait(false);
        runs.Should().Be(1, "another caller has a limit of their own");
    }

    [Test]
    public async Task A_full_store_refuses_every_new_key()
    {
        var store = new InMemoryContractIdempotencyStore(
            TimeProvider.System,
            maxAnswersPerCaller: 10,
            maxAnswers: 2
        );
        await Answer(store, Key("kim", "k-1")).ConfigureAwait(false);
        await Answer(store, Key("sam", "k-1")).ConfigureAwait(false);

        var third = () => Answer(store, Key("lee", "k-1"));
        (await third.Should().ThrowAsync<ContractIdempotencyLimitException>().ConfigureAwait(false))
            .Which.Limit.Should()
            .Be(2);
    }

    [Test]
    public async Task A_failed_run_gives_its_place_back()
    {
        var store = new InMemoryContractIdempotencyStore(
            TimeProvider.System,
            maxAnswersPerCaller: 1,
            maxAnswers: 1
        );
        var failed = () =>
            store
                .AnswerOnceAsync(
                    Key("kim", "k-1"),
                    _ => Task.FromException<JsonElement>(new InvalidOperationException("down")),
                    CancellationToken.None
                )
                .AsTask();
        await failed.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);

        await Answer(store, Key("kim", "k-2")).ConfigureAwait(false);
        store.Count.Should().Be(1);
    }

    [Test]
    public async Task Expired_answers_are_removed_and_their_places_given_back()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UnixEpoch.AddDays(20_000));
        var store = new InMemoryContractIdempotencyStore(
            clock,
            maxAnswersPerCaller: 2,
            maxAnswers: 100
        );
        await Answer(store, Key("kim", "k-1")).ConfigureAwait(false);
        clock.Advance(TimeSpan.FromHours(1));
        await Answer(store, Key("kim", "k-2")).ConfigureAwait(false);

        clock.Advance(InMemoryContractIdempotencyStore.Retention - TimeSpan.FromMinutes(30));
        await Answer(store, Key("kim", "k-3")).ConfigureAwait(false);

        store.Count.Should().Be(2, "k-1 expired; k-2 has half an hour left");
        var again = () => Answer(store, Key("kim", "k-1"));
        await again
            .Should()
            .ThrowAsync<ContractIdempotencyLimitException>(
                "k-1's answer is gone, so it is a new key, and the caller is at their limit"
            )
            .ConfigureAwait(false);
    }

    [Test]
    public async Task A_call_looks_only_at_the_expired_answers_at_the_front_not_at_every_kept_one()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UnixEpoch.AddDays(20_000));
        var store = new InMemoryContractIdempotencyStore(
            clock,
            maxAnswersPerCaller: 1_000,
            maxAnswers: 100_000
        );
        for (var i = 0; i < 10; i++)
            await Answer(store, Key("old", string.Create(CultureInfo.InvariantCulture, $"k-{i}")))
                .ConfigureAwait(false);
        clock.Advance(TimeSpan.FromHours(1));
        for (var i = 0; i < 1_000; i++)
            await Answer(store, Key("kim", string.Create(CultureInfo.InvariantCulture, $"k-{i}")))
                .ConfigureAwait(false);

        // Nothing has expired: a call looks at the oldest answer and stops.
        var before = store.SweepVisits;
        await Answer(store, Key("sam", "fresh")).ConfigureAwait(false);
        (store.SweepVisits - before)
            .Should()
            .Be(1, "a call must not walk every answer the store keeps");

        // The ten oldest have expired: a call looks at those and the first one still kept.
        clock.Advance(InMemoryContractIdempotencyStore.Retention - TimeSpan.FromMinutes(30));
        before = store.SweepVisits;
        await Answer(store, Key("sam", "later")).ConfigureAwait(false);
        (store.SweepVisits - before)
            .Should()
            .Be(11, "a call looks at the expired answers at the front and the first fresh one");
        store.Count.Should().Be(1_002);
    }

    private sealed class FakeTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private static string Key(string caller, string key) =>
        string.Join('\u001f', caller, "tracker", "Mutation.fileWork", key);

    private static async Task Answer(
        InMemoryContractIdempotencyStore store,
        string key,
        Action? ran = null
    ) =>
        await store
            .AnswerOnceAsync(
                key,
                _ =>
                {
                    ran?.Invoke();
                    return Task.FromResult(Filed);
                },
                CancellationToken.None
            )
            .ConfigureAwait(false);
}
