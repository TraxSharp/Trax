---
title: "22.1 The agent in the features"
description: "Chapter 22 of the Trax book, section 1: the support agent is an actor, granted two moves on a customer's return."
type: tutorial
area: general
parent: "22. A support agent"
grand_parent: The Trax book
nav_order: 1
snippet_context: none
follows: book/staff-decide-returns/test-it
---

# 22.1 The agent in the features

To the hub the agent is a caller like any other, with a role: `SupportAgent`.

`Shopfront.Core/Auth/Roles.cs`:

```csharp compile=app file=Shopfront.Core/Auth/Roles.cs
namespace Shopfront.Auth;

public static class Roles
{
    public const string Customer = "Customer";
    public const string Staff = "Staff";
    public const string SupportAgent = "SupportAgent";
}
```

In the lexicon it is an actor, `support`. It reads every customer's returns (`Read by:`), and two
triggers name it under `Moved by:`: `Describe` and `Send`. `Accept` and `Refuse` stay staff's.

`features/returns.lexicon`:

```text file=features/returns.lexicon
# What the returns features' words mean. `dotnet trax machine from-gherkin` elaborates it to
# machines/from-features/glossary.json, with the machine it derives.
Version: 1

Actor: customer "a customer"
  Roles: Customer
Actor: staff "a staff member"
  Roles: Staff
Actor: support "the support agent"
  Roles: SupportAgent

Machine: order-return "return"
  Owned by: customer
  Read by: staff, support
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
    Moved by: support
  Trigger: Send "sends {subject}"
    Moved by: support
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

The scenarios say what the agent may and may not do. Sam is the agent. A send with no reason is
refused with the message a customer gets, and an accept is not allowed: Sam reads Ada's return,
so the hub says `FORBIDDEN` rather than pretending it is not there.

`features/support.feature`:

```gherkin file=features/support.feature
Feature: The support agent drafts returns from customer emails
  A customer who writes in about an order has the return filled in and sent for them by the
  support agent, from what the email says. The agent makes only the moves the features grant it:
  it fills in and sends a customer's return, and staff decide what the check cannot.

  Background:
    Given Ada is a customer
    And Sam is the support agent
    And Bo is a staff member
    And Ada has a return

  Scenario: The agent fills in a return from the customer's email
    When Sam fills in Ada's return for order "3f2b8c1e-5d4a-4f7b-9c2e-1a6d8e0b7f45" because "It arrived broken"
    Then Ada's return is a draft
    And Ada's returns show reason "It arrived broken"

  Scenario: The agent sends a return with a reason to be checked
    Given Ada's return has a reason
    When Sam sends Ada's return
    Then Ada's return is being checked

  Scenario: The agent cannot send a return with no reason
    Given Ada's return has no reason
    When Sam sends Ada's return
    Then Sam is told "Say why you are sending it back."
    And Ada's return is still a draft

  Scenario: The agent may not accept a return
    Given Ada's return could not be checked
    When Sam accepts Ada's return
    Then Sam is not allowed

  # The check and the refund are runs on the worker, which the tests do not start.
  @in-memory
  Scenario: Staff accept a return the agent sent and the check could not decide
    Given Ada's return has a reason
    When Sam sends Ada's return
    Then Ada's return is being checked
    When the return cannot be checked
    Then Ada's return could not be checked
    When Bo accepts Ada's return
    Then Ada's return is being refunded
    When the refund is scheduled
    Then Ada's return is accepted
