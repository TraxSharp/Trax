using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace Trax.Api.Auth.Jwt.Cognito.Issuer;

/// <summary>
/// In-memory <see cref="IRefreshTokenStore"/> for tests and local-development
/// auth servers. Tokens are 256-bit random byte strings, base64url-encoded;
/// state lives in process memory and is lost on restart.
/// </summary>
/// <remarks>
/// NO WARRANTY. Trax auth is plumbing, not a security product. You are solely
/// responsible for securing systems that use it. See SECURITY-DISCLAIMER.md.
/// <para>
/// Not suitable for production. The implementation makes no attempt to
/// constant-time compare token values (tokens are dictionary keys), and a
/// process restart wipes every session.
/// </para>
/// <para>
/// Issuing and rotating prune the store, at most once a minute by the store's clock: a token past
/// its expiry goes, and so does every token of a revoked chain. A token spent by rotation stays
/// until its chain expires, because presenting it again is what reveals a replay. A revoked
/// chain's record stays until the chain would have expired, so a rotation racing the revocation
/// cannot mint a token that outlives it.
/// </para>
/// </remarks>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/api-auth/i-refresh-token-store">SDK reference</seealso>
public sealed class InMemoryRefreshTokenStore : IRefreshTokenStore
{
    private readonly ConcurrentDictionary<string, Entry> _tokens = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<Guid, Chain> _chains = new();
    private readonly TimeProvider _clock;
    private readonly Lock _pruneLock = new();
    private DateTimeOffset _nextPrune = DateTimeOffset.MinValue;

    // How often issuing or rotating sweeps the store for entries nothing can use any more.
    internal static readonly TimeSpan PruneInterval = TimeSpan.FromMinutes(1);

    /// <summary>Construct a store with the supplied clock; defaults to system time.</summary>
    public InMemoryRefreshTokenStore(TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public Task<RefreshTokenHandle> IssueAsync(
        Guid sub,
        string clientId,
        TimeSpan lifetime,
        CancellationToken ct
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        if (lifetime <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(lifetime), "Lifetime must be positive.");

        PruneIfDue();

        var expiresAt = _clock.GetUtcNow() + lifetime;
        var chainId = Guid.NewGuid();
        _chains[chainId] = new Chain(sub, clientId, expiresAt, Revoked: false);

        var handle = Mint(chainId, sub, clientId, expiresAt);
        return Task.FromResult(handle);
    }

    /// <inheritdoc />
    public Task<RefreshTokenClaims?> ValidateAsync(string token, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(token) || !_tokens.TryGetValue(token, out var entry))
            return Task.FromResult<RefreshTokenClaims?>(null);

        if (
            entry.Consumed
            || IsChainRevoked(entry.ChainId)
            || entry.ExpiresAt <= _clock.GetUtcNow()
        )
            return Task.FromResult<RefreshTokenClaims?>(null);

        return Task.FromResult<RefreshTokenClaims?>(
            new RefreshTokenClaims(entry.Sub, entry.ClientId, entry.ExpiresAt)
        );
    }

    /// <inheritdoc />
    public Task<RefreshTokenHandle?> RotateAsync(string oldToken, CancellationToken ct)
    {
        PruneIfDue();

        if (string.IsNullOrEmpty(oldToken) || !_tokens.TryGetValue(oldToken, out var entry))
            return Task.FromResult<RefreshTokenHandle?>(null);

        // A token already spent by rotation is being presented again: either the client or
        // someone holding a copy of it is replaying it, and the store cannot tell which. End
        // the whole family, so the live descendant stops working too.
        if (entry.Consumed)
            return Replayed(entry.ChainId);

        if (IsChainRevoked(entry.ChainId) || entry.ExpiresAt <= _clock.GetUtcNow())
            return Task.FromResult<RefreshTokenHandle?>(null);

        // Atomically transition the entry to consumed. A caller that loses the race presented
        // the same token twice, which is a replay like any other.
        var consumed = entry with
        {
            Consumed = true,
        };
        if (!_tokens.TryUpdate(oldToken, consumed, entry))
            return Replayed(entry.ChainId);

        var handle = Mint(entry.ChainId, entry.Sub, entry.ClientId, entry.ExpiresAt);
        return Task.FromResult<RefreshTokenHandle?>(handle);
    }

    private Task<RefreshTokenHandle?> Replayed(Guid chainId)
    {
        RevokeChain(chainId);
        return Task.FromResult<RefreshTokenHandle?>(null);
    }

    /// <inheritdoc />
    public Task RevokeAsync(string token, CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(token) && _tokens.TryGetValue(token, out var entry))
            RevokeChain(entry.ChainId);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task RevokeAllAsync(Guid sub, string clientId, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        foreach (var (chainId, chain) in _chains)
        {
            if (
                chain.Sub == sub
                && string.Equals(chain.ClientId, clientId, StringComparison.Ordinal)
            )
                RevokeChain(chainId);
        }
        return Task.CompletedTask;
    }

    private RefreshTokenHandle Mint(
        Guid chainId,
        Guid sub,
        string clientId,
        DateTimeOffset expiresAt
    )
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        var token = Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        _tokens[token] = new Entry(chainId, sub, clientId, expiresAt, Consumed: false);
        return new RefreshTokenHandle(token, expiresAt);
    }

    /// <summary>The number of tokens the store holds, spent and revoked ones included.</summary>
    internal int TokenCount => _tokens.Count;

    /// <summary>The number of rotation chains the store holds.</summary>
    internal int ChainCount => _chains.Count;

    // Sweeps at most once per PruneInterval, so issuing stays cheap however many tokens are held.
    private void PruneIfDue()
    {
        var now = _clock.GetUtcNow();
        lock (_pruneLock)
        {
            if (now < _nextPrune)
                return;
            _nextPrune = now + PruneInterval;
        }
        Prune(now);
    }

    // Removes every token nothing can use any more: an expired one, or any token of a revoked
    // chain. A spent token of a live chain stays, because presenting it again is a replay the
    // store must still recognise. A chain's record goes once the chain has expired.
    internal void Prune(DateTimeOffset now)
    {
        foreach (var (token, entry) in _tokens)
        {
            if (entry.ExpiresAt <= now || IsChainRevoked(entry.ChainId))
                _tokens.TryRemove(new KeyValuePair<string, Entry>(token, entry));
        }

        foreach (var (chainId, chain) in _chains)
        {
            if (chain.ExpiresAt <= now)
                _chains.TryRemove(new KeyValuePair<Guid, Chain>(chainId, chain));
        }
    }

    private bool IsChainRevoked(Guid chainId) =>
        _chains.TryGetValue(chainId, out var chain) && chain.Revoked;

    private void RevokeChain(Guid chainId)
    {
        _chains.AddOrUpdate(
            chainId,
            // A chain with no record has expired and been pruned, along with its tokens.
            _ => new Chain(default, string.Empty, DateTimeOffset.MinValue, Revoked: true),
            (_, existing) => existing with { Revoked = true }
        );
    }

    private sealed record Entry(
        Guid ChainId,
        Guid Sub,
        string ClientId,
        DateTimeOffset ExpiresAt,
        bool Consumed
    );

    private sealed record Chain(Guid Sub, string ClientId, DateTimeOffset ExpiresAt, bool Revoked);
}
