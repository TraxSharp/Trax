using Microsoft.AspNetCore.Http;
using Trax.Api.Auth;
using Trax.StateMachine.Persistence;

namespace Trax.Api.GraphQL.Authorization;

/// <summary>
/// The <see cref="ISnapshotPrincipal"/> <c>AddTraxGraphQL</c> registers when the host has none: the
/// request's authenticated Trax principal id, the key a user's machine instances are stored under,
/// or null for an anonymous request, which every machine operation on a user-owned instance
/// refuses. Read from <c>HttpContext.User</c> on every access, as <see cref="TraxCaller"/> reads
/// it, so a principal authenticated later in the request is seen. An invoked run's owner is never
/// this key: a machine operation needs a caller.
/// </summary>
internal sealed class RequestSnapshotPrincipal(IHttpContextAccessor httpContextAccessor)
    : ISnapshotPrincipal
{
    public string? CurrentUserKey =>
        httpContextAccessor.HttpContext?.User is { } user
        && user.TryGetTraxPrincipal(out var principal)
            ? principal.Id
            : null;
}