```

Derive the machine again:

```bash
dotnet trax machine from-gherkin --features features --out machines/from-features
```

`access.txt` gains the agent:

```text
@customer: roles Customer
@staff: roles Staff
@support: roles SupportAgent
order-return Accept moved by: staff
order-return Accept: staff
order-return Describe moved by: support
order-return Describe: customer, support
order-return Refuse moved by: staff
order-return Refuse: staff
order-return Send moved by: support
order-return Send: customer, support
order-return read by: staff, support
order-return read: customer
order-return start: customer
view returns: customer, staff
```

The glossary records the same grants on the machine's triggers, along with the actor and the role
it holds. This is the whole file as the shop now has it:

`machines/from-features/glossary.json`:

```json file=machines/from-features/glossary.json
{
  "version": 1,
  "actors": {
    "customer": {
      "noun": "a customer",
      "roles": [
        "Customer"
      ]
    },
    "staff": {
      "noun": "a staff member",
      "roles": [
        "Staff"
      ]
    },
    "support": {
      "noun": "the support agent",
      "roles": [
        "SupportAgent"
      ]
    }
  },
  "machines": {
    "order-return": {
      "ownedBy": "customer",
      "readBy": [
        "staff",
        "support"
      ],
      "noun": "return",
      "start": "has a return",
      "initial": "Draft",
      "context": [
        {
          "name": "orderId",
          "type": "string",
          "nullable": false,
          "constraints": []
        },
        {
          "name": "reason",
          "type": "string",
          "nullable": false,
          "constraints": []
        }
      ],
      "states": {
        "Draft": "is a draft",
        "Checking": "is being checked",
        "Accepted": "is accepted",
        "Refused": "was refused",
        "Unchecked": "could not be checked",
        "Refunding": "is being refunded",
        "Declined": "was declined"
      },
      "triggers": {
        "Describe": {
          "phrase": "fills in {subject} for order {orderId} because {reason}",
          "input": [
            {
              "name": "orderId",
              "type": "string",
              "nullable": false,
              "constraints": []
            },
            {
              "name": "reason",
              "type": "string",
              "nullable": false,
              "constraints": []
            }
          ],
          "reduce": {
            "reduce": "set",
            "steps": [
              {
                "field": "orderId",
                "value": {
                  "input": "orderId"
                }
              },
              {
                "field": "reason",
                "value": {
                  "input": "reason"
                }
              }
            ]
          },
          "movedBy": [
            "support"
          ]
        },
        "Send": {
          "phrase": "sends {subject}",
          "movedBy": [
            "support"
          ]
        },
        "Accept": {
          "phrase": "accepts {subject}",
          "movedBy": [
            "staff"
          ]
        },
        "Refuse": {
          "phrase": "refuses {subject}",
          "movedBy": [
            "staff"
          ]
        }
      },
      "guards": {
        "hasReason": {
          "holds": "has a reason",
          "fails": "has no reason",
          "rule": {
            "rule": "nonEmpty",
            "source": "context",
            "field": "reason"
          }
        }
      },
      "invokes": {
        "Checking": {
          "train": "Shopfront.Trains.ReturnOrder.IReturnOrderTrain",
          "input": {
            "orderId": "orderId",
            "reason": "reason",
            "customerId": "$owner"
          },
          "output": [
            {
              "name": "accepted",
              "type": "boolean",
              "nullable": false,
              "constraints": []
            }
          ],
          "outcomes": {
            "the return is accepted": {
              "outcome": "done",
              "when": {
                "rule": "boolEquals",
                "source": "input",
                "field": "accepted",
                "value": true
              }
            },
            "the return is refused": {
              "outcome": "done",
              "when": {
                "rule": "boolEquals",
                "source": "input",
                "field": "accepted",
                "value": false
              }
            },
            "the return cannot be checked": {
              "outcome": "failed"
            },
            "the return is called off": {
              "outcome": "cancelled"
            }
          },
          "examples": {
            "the return is accepted": {
              "accepted": true
            },
            "the return is refused": {
              "accepted": false
            }
          }
        },
        "Refunding": {
          "train": "Shopfront.Trains.ApproveReturn.IApproveReturnTrain",
          "input": {
            "orderId": "orderId",
            "reason": "reason",
            "customerId": "$owner"
          },
          "output": [
            {
              "name": "accepted",
              "type": "boolean",
              "nullable": false,
              "constraints": []
            }
          ],
          "outcomes": {
            "the refund is scheduled": {
              "outcome": "done",
              "when": {
                "rule": "boolEquals",
                "source": "input",
                "field": "accepted",
                "value": true
              }
            },
            "the refund cannot be scheduled": {
              "outcome": "failed"
            },
            "the refund is called off": {
              "outcome": "cancelled"
            }
          },
          "examples": {
            "the refund is scheduled": {
              "accepted": true
            }
          }
        }
      }
    }
  },
  "views": {
    "returns": {
      "reads": [
        {
          "machine": "order-return"
        }
      ],
      "fields": {
        "status": {
          "from": "order-return.state",
          "labels": {
            "Draft": "Not sent",
            "Checking": "Being checked",
            "Accepted": "Accepted",
            "Refused": "Refused",
            "Unchecked": "Not checked yet",
            "Refunding": "Being refunded",
            "Declined": "Refused"
          }
        },
        "reason": {
          "from": "order-return.reason"
        }
      }
    }
  }
}
```

Start the hub, and it refuses:

```text
System.InvalidOperationException: 1 problem(s) stop this host's state machines from invoking their trains:
  - The machine 'order-return' invokes IReturnOrderTrain in Checking, whose [TraxAuthorize] names roles Customer, but Send (Requires(one of Customer, SupportAgent)) admits a caller holding SupportAgent without Customer. Entering the state runs the train for whoever sent the event, so each way in must require at least what the train does: declare it on the event, invoke the train from a system-owned machine, or relax the train.
```

Sending a return runs the check, and the check's train admits customers only. The agent sends returns
now, so the train admits its role too. It still runs for the return's owner, so the order it checks is
Ada's.

`Shopfront.Core/Trains/ReturnOrder/ReturnOrderTrain.cs`:

```csharp compile=app file=Shopfront.Core/Trains/ReturnOrder/ReturnOrderTrain.cs
using Shopfront.Auth;
using Shopfront.Trains.ReturnOrder.Junctions;
using Trax.Core.Functional;
using Trax.Effect.Attributes;
using Trax.Effect.Services.ServiceTrain;

namespace Shopfront.Trains.ReturnOrder;

// Run by a return's Checking state, for the customer who owns the return. The customer sends it
// there, or the support agent does for them (chapter 22).
[TraxAuthorize(Roles = $"{Roles.Customer},{Roles.SupportAgent}")]
public class ReturnOrderTrain : ServiceTrain<ReturnOrderInput, ReturnOrderOutput>, IReturnOrderTrain
{
    protected override Task<Either<Exception, ReturnOrderOutput>> Junctions() =>
        Chain<CheckTheOrderJunction>().Chain<ScheduleRefundJunction>().Resolve();
}
```

## SDK Reference

> [Lexicon](/docs/reference/lexicon) | [Feature files](/docs/reference/feature-files)

---

Next: [22.2 The agent](/docs/book/a-support-agent/the-agent)
