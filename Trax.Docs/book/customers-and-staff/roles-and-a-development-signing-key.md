---
title: "6.3 Roles and a development signing key"
description: "Chapter 6 of the Trax book, section 3: Roles and a development signing key."
type: tutorial
area: general
parent: "6. Customers and staff"
grand_parent: The Trax book
nav_order: 3
snippet_context: none
follows: book/customers-and-staff/packages
---

# 6.3 Roles and a development signing key

Two roles cover Shopfront's callers. Role names are compared exactly, so they are written once, as
constants.

`Auth/Roles.cs`:

```csharp compile=app file=Auth/Roles.cs
namespace Shopfront.Auth;

public static class Roles
{
    public const string Customer = "Customer";
    public const string Staff = "Staff";
}
```

In production the tokens come from an identity provider. On a developer's machine there is none,
so in Development Trax signs its own: `AddTraxJwtAuth` registers a token issuer whose key is made at
random when the process starts and carries the marker `do-not-use-in-production`. There is no key
in the repository to leak, and outside Development Trax refuses to start with that key or that
issuer registered.

Trax reads the token's `sub` as the caller's id, `name` as their display name and `role` as their
roles. It qualifies the id with the scheme that signed the caller in, so `ada` signed in by JWT is
`TraxJwt:ada`. Two schemes that both have an `ada` can then never be mistaken for one person.

## SDK Reference

> [AddTraxJwtAuth](/docs/sdk-reference/api-auth/add-trax-jwt-auth) | [TraxAuthorize](/docs/sdk-reference/attributes/trax-authorize) | [TraxCaller](/docs/sdk-reference/api-auth/trax-caller) | [Chain](/docs/sdk-reference/train-methods/chain) | [ITrainExecutionService](/docs/sdk-reference/mediator-api/i-train-execution-service) | [Scope a data context to the caller](/docs/effect/scope-a-data-context-to-the-caller) | [Effect data testing](/docs/sdk-reference/testing/effect-data-testing) | [TraxHubTests](/docs/sdk-reference/testing/graphql-testing) | [TrainTestHost](/docs/sdk-reference/testing/mediator-testing)

---

Next: [6.4 Who may run PlaceOrder](/docs/book/customers-and-staff/who-may-run-placeorder)
