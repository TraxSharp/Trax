---
authors: [Theauxm]
areas: [platform]
status: accepted
---

# A C# machine's decision is read when the machines are registered

A state a C# machine declares with `Decides<TDecision>` runs the library decide train, which a host registers only when
one of its machines makes a decision: registered everywhere, its chain would put every host with machines under the
decider and decision-recording checks, which refuse a host that never asks anything. Whether a host decides has to be
known when `AddMediator` scans for trains, before any container exists. So `AddStateMachines` builds each C# machine it
registers, from the instance the host registered or with its type's parameterless constructor, and reads its decisions
into the same catalog a host file's decisions go into.

## Status

**Accepted.**

## Considered options

**Register the decide train on every host that has machines.** Rejected: the scheduler's decision-recording check would
refuse every host with machines and no `AddDecisionRecording`, and the deciders check would demand a decider for
nothing.

**An option the host sets (`o.DecidesInCSharp()`).** Rejected: the machine already says it decides, and a second place
to say it is one to forget. Leaving it out would fail the host at startup anyway, so the option would add a step
without adding a choice.

**Read the decisions from the container at startup.** Rejected: the mediator's train registry and the route are fixed
by then.

## Consequences

Each C# machine's `Configure` runs once more, at registration, on an instance used only to read it. A machine whose
declaration throws is skipped there and fails at startup as it always has.

A machine the host registers from a factory, by a type with no parameterless constructor, or after `AddStateMachines`
is not read, so a decision it declares is not served, and the host refuses to start because the train its state
invokes is not registered. The SDK reference says to register such a machine as an instance before the call.

## Exemplars

- `MachineDecidesRegistrationTests` registers a deciding machine before and after `AddStateMachines` and requires the
  decide train and the catalog only in the first case, none on a host whose machines decide nothing, and a decision
  budget accepted for a C# decision without `ServeFeatures`.
- [Machine: IDecidesBuilder](/docs/sdk-reference/statemachine-api/machine#idecidesbuilder) is the rule this produces.

Not covered: a machine registered too late is refused only by the invoke check, whose message names the unregistered
train rather than the registration order.

## Changelog

- **2026-12-04**: Recorded, with `Decides<TDecision>` on the C# machine builder.
