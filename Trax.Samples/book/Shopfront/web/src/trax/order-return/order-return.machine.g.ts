// AUTO-GENERATED from order-return.ir.json by generateMachineFactory. Do not edit by hand.
// Imports the engine from "@traxsharp/state-machine" (trax machine generate --import-style specifier, the
// default without --engine-src). Name another module with --specifier <module>, or import an engine
// checkout by relative path with --import-style relative --engine-src <engine/src>.

import { typedMachineFromIr, type IrDocument } from "@traxsharp/state-machine";
import type { OrderReturnSpec } from "./order-return.contexts.g";

const ir = {
  "irFormat": 1,
  "committedStates": [],
  "context": {
    "Accepted": {
      "fields": [
        {
          "constraints": [],
          "name": "orderId",
          "nullable": false,
          "type": "string"
        },
        {
          "constraints": [],
          "name": "reason",
          "nullable": false,
          "type": "string"
        }
      ]
    },
    "Checking": {
      "fields": [
        {
          "constraints": [],
          "name": "orderId",
          "nullable": false,
          "type": "string"
        },
        {
          "constraints": [],
          "name": "reason",
          "nullable": false,
          "type": "string"
        }
      ]
    },
    "Draft": {
      "fields": [
        {
          "constraints": [],
          "name": "orderId",
          "nullable": false,
          "type": "string"
        },
        {
          "constraints": [],
          "name": "reason",
          "nullable": false,
          "type": "string"
        }
      ]
    },
    "Refused": {
      "fields": [
        {
          "constraints": [],
          "name": "orderId",
          "nullable": false,
          "type": "string"
        },
        {
          "constraints": [],
          "name": "reason",
          "nullable": false,
          "type": "string"
        }
      ]
    },
    "Unchecked": {
      "fields": [
        {
          "constraints": [],
          "name": "orderId",
          "nullable": false,
          "type": "string"
        },
        {
          "constraints": [],
          "name": "reason",
          "nullable": false,
          "type": "string"
        }
      ]
    }
  },
  "id": "order-return",
  "initialContext": {
    "orderId": "",
    "reason": ""
  },
  "initialState": "Draft",
  "inputs": {
    "Describe": {
      "fields": [
        {
          "constraints": [],
          "name": "orderId",
          "nullable": false,
          "type": "string"
        },
        {
          "constraints": [],
          "name": "reason",
          "nullable": false,
          "type": "string"
        }
      ]
    }
  },
  "outcomes": {
    "Checking.cancelled": {
      "edges": [
        {
          "to": "Unchecked"
        }
      ],
      "outcome": "cancelled",
      "state": "Checking"
    },
    "Checking.done": {
      "edges": [
        {
          "guard": {
            "field": "accepted",
            "rule": "boolEquals",
            "source": "input",
            "value": true
          },
          "to": "Accepted"
        },
        {
          "guard": {
            "field": "accepted",
            "rule": "boolEquals",
            "source": "input",
            "value": false
          },
          "to": "Refused"
        }
      ],
      "outcome": "done",
      "output": {
        "fields": [
          {
            "constraints": [],
            "name": "accepted",
            "nullable": false,
            "type": "boolean"
          }
        ]
      },
      "state": "Checking"
    },
    "Checking.failed": {
      "edges": [
        {
          "to": "Unchecked"
        }
      ],
      "outcome": "failed",
      "state": "Checking"
    }
  },
  "states": [
    "Accepted",
    "Checking",
    "Draft",
    "Refused",
    "Unchecked"
  ],
  "transitions": [
    {
      "from": "Draft",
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
      "to": "Draft",
      "trigger": "Describe"
    },
    {
      "from": "Draft",
      "guard": {
        "field": "reason",
        "rule": "nonEmpty",
        "source": "context"
      },
      "guardMessage": "Say why you are sending it back.",
      "to": "Checking",
      "trigger": "Send"
    }
  ],
  "triggers": [
    "Describe",
    "Send"
  ],
  "version": 1
} as IrDocument;

/** SHA-256 of this machine's IR — the version-skew handshake token (matches C#'s IMachine.SchemaHash). */
export const irHash = "5df046e87fcc3200f378f705b2a0c9dc7655ca8388920e2278874371fcd7628f";

/** The order-return machine, built from the IR and typed by OrderReturnSpec. No hand-written twin. */
export const orderReturn = typedMachineFromIr<OrderReturnSpec>(ir, irHash);
