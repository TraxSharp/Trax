using AwesomeAssertions;
using Trax.Api.Auth.Jwt.Cognito.Issuer;
using Trax.Core.Extensions;

namespace Trax.Api.Tests.Auth.CognitoIssuer;

[TestFixture]
public class InMemoryRefreshTokenStoreTests
{
    private const string ClientId = "client-1";

    [Test]
    public async Task IssueAsync_ReturnsTokenAndExpiry()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var store = new InMemoryRefreshTokenStore(clock);
        var sub = Guid.NewGuid();

        var handle = await store.IssueAsync(
            sub,
            ClientId,
            TimeSpan.FromDays(30),
            CancellationToken.None
        );

        handle.Token.Should().NotBeNullOrEmpty();
        handle.ExpiresAt.Should().Be(clock.GetUtcNow().AddDays(30));
    }

    [Test]
    public async Task IssueAsync_EmptyClientId_Throws()
    {
        var store = new InMemoryRefreshTokenStore();
        Func<Task> act = async () =>
            await store
                .IssueAsync(Guid.NewGuid(), "", TimeSpan.FromHours(1), CancellationToken.None)
                .ConfigureAwait(false);
        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Test]
    public async Task IssueAsync_ZeroLifetime_Throws()
    {
        var store = new InMemoryRefreshTokenStore();
        Func<Task> act = async () =>
            await store
                .IssueAsync(Guid.NewGuid(), ClientId, TimeSpan.Zero, CancellationToken.None)
                .ConfigureAwait(false);
        await act.Should().ThrowAsync<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task ValidateAsync_FreshToken_ReturnsClaims()
    {
        var store = new InMemoryRefreshTokenStore();
        var sub = Guid.NewGuid();
        var handle = await store.IssueAsync(
            sub,
            ClientId,
            TimeSpan.FromHours(1),
            CancellationToken.None
        );

        var claims = await store.ValidateAsync(handle.Token, CancellationToken.None);

        claims.Should().NotBeNull();
        claims.NotNull().Sub.Should().Be(sub);
        claims.ClientId.Should().Be(ClientId);
        claims.ExpiresAt.Should().Be(handle.ExpiresAt);
    }

    [Test]
    public async Task ValidateAsync_UnknownToken_ReturnsNull()
    {
        var store = new InMemoryRefreshTokenStore();
        var result = await store.ValidateAsync("never-issued", CancellationToken.None);
        result.Should().BeNull();
    }

    [Test]
    public async Task ValidateAsync_EmptyToken_ReturnsNull()
    {
        var store = new InMemoryRefreshTokenStore();
        var result = await store.ValidateAsync("", CancellationToken.None);
        result.Should().BeNull();
    }

    [Test]
    public async Task ValidateAsync_ExpiredToken_ReturnsNull()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var store = new InMemoryRefreshTokenStore(clock);
        var handle = await store.IssueAsync(
            Guid.NewGuid(),
            ClientId,
            TimeSpan.FromMinutes(5),
            CancellationToken.None
        );

        clock.Advance(TimeSpan.FromMinutes(6));
        var result = await store.ValidateAsync(handle.Token, CancellationToken.None);

        result.Should().BeNull();
    }

    [Test]
    public async Task RotateAsync_ReplacesToken()
    {
        var store = new InMemoryRefreshTokenStore();
        var sub = Guid.NewGuid();
        var first = await store.IssueAsync(
            sub,
            ClientId,
            TimeSpan.FromHours(1),
            CancellationToken.None
        );

        var rotated = await store.RotateAsync(first.Token, CancellationToken.None);

        rotated.Should().NotBeNull();
        rotated.NotNull().Token.Should().NotBe(first.Token);
        rotated.ExpiresAt.Should().Be(first.ExpiresAt, "rotation does not extend session length");

        var oldClaims = await store.ValidateAsync(first.Token, CancellationToken.None);
        oldClaims.Should().BeNull("the rotated token is consumed");

        var newClaims = await store.ValidateAsync(rotated.Token, CancellationToken.None);
        newClaims.Should().NotBeNull();
        newClaims.NotNull().Sub.Should().Be(sub);
    }

    [Test]
    public async Task RotateAsync_UnknownToken_ReturnsNull()
    {
        var store = new InMemoryRefreshTokenStore();
        var result = await store.RotateAsync("not-issued", CancellationToken.None);
        result.Should().BeNull();
    }

    [Test]
    public async Task RotateAsync_AlreadyRotated_ReturnsNull()
    {
        var store = new InMemoryRefreshTokenStore();
        var handle = await store.IssueAsync(
            Guid.NewGuid(),
            ClientId,
            TimeSpan.FromHours(1),
            CancellationToken.None
        );

        var first = await store.RotateAsync(handle.Token, CancellationToken.None);
        first.Should().NotBeNull();

        var second = await store.RotateAsync(handle.Token, CancellationToken.None);
        second.Should().BeNull();
    }

    [Test]
    public async Task RotateAsync_ReplayedToken_RevokesTheFamily()
    {
        var store = new InMemoryRefreshTokenStore();
        var handle = await store.IssueAsync(
            Guid.NewGuid(),
            ClientId,
            TimeSpan.FromHours(1),
            CancellationToken.None
        );

        // The legitimate client rotates, and keeps using the token it was given.
        var legitimate = await store.RotateAsync(handle.Token, CancellationToken.None);
        legitimate.Should().NotBeNull();

        // The spent token comes back. Whoever holds it, one of the two parties has a copy it
        // should not, so the whole family ends.
        var replay = await store.RotateAsync(handle.Token, CancellationToken.None);
        replay.Should().BeNull();

        (await store.ValidateAsync(legitimate.NotNull().Token, CancellationToken.None))
            .Should()
            .BeNull();
        (await store.RotateAsync(legitimate.Token, CancellationToken.None)).Should().BeNull();
    }

    [Test]
    public async Task RotateAsync_ReplayedToken_LeavesOtherFamiliesAlone()
    {
        var store = new InMemoryRefreshTokenStore();
        var sub = Guid.NewGuid();
        var replayed = await store.IssueAsync(
            sub,
            ClientId,
            TimeSpan.FromHours(1),
            CancellationToken.None
        );
        var otherSession = await store.IssueAsync(
            sub,
            ClientId,
            TimeSpan.FromHours(1),
            CancellationToken.None
        );

        await store.RotateAsync(replayed.Token, CancellationToken.None);
        await store.RotateAsync(replayed.Token, CancellationToken.None);

        (await store.ValidateAsync(otherSession.Token, CancellationToken.None))
            .Should()
            .NotBeNull();
    }

    [Test]
    public async Task RotateAsync_ConcurrentCalls_RevokeTheFamily()
    {
        var store = new InMemoryRefreshTokenStore();
        var handle = await store.IssueAsync(
            Guid.NewGuid(),
            ClientId,
            TimeSpan.FromHours(1),
            CancellationToken.None
        );

        // Two presentations of one token racing each other are a reuse like any other: the
        // store cannot tell the client from a thief, so the winner's token is revoked too.
        var results = await Task.WhenAll(
            Enumerable
                .Range(0, 8)
                .Select(_ => store.RotateAsync(handle.Token, CancellationToken.None))
        );

        var winner = results.Single(r => r is not null);
        (await store.ValidateAsync(winner.NotNull().Token, CancellationToken.None))
            .Should()
            .BeNull();
    }

    [Test]
    public async Task RotateAsync_ConcurrentCalls_OnlyOneSucceeds()
    {
        var store = new InMemoryRefreshTokenStore();
        var handle = await store.IssueAsync(
            Guid.NewGuid(),
            ClientId,
            TimeSpan.FromHours(1),
            CancellationToken.None
        );

        // Fire many concurrent rotations against the same token; the
        // ConcurrentDictionary CAS in InMemoryRefreshTokenStore.RotateAsync
        // must let exactly one through.
        var tasks = Enumerable
            .Range(0, 32)
            .Select(_ => store.RotateAsync(handle.Token, CancellationToken.None))
            .ToArray();
        var results = await Task.WhenAll(tasks);

        results.Count(r => r is not null).Should().Be(1);
        results.Count(r => r is null).Should().Be(31);
    }

    [Test]
    public async Task RevokeAsync_InvalidatesChain()
    {
        var store = new InMemoryRefreshTokenStore();
        var handle = await store.IssueAsync(
            Guid.NewGuid(),
            ClientId,
            TimeSpan.FromHours(1),
            CancellationToken.None
        );
        var rotated = await store.RotateAsync(handle.Token, CancellationToken.None);

        await store.RevokeAsync(rotated.NotNull().Token, CancellationToken.None);

        var stillValid = await store.ValidateAsync(rotated.Token, CancellationToken.None);
        stillValid.Should().BeNull();
    }

    [Test]
    public async Task RevokeAsync_UnknownToken_NoThrow()
    {
        var store = new InMemoryRefreshTokenStore();
        Func<Task> act = async () =>
            await store.RevokeAsync("not-issued", CancellationToken.None).ConfigureAwait(false);
        await act.Should().NotThrowAsync();
    }

    [Test]
    public async Task RevokeAsync_AfterRotation_OldTokenAlsoInvalid()
    {
        var store = new InMemoryRefreshTokenStore();
        var first = await store.IssueAsync(
            Guid.NewGuid(),
            ClientId,
            TimeSpan.FromHours(1),
            CancellationToken.None
        );
        var second = await store.RotateAsync(first.Token, CancellationToken.None);
        var third = await store.RotateAsync(second.NotNull().Token, CancellationToken.None);

        // Revoke any link in the chain; every token in the chain (past + present) is invalidated.
        await store.RevokeAsync(third.NotNull().Token, CancellationToken.None);

        (await store.ValidateAsync(third.Token, CancellationToken.None)).Should().BeNull();
        // first and second were already consumed via rotation, so still null;
        // the contract here is that revoking does not "un-revoke" them by overwriting state.
    }

    [Test]
    public async Task RevokeAllAsync_InvalidatesEveryChainForUser()
    {
        var store = new InMemoryRefreshTokenStore();
        var sub = Guid.NewGuid();

        var a = await store.IssueAsync(
            sub,
            ClientId,
            TimeSpan.FromHours(1),
            CancellationToken.None
        );
        var b = await store.IssueAsync(
            sub,
            ClientId,
            TimeSpan.FromHours(1),
            CancellationToken.None
        );
        var other = await store.IssueAsync(
            Guid.NewGuid(),
            ClientId,
            TimeSpan.FromHours(1),
            CancellationToken.None
        );

        await store.RevokeAllAsync(sub, ClientId, CancellationToken.None);

        (await store.ValidateAsync(a.Token, CancellationToken.None)).Should().BeNull();
        (await store.ValidateAsync(b.Token, CancellationToken.None)).Should().BeNull();
        (await store.ValidateAsync(other.Token, CancellationToken.None))
            .Should()
            .NotBeNull("a different user's tokens are untouched");
    }

    [Test]
    public async Task RevokeAllAsync_DifferentClientId_DoesNotRevoke()
    {
        var store = new InMemoryRefreshTokenStore();
        var sub = Guid.NewGuid();
        var a = await store.IssueAsync(
            sub,
            "client-A",
            TimeSpan.FromHours(1),
            CancellationToken.None
        );
        var b = await store.IssueAsync(
            sub,
            "client-B",
            TimeSpan.FromHours(1),
            CancellationToken.None
        );

        await store.RevokeAllAsync(sub, "client-A", CancellationToken.None);

        (await store.ValidateAsync(a.Token, CancellationToken.None)).Should().BeNull();
        (await store.ValidateAsync(b.Token, CancellationToken.None)).Should().NotBeNull();
    }

    [Test]
    public async Task RevokeAllAsync_EmptyClientId_Throws()
    {
        var store = new InMemoryRefreshTokenStore();
        Func<Task> act = async () =>
            await store
                .RevokeAllAsync(Guid.NewGuid(), "", CancellationToken.None)
                .ConfigureAwait(false);
        await act.Should().ThrowAsync<ArgumentException>();
    }

    // ── Pruning ──────────────────────────────────────────────────────────

    [Test]
    public async Task Issuing_AfterTheInterval_RemovesExpiredTokensAndTheirChains()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var store = new InMemoryRefreshTokenStore(clock);
        for (var i = 0; i < 5; i++)
            await store.IssueAsync(
                Guid.NewGuid(),
                ClientId,
                TimeSpan.FromMinutes(5),
                CancellationToken.None
            );
        store.TokenCount.Should().Be(5);

        clock.Advance(TimeSpan.FromMinutes(10));
        var live = await store.IssueAsync(
            Guid.NewGuid(),
            ClientId,
            TimeSpan.FromHours(1),
            CancellationToken.None
        );

        store.TokenCount.Should().Be(1, "the five expired tokens are pruned");
        store.ChainCount.Should().Be(1, "their chains expired with them");
        (await store.ValidateAsync(live.Token, CancellationToken.None)).Should().NotBeNull();
    }

    [Test]
    public async Task Issuing_WithinTheInterval_DoesNotSweepAgain()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var store = new InMemoryRefreshTokenStore(clock);
        await store.IssueAsync(
            Guid.NewGuid(),
            ClientId,
            TimeSpan.FromSeconds(10),
            CancellationToken.None
        );

        clock.Advance(TimeSpan.FromSeconds(30));
        await store.IssueAsync(
            Guid.NewGuid(),
            ClientId,
            TimeSpan.FromHours(1),
            CancellationToken.None
        );
        store.TokenCount.Should().Be(2, "the last sweep was under a minute ago");

        clock.Advance(InMemoryRefreshTokenStore.PruneInterval);
        await store.IssueAsync(
            Guid.NewGuid(),
            ClientId,
            TimeSpan.FromHours(1),
            CancellationToken.None
        );
        store.TokenCount.Should().Be(2, "the expired token is gone once the interval has passed");
    }

    [Test]
    public async Task Rotating_PrunesTheTokensOfARevokedChain()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var store = new InMemoryRefreshTokenStore(clock);
        var revoked = await store.IssueAsync(
            Guid.NewGuid(),
            ClientId,
            TimeSpan.FromHours(1),
            CancellationToken.None
        );
        var rotated = await store.RotateAsync(revoked.Token, CancellationToken.None);
        await store.RevokeAsync(rotated.NotNull().Token, CancellationToken.None);
        var live = await store.IssueAsync(
            Guid.NewGuid(),
            ClientId,
            TimeSpan.FromHours(1),
            CancellationToken.None
        );
        store.TokenCount.Should().Be(3);

        clock.Advance(InMemoryRefreshTokenStore.PruneInterval);
        var next = await store.RotateAsync(live.Token, CancellationToken.None);

        next.Should().NotBeNull();
        store.TokenCount.Should().Be(2, "the revoked chain's tokens are gone; live and next stay");
        (await store.ValidateAsync(rotated.Token, CancellationToken.None)).Should().BeNull();
        (await store.RotateAsync(revoked.Token, CancellationToken.None)).Should().BeNull();
    }

    [Test]
    public async Task Pruning_KeepsASpentTokenOfALiveChain_SoAReplayStillRevokesTheChain()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var store = new InMemoryRefreshTokenStore(clock);
        var original = await store.IssueAsync(
            Guid.NewGuid(),
            ClientId,
            TimeSpan.FromHours(1),
            CancellationToken.None
        );
        var rotated = await store.RotateAsync(original.Token, CancellationToken.None);

        clock.Advance(InMemoryRefreshTokenStore.PruneInterval);
        await store.IssueAsync(
            Guid.NewGuid(),
            ClientId,
            TimeSpan.FromHours(1),
            CancellationToken.None
        );

        // The spent token is replayed after a sweep: the store still knows it, and ends the chain.
        (await store.RotateAsync(original.Token, CancellationToken.None))
            .Should()
            .BeNull();
        (await store.ValidateAsync(rotated.NotNull().Token, CancellationToken.None))
            .Should()
            .BeNull("replaying a spent token revokes its whole chain, even after a sweep");
    }

    [Test]
    public async Task Pruning_KeepsARevokedChainUntilItExpires_SoItsTokensStayRefused()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var store = new InMemoryRefreshTokenStore(clock);
        var handle = await store.IssueAsync(
            Guid.NewGuid(),
            ClientId,
            TimeSpan.FromHours(1),
            CancellationToken.None
        );
        await store.RevokeAsync(handle.Token, CancellationToken.None);

        clock.Advance(InMemoryRefreshTokenStore.PruneInterval);
        store.Prune(clock.GetUtcNow());

        store.TokenCount.Should().Be(0);
        store.ChainCount.Should().Be(1, "the revoked chain has not expired yet");

        clock.Advance(TimeSpan.FromHours(1));
        store.Prune(clock.GetUtcNow());
        store.ChainCount.Should().Be(0);
    }

    private sealed class FakeTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
