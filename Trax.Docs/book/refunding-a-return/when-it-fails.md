---
title: "16.5 When it fails"
description: "Chapter 16 of the Trax book, section 5: When it fails."
type: tutorial
area: general
parent: "16. Refunding a return"
grand_parent: The Trax book
nav_order: 5
snippet_context: none
follows: book/refunding-a-return/schedule-it
---

# 16.5 When it fails

Take a mug that arrived broken, with the payment provider set to time out once and the mail server
set to fail once. The refund runs three times:

| Attempt | What it does | How it ends |
|---|---|---|
| 1 | Asks both questions: `OurMistake`, and 0.93 for paying now. Refunds in full, and the provider times out. | Failed in `IssueRefund`, before the checkpoint |
| 2 | Runs from the top. Both answers are replayed from attempt 1; the return reader is not asked. Refunds, stores the checkpoint, and the email fails. | Failed in `EmailCustomer`, after the checkpoint |
| 3 | Starts at the checkpoint with the stored outcome, and sends the email. | Completed |

The provider made one refund. The homepage at [traxsharp.net](https://traxsharp.net) plays this
run, recorded from the shop.

- **A replay is checked, not trusted.** Attempt 2 takes attempt 1's answers because its input is
  the same, its case hashes the same, and the questions are the ones those answers were given to.
  Change any of them and the question is asked again.
- **The checkpoint decides where a retry starts.** Attempt 2 failed after it, so attempt 3 starts
  there. Attempt 1 failed before it, so attempt 2 starts from the top, where the replayed answers
  keep the path the same.
- **The console shows all of it.** Each attempt is a run of the refund's manifest. A run's page
  lists its steps, marks the answers it replayed and the run it replayed them from, and shows where
  a resumed run started.

A run that fails all three times is dead-lettered, as the restock was in chapter 10, and a member
of staff decides what to do with it.

## SDK Reference

> [Recorded decisions](/docs/effect/decisions) | [Checkpoints and branches](/docs/core/checkpoints-and-branches) | [How retries work](/docs/scheduler/how-retries-work)

---

Next: [16.6 Test it](/docs/book/refunding-a-return/test-it)
