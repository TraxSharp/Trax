---
title: TraxCaller
description: "Reference for TraxCaller, the caller context that never throws: Principal, UserKey, IsInRole, IsAuthenticated, IsTrusted, and where it is registered."
type: reference
area: security
parent: API Auth
grand_parent: SDK Reference
nav_order: 18
package: Trax.Api.Auth
namespace: Trax.Api.Auth
source:
  - Trax.Api/src/Trax.Api.Auth/TraxCaller.cs
---

# TraxCaller

> NO WARRANTY. Trax auth is plumbing, not a security product. You are solely responsible for securing systems that use it. See [API Security](/docs/security/secure-a-graphql-host).

The current caller, as a scoped service that never throws. Where an injected [TraxPrincipal](/docs/sdk-reference/api-auth/trax-principal) throws `TraxPrincipalNotAvailableException` for an anonymous caller, `TraxCaller` reports `null`, so it fits code that runs for anonymous and authenticated callers alike: row-level query filters, subscription resolvers, junctions shared by gated and ungated trains.

## Signature

```csharp fragment
public sealed class TraxCaller
{
    public TraxCaller(IHttpContextAccessor httpContextAccessor, ITrustedExecutionScope trustedScope);

    public bool IsAuthenticated { get; }
    public bool IsTrusted { get; }
    public TraxPrincipal? Principal { get; }
    public string? UserKey { get; }
    public bool IsInRole(string role);
}
```

## Properties

| Property | Value |
|---|---|
| `Principal` | The request's `TraxPrincipal`, read from `HttpContext.User`, or `null` when there is no `HttpContext`, no user, or a user whose claims carry no `trax:principal-id`. Its `Id` is qualified by the scheme, `TraxApiKey:alice`. |
| `UserKey` | Whose data the current code acts for. `Principal.Id` when there is a principal. Otherwise, in a run a user-owned machine instance invoked, the instance's owner, as the snapshot records it (the same key the instance is stored under). `null` everywhere else: an anonymous request, a run nothing invoked, a run a system-owned instance invoked, and a run whose owner can no longer be told. Reading it never throws. |
| `IsAuthenticated` | `Principal is not null`. |
| `IsTrusted` | `ITrustedExecutionScope.IsTrusted`: true inside a trusted execution scope. Trax opens one only around the authorization of a remote run's named train and of a system-owned state machine's invoked train, so a train's own code sees `false`. Nothing on the API's own HTTP surface sets it. |

| Method | Value |
|---|---|
| `IsInRole(role)` | True when `Principal` carries `role`, compared ordinally. False for an anonymous caller and in an invoked run. Throws `ArgumentException` for a blank role. |

## Behavior

`UserKey` lets a query filter scope an invoked train's reads to the instance's owner, the way the owner's own request would be scoped, without the app looking up the run itself. The owner comes from the run's record and the instance's row, never from request input, and it authenticates no one: in an invoked run `IsAuthenticated` stays `false`, `Principal` stays `null`, and `[TraxAuthorize]` sees no caller. Compare `UserKey` to a column that holds no nulls, or test it for `null`, so that a `null` key matches no row. See [InvokedRun](/docs/sdk-reference/statemachine-api/invoked-run) for how the owner is resolved.


`Principal` is read on every access, not when `TraxCaller` is built. A principal that authenticates later in the request is visible to code that reads it afterwards: Trax's query-model interceptor authenticates a multi-scheme host just before a GraphQL request executes, and an EF query filter that reads `Principal` when the query runs sees it.

On a subscription the socket's principal is set on the connection's `HttpContext.User` at `connection_init`, so a `TraxCaller` injected into a subscribe resolver sees the subscriber.

`IsTrusted` is true only where a host opens a trusted scope itself, so a filter that lets trusted execution see every row treats that code as the host's. A remote run's train sees `false`, as a scheduled run does. See [The scheduler and remote workers are trusted](/docs/security/authorization-rules#the-scheduler-and-remote-workers-are-trusted).

`TraxCaller` is registered scoped by [AddTraxPrincipalAccessor](/docs/sdk-reference/api-auth/add-trax-principal-accessor), which every `AddTrax*Auth` call runs. A host with no scheme registered in some environment calls `AddTraxPrincipalAccessor()` itself, or `TraxCaller` does not resolve there.

## Examples

A row-level filter's caller, bound over `TraxCaller` so the data layer does not depend on Trax auth:

```csharp compile
public interface ILendingCaller
{
    string? PrincipalId { get; }
    bool IsLibrarian { get; }
}

public sealed class TraxLendingCaller(TraxCaller caller) : ILendingCaller
{
    public string? PrincipalId => caller.UserKey;
    public bool IsLibrarian => caller.IsInRole("Librarian");
}
```

A subscribe resolver that admits only a room's participants:

```csharp fragment
public async ValueTask<ISourceStream<ChatEvent>> SubscribeToChatEventAsync(
    Guid chatRoomId, TraxCaller caller, ChatDbContext db,
    ITopicEventReceiver receiver, CancellationToken ct)
{
    var userId = caller.Principal?.Id;
    if (userId is null || !await db.Participants.AnyAsync(p => p.RoomId == chatRoomId && p.UserId == userId, ct))
        throw new GraphQLException(ErrorBuilder.New().SetMessage("Not authorized.").SetCode("TRAX_AUTHORIZATION").Build());
    return await receiver.SubscribeAsync<ChatEvent>($"ChatRoom:{chatRoomId}", ct);
}
```

## See also

- [Inject the current principal](/docs/security/inject-the-current-principal)
- [TraxPrincipal](/docs/sdk-reference/api-auth/trax-principal), [AddTraxPrincipalAccessor](/docs/sdk-reference/api-auth/add-trax-principal-accessor)
