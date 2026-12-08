---
authors: [Theauxm]
areas: [graphql, auth]
status: accepted
---

# The operations namespace gates independently of the endpoint

Exposing the `operations` namespace forces a choice, and until now there were only two:
`RequireAuthorization()`, which gates the whole endpoint, or `AllowAnonymousOperations()`, which
publishes the scheduler control plane. A host with public pre-login surfaces cannot take the
first, so it takes the second, and gets a public control plane it did not want.
`GateOperations(policy, roles)` is the third answer: `@authorize` on the `operations` field of
both root types, and the rest of the endpoint untouched.

The check that forces the choice now covers the read surface too. It tested
`OperationMutationsExposed` alone, so `operations { hosts }`, `logs`, `executions`, `config` and
the rest were reachable with no acknowledgement required at all. Those report internal
hostnames, private-network topology and workload volume, which is a disclosure whether or not
the mutations beside them are gated.

## Status

**Accepted.**

## Considered options

**Leaving the read surface out.** What the code did, and the reasoning was that queries are
read-only so the guard is about the mutations. The audit that produced this ADR read three
internal hostnames and their execution counts out of a deployed environment with no credentials.
Read-only is not the same as harmless.

**Gating the namespace by default.** Safer on its face, and it would break every host that
exposes operations today, including the ones whose endpoint gate already covers it. The
acknowledgement is the cheaper instrument: it costs one call, it appears in the diff, and it
cannot be arrived at by forgetting.

**An `operations`-specific policy name that Trax defines.** Rejected because it invents a second
authorization vocabulary next to the one `[TraxAuthorize]` already uses. `GateOperations` takes
the same policy and roles, combined by the same code, so a host that gates a train and the
namespace the same way gets the same rules.

## Consequences

**This is a behaviour change for hosts that exposed only queries under an open endpoint.** They
now fail at startup until they answer. That is the point, and the message names all three
answers rather than only the two it used to offer.

**`AllowAnonymousOperations()` means what its name says.** It was the only escape from a startup
exception, so calling it recorded nothing about intent. With a third answer available, reaching
for it is a decision again.

**The gate names who it admits.** A parameterless `GateOperations()` used to require only an
authenticated caller. On a host with public sign-up that is every user, and every one of them
could read execution inputs, outputs and logs and requeue, cancel and reconfigure work, which is
the public control plane this ADR exists to prevent, reached by the call that was pitched as the
safe one. It now fails at startup; a policy or roles is required, and a host where every
authenticated principal really is an operator says so with
`GateOperationsToAuthenticatedUsers()`. The signature keeps its optional parameters, so code
compiled against the old one still binds and meets the refusal at startup rather than a
missing method.

**The endpoint gate is not an answer.** `RequireAuthorization()` without a gate of the
namespace's own used to satisfy the check. On most hosts it admits every user of the
application, not its operators, so it says nothing about who may operate. Exposing the
namespace now needs `GateOperations(...)`, `GateOperationsToAuthenticatedUsers()` or
`AllowAnonymousOperations()` whether or not the endpoint is gated, and `RequireAuthorization()`
alone fails at startup with a message naming the first two. The operations view of the
subscriptions follows the same rule: with no gate declared it is granted only under
`AllowAnonymousOperations()`, never on the strength of the endpoint gate.

**Persisted operations does not touch the namespace.** `UsePersistedOperations` used to graft it
on, so taking enforcement meant taking a GraphQL-exposed scheduler console, and a deploy pipeline
that uploads documents needed the operator's credential. The management fields now sit at the
root, `persistedOperations { ... }` on both root types, behind a gate of their own that
`GateManagement(policy, roles)` declares, with the same rules as `GateOperations`. With no gate
declared they are not in the schema. Storage, enforcement, cache and invalidation are there either
way.

## Exemplars

- `OperationsExposureTests` pins the three answers, the refusal of `RequireAuthorization()`
  alone, the refusal of a `GateOperations` with
  neither a policy nor roles, the two contradictions
  (`AllowAnonymousOperations` with either gate), the dead-configuration case, and that the
  directive reaches both root fields and is absent without the gate.
- `AdminOperationsAuthorizationTests` drives all of it over HTTP, including the case the feature
  exists for: with the namespace gated, an anonymous caller is refused there and still served by
  a public field on the same endpoint.
- `MachineInstanceQueriesOverHttpTests` and `ParityOperationsOverHttpTests` drive the
  state-machine instance view and the fields added to match the dashboard over HTTP on a host
  gating the namespace to a role: the role holder is served, and a caller without the role is
  refused.
- `ExtensionMethodTests` covers `UsePersistedOperations` leaving the namespace off while
  enforcement and storage stay registered.
- `PersistedOperationsManagementGateTests` pins the management gate over HTTP: the fields are
  absent until it is declared, a caller with the management role uploads and is refused under
  `operations`, an anonymous caller is refused, and an unregistered policy fails startup.

Not covered: nothing checks that the policy or roles passed to `GateOperations` are registered
with ASP.NET Core. An unknown policy name fails at request time, the same way it does for
`[TraxAuthorize]`.

## Changelog

- **2026-12-08**: `MachineInstanceQueriesOverHttpTests` and `ParityOperationsOverHttpTests` named; both already cited this ADR.
- **2026-10-23**: `RequireAuthorization()` no longer answers for the namespace; the answers are
  `GateOperations`, `GateOperationsToAuthenticatedUsers` and `AllowAnonymousOperations`.
- **2026-10-15**: `UsePersistedOperations` no longer exposes the namespace. Persisted-operation
  management moved to the root behind its own gate, `GateManagement`; `ExposeOperationsNamespace`
  is removed.
- **2026-09-27**: `GateOperations` requires a policy or roles; "any authenticated user" is
  `GateOperationsToAuthenticatedUsers()`.
- **2026-09-15**: Recorded.
