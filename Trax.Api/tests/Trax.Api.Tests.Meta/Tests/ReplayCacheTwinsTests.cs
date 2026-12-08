namespace Trax.Api.Tests.Meta.Tests;

/// <summary>
/// Trax.Effect's broadcaster and this folder's persisted-operation invalidations each keep a copy of
/// the replay memory their signed messages are checked against: <c>BroadcastReplayCache</c> and
/// <c>InvalidationReplayCache</c>. Trax.Api.GraphQL.PersistedOperations does not reference the
/// RabbitMQ broadcaster, so the code is copied rather than shared, and the two copies must stay
/// the same apart from their namespace, their name and their doc comments. A fix to one that
/// misses the other fails here. Trax.Effect is upstream of this folder, so a change to its copy
/// runs this test too.
/// </summary>
/// <remarks>
/// <para>Not ADR-enforcing: the replay rule both copies hold is Trax.Effect's ADR 0023, which a
/// guard in this folder cannot cite; this test keeps the two copies of its code alike, which is
/// a fact about the copy and not a decision.</para>
/// </remarks>
[TestFixture]
public class ReplayCacheTwinsTests
{
    private static readonly string[] BroadcastCopy =
    [
        "Trax.Effect",
        "src",
        "Trax.Effect.Broadcaster.RabbitMQ",
        "BroadcastReplayCache.cs",
    ];

    private static readonly string[] InvalidationCopy =
    [
        "Trax.Api",
        "src",
        "Trax.Api.GraphQL.PersistedOperations",
        "Broadcasting",
        "InvalidationReplayCache.cs",
    ];

    [Test]
    public void The_broadcast_and_invalidation_replay_caches_are_the_same_code()
    {
        var broadcast = Code(
            File.ReadAllLines(MonorepoRoot.Combine(BroadcastCopy)),
            "BroadcastReplayCache"
        );
        var invalidation = Code(
            File.ReadAllLines(MonorepoRoot.Combine(InvalidationCopy)),
            "InvalidationReplayCache"
        );

        invalidation
            .Should()
            .Equal(
                broadcast,
                "Trax.Effect.Broadcaster.RabbitMQ/BroadcastReplayCache.cs and "
                    + "Trax.Api.GraphQL.PersistedOperations/Broadcasting/InvalidationReplayCache.cs "
                    + "are copies of one replay memory; change both the same way"
            );
    }

    [Test]
    public void A_copy_that_drifts_is_seen()
    {
        string[] one = ["namespace A;", "/// Docs.", "class OneCache", "{", "    int X = 1;", "}"];
        string[] other =
        [
            "namespace B;",
            "/// Other docs.",
            "class OtherCache",
            "{",
            "    int X = 2;",
            "}",
        ];

        Code(other, "OtherCache").Should().NotEqual(Code(one, "OneCache"));
        Code(["namespace B;", "class OtherCache", "{", "    int X = 1;", "}"], "OtherCache")
            .Should()
            .Equal(Code(one, "OneCache"));
    }

    // The code lines, with the namespace and doc comments left out and the type's name replaced.
    private static List<string> Code(IEnumerable<string> lines, string typeName) =>
        lines
            .Where(l =>
                !l.StartsWith("namespace ", StringComparison.Ordinal)
                && !l.TrimStart().StartsWith("///", StringComparison.Ordinal)
            )
            .Select(l => l.Replace(typeName, "ReplayCache", StringComparison.Ordinal))
            .ToList();
}
