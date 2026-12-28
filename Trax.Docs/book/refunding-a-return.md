---
title: "16. Refunding a return"
description: "Chapter 16 of the Trax book: refund an accepted return on the worker, with answers a retry replays and a checkpoint so it never refunds twice."
type: tutorial
area: general
parent: The Trax book
nav_order: 26
---

# 16. Refunding a return

A return the check accepts is refunded by nobody yet. In this chapter the check schedules a refund
on the worker, a run of its own with two retries. Before it pays, the refund asks two questions:
did the order go wrong or did the customer change their mind, and can the refund be paid without
a person checking it first. A real shop asks a model. This one asks a stand-in that reads the
reason.

A refund talks to the payment provider and then to the mail server, and either can fail. Its retry
must not ask the questions again and get other answers, and it must not refund twice. Trax replays
the failed run's answers on its retry, and a checkpoint after the refund lets a later retry start
there.

This chapter starts from the end of [chapter 15](/docs/book/checks-in-parallel-and-resuming).

## In this chapter

1. [Refunds and email](/docs/book/refunding-a-return/refunds-and-email)
2. [The questions](/docs/book/refunding-a-return/the-questions)
3. [The train](/docs/book/refunding-a-return/the-train)
4. [Schedule it](/docs/book/refunding-a-return/schedule-it)
5. [When it fails](/docs/book/refunding-a-return/when-it-fails)
6. [Test it](/docs/book/refunding-a-return/test-it)

## SDK Reference

> [Decide](/docs/sdk-reference/train-methods/decide) | [Switch](/docs/sdk-reference/train-methods/switch) | [Gate](/docs/sdk-reference/train-methods/gate) | [IDecider](/docs/sdk-reference/train-methods/i-decider) | [Checkpoint](/docs/sdk-reference/train-methods/checkpoint) | [ITraxScheduler](/docs/sdk-reference/scheduler-api/i-trax-scheduler) | [Decisions](/docs/core/decisions) | [Recorded decisions](/docs/effect/decisions)

---

Next: [16.1 Refunds and email](/docs/book/refunding-a-return/refunds-and-email)
