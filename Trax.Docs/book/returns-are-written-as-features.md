---
title: "14. Returns are written as features"
description: "Chapter 14 of the Trax book: write returns as scenarios and a lexicon instead of a class, derive the machine from them, and run the scenarios as its tests."
type: tutorial
area: general
parent: The Trax book
nav_order: 24
---

# 14. Returns are written as features

Checkout and the parcel are classes: their states, events, guards and rules are C# in the
library, and their tests are C# written beside them. Returns are written another way, as
**scenarios**. A scenario is one example of what happens, in plain words, in Given, When and Then
lines:

```gherkin
Scenario: A return with no reason is refused
  Given Ada's return has no reason
  When Ada sends her return
  Then Ada is told "Say why you are sending it back."
  And Ada's return is still a draft
```

Scenarios are Gherkin, the format behind Cucumber and Reqnroll, and they live in a **feature
file**, `features/returns.feature`. Beside it is the **lexicon**, `features/returns.lexicon`, the
short glossary of what the scenarios' words mean: that `is a draft` is the state `Draft`, that
`sends her return` is the trigger `Send`, that `has no reason` is a guard on an empty reason, that
Ada is a customer.

From the two, `trax machine from-gherkin` derives the machine. It reads each When as a move and
who makes it, each Then as where the move went or the message it was refused with, and each Given
as how the return was set up, and writes the states and moves, the guard and its message, who may
do what, the train it runs and a view of a customer's returns. It then replays every scenario on
what it derived, and the test project runs the same scenarios against the hub. The scenarios are
the machine's definition and its tests at once.

What changes is only where the machine comes from. What it becomes is what chapter 12 built by
hand: a machine the hub serves as typed GraphQL beside checkout, applied and stored on the server,
refused with its reason, followed by its owner. The work behind a move is still a train, written
in C#: returns run one, `ReturnOrder`, to check the order is the customer's. Checkout stays a
class. Either way of writing a machine works, and a shop can use both; [Write machines as
features](/docs/statemachine/write-machines-as-features) says how far the scenarios go and what
they cannot say yet.

This chapter starts from the end of [chapter 13](/docs/book/the-machine-places-the-order).

## In this chapter

1. [The flow](/docs/book/returns-are-written-as-features/the-flow)
2. [The lexicon](/docs/book/returns-are-written-as-features/the-lexicon)
3. [The features](/docs/book/returns-are-written-as-features/the-features)
4. [Derive the machine](/docs/book/returns-are-written-as-features/derive-the-machine)
5. [The check](/docs/book/returns-are-written-as-features/the-check)
6. [Serve it](/docs/book/returns-are-written-as-features/serve-it)
7. [Return an order](/docs/book/returns-are-written-as-features/return-an-order)
8. [The board](/docs/book/returns-are-written-as-features/the-board)
9. [Test it](/docs/book/returns-are-written-as-features/test-it)

## SDK Reference

> [Write machines as features](/docs/statemachine/write-machines-as-features) | [Feature files](/docs/reference/feature-files) | [Feature machines](/docs/sdk-reference/statemachine-api/feature-machines) | [Feature bindings](/docs/sdk-reference/statemachine-api/feature-bindings) | [AddStateMachines](/docs/sdk-reference/statemachine-api/add-state-machines) | [Views root](/docs/sdk-reference/graphql-api/views) | [trax CLI](/docs/reference/cli)

---

Next: [14.1 The flow](/docs/book/returns-are-written-as-features/the-flow)
