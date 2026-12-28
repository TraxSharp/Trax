---
title: "21.1 Staff in the features"
description: "Chapter 21 of the Trax book, section 1: staff read every customer's returns, and accept or refuse the ones the check could not decide."
type: tutorial
area: general
parent: "21. Staff decide returns"
grand_parent: The Trax book
nav_order: 1
snippet_context: none
follows: book/deploy/before-it-takes-real-orders
---

# 21.1 Staff in the features

A return belongs to the customer who started it. Staff need two things on top of that: to read
every customer's returns, and to move one, but only by accepting or refusing it. Both go in the
lexicon.

- `Actor: staff` names the people, with the `Staff` role the shop's sign-in already gives them
  ([chapter 6](/docs/book/customers-and-staff)).
- `Read by: staff` under the machine lets staff read every owner's returns. The owner still reads
  their own, and every read of another's is audited.
- `Moved by: staff` under a trigger lets staff fire that trigger on any owner's return. It is per
  trigger, so staff can accept a return but cannot fill one in for the customer. A mover must also
  be a reader: the lexicon refuses `Moved by:` naming an actor the machine is not read by.

A refused return gets a state of its own, `Declined`, rather than the check's `Refused`: the check's
outcome lands in `Refused`, and a state an outcome lands in is reserved for it. An accepted one goes
to `Refunding`, where a train of its own schedules the refund (the next section).

`features/returns.lexicon`:

```text file=features/returns.lexicon
# What the returns features' words mean. `dotnet trax machine from-gherkin` elaborates it to
# machines/from-features/glossary.json, with the machine it derives.
Version: 1

Actor: customer "a customer"
  Roles: Customer
Actor: staff "a staff member"
  Roles: Staff

Machine: order-return "return"
  Owned by: customer
  Read by: staff
  Started by: "has a return"

  State: Draft     "is a draft"
  State: Checking  "is being checked"
  State: Accepted  "is accepted"
  State: Refused   "was refused"
  State: Unchecked "could not be checked"
  State: Refunding "is being refunded"
  State: Declined  "was declined"

  Trigger: Describe "fills in {subject} for order {orderId} because {reason}"
    Input: orderId is a string
    Input: reason is a string
    Sets: orderId, reason
  Trigger: Send "sends {subject}"
  Trigger: Accept "accepts {subject}"
    Moved by: staff
  Trigger: Refuse "refuses {subject}"
    Moved by: staff

  Guard: hasReason when reason is not empty
    Holds: "has a reason"
    Fails: "has no reason"

  Runs: Shopfront.Trains.ReturnOrder.IReturnOrderTrain in Checking
    Takes: orderId, reason
    Input: customerId from the owner
    Returns: accepted is a boolean
    Outcome: "the return is accepted"       when accepted is true
    Outcome: "the return is refused"        when accepted is false
    Outcome: "the return cannot be checked" when it fails
    Outcome: "the return is called off"     when it is called off

  Runs: Shopfront.Trains.ApproveReturn.IApproveReturnTrain in Refunding
    Takes: orderId, reason
    Input: customerId from the owner
    Returns: accepted is a boolean
    Outcome: "the refund is scheduled"        when accepted is true
    Outcome: "the refund cannot be scheduled" when it fails
    Outcome: "the refund is called off"       when it is called off

View: "returns"
  Reads: order-return
  Field: status from order-return's state
    Label: Draft     "Not sent"
    Label: Checking  "Being checked"
    Label: Accepted  "Accepted"
    Label: Refused   "Refused"
    Label: Unchecked "Not checked yet"
    Label: Refunding "Being refunded"
    Label: Declined  "Refused"
  Field: reason from order-return's reason
```

The scenarios say what staff see and do. Bo is a staff member and Ada a customer, as in every other
feature. The last three need the refund's run to answer, so they run in memory only, as chapter 14's
check scenarios do.

`features/staff.feature`:

```gherkin file=features/staff.feature
Feature: Staff decide the returns the check could not
  A return the shop's check could not decide waits for a person. Staff see every customer's
  returns, and accept or refuse the ones left unchecked. An accepted return is refunded as one
  the check accepts. A customer still sees only their own.

  Background:
    Given Ada is a customer
    And Bo is a staff member
    And Ada has a return

  Scenario: Staff see a customer's return the check could not decide
    Given Ada's return could not be checked
    Then Bo's returns show status "Not checked yet"

  Scenario: Staff accept a return the check could not decide
    Given Ada's return could not be checked
    When Bo accepts Ada's return
    Then Ada's return is being refunded
    And Ada's returns show status "Being refunded"

  Scenario: Staff refuse a return the check could not decide
    Given Ada's return could not be checked
    When Bo refuses Ada's return
    Then Ada's return was declined
    And Ada's returns show status "Refused"

  # The refund is scheduled by a run on the worker, which the tests do not start.
  @in-memory
  Scenario: A return staff accept is accepted once its refund is scheduled
    Given Ada's return could not be checked
    When Bo accepts Ada's return
    Then Ada's return is being refunded
    When the refund is scheduled
    Then Ada's return is accepted
    And Ada's returns show status "Accepted"

  @in-memory
  Scenario: A refund that cannot be scheduled leaves the return for staff
    Given Ada's return could not be checked
    When Bo accepts Ada's return
    Then Ada's return is being refunded
    When the refund cannot be scheduled
    Then Ada's return could not be checked

  @in-memory
  Scenario: A refund called off leaves the return for staff
    Given Ada's return could not be checked
    When Bo accepts Ada's return
    Then Ada's return is being refunded
    When the refund is called off
    Then Ada's return could not be checked
```

Derive the machine again:

```bash
dotnet trax machine from-gherkin --features features --out machines/from-features
```

`access.txt` now says who may do what to a return, staff included:

```text
@customer: roles Customer
@staff: roles Staff
order-return Accept moved by: staff
order-return Accept: staff
order-return Describe: customer
order-return Refuse moved by: staff
order-return Refuse: staff
order-return Send: customer
order-return read by: staff
order-return read: customer
order-return start: customer
view returns: customer, staff
```

## SDK Reference

> [Lexicon](/docs/reference/lexicon) | [Feature files](/docs/reference/feature-files) | [Write machines as features](/docs/statemachine/write-machines-as-features)

---

Next: [21.2 The approval train](/docs/book/staff-decide-returns/the-approval-train)
