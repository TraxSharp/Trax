---
authors: [Theauxm]
areas: [auth]
status: accepted
---

# An OIDC session is bounded and carries no tokens

The session cookie `AddTraxOidcAuth` issues is named `__Host-trax.oidc`, sent with `Path=/`,
`Secure` and no `Domain`; it slides for 8 hours of inactivity and ends 12 hours after the sign-in
that started it, however active the user stays; and it does not carry the provider's tokens
unless the host calls `SaveTokensInSession()`. Each is a default a host can change, chosen so that
a stolen or planted cookie is worth as little as it can be.

## Status

**Accepted.**

## Considered options

**Saving the tokens by default.** ASP.NET Core's template does, so a host can call the provider's
userinfo endpoint or forward the access token. Nothing in Trax reads them, and a session cookie
that carries a refresh token turns a stolen cookie into standing access at the provider. A host
that needs them opts in.

**Bounding the session by the id token's lifetime (`UseTokenLifetime`).** It ties the session to
the provider, but a sliding cookie renews from its own span, so it does not cap anything, and an
id token often lives minutes, which would sign users out mid-task. The cookie instead records when
the sign-in happened, because sliding renewal resets the ticket's `IssuedUtc`, and refuses one
older than the limit, or one with no record.

**Keeping the name `trax.oidc`.** Without the `__Host-` prefix a sibling subdomain can set a
cookie of the same name for the parent domain and fix a victim's session. The prefix makes the
browser enforce what Trax already set, and pins the path, which the cookie handler would
otherwise default to the request's path base.

## Consequences

**Upgrading signs everyone out once.** The old `trax.oidc` cookie is no longer read, and a
cookie without the sign-in record is refused.

**A host that sets a cookie domain or path renames the cookie.** A browser drops a `__Host-`
cookie that names a domain or a path other than `/`.

## Exemplars

- `OidcSessionTests` pins the cookie's attributes as a host sends them, the absolute lifetime
  across a sliding renewal, and `WithMaxSessionLifetime`.
- [AddTraxOidcAuth](/docs/sdk-reference/api-auth/add-trax-oidc-auth#session-cookie) is the rule
  this produces.

Not covered: nothing checks that a host which customizes the cookie keeps the prefix's
requirements.

## Changelog

- **2026-12-04**: Recorded.
