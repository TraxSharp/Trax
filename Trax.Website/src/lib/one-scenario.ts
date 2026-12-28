// One scenario from an online shop's returns, and what Trax gives each person on the team from it: the home page's map
// (OneScenario), the same picture as Trax.Docs/images/one-sentence.svg. Each person's box is one line in, one thing out:
// the words of the scenario it comes from, and what Trax makes of them. The shop is the one the docs' book builds, but
// the page never assumes the reader knows that. Every line quoted here is checked against the file it is quoted from
// (tests/one-scenario.test.ts), so the page cannot drift from the shop.

export type HueName = "violet" | "blue" | "green" | "pink" | "teal" | "amber";

/** A line of the scenario, and the words on it that a person's box comes from, set apart. */
export interface ScenarioLine {
  text: string;
  marked?: string;
}

/** A line of a column's preview: its words, and the colour they take, or muted. */
export interface PreviewLine {
  text: string;
  tone?: "muted" | "refused" | "passed" | "dot-grey" | "dot-amber" | "dot-green";
}

/** A quote from a file in the repository, shown in a role's panel. */
export interface Quote {
  /** Where it is, from the repository root. */
  source: string;
  /** What the panel calls it, before the file's name. */
  label: string;
  lines: string[];
  /** Set when the quote is a sketch over real names (a page the shop does not have): the names are checked, not the lines. */
  names?: string[];
}

export interface Role {
  id: string;
  who: string;
  hue: HueName;
  /** The words of the scenario this box comes from: inside one line's marked span. */
  from: string;
  /** What Trax makes from those words, as the box shows it before it is opened. */
  preview: PreviewLine[];
  /** Where the shop holds what the preview shows, and the text there that it is drawn from. */
  shows: { source: string; names: string[] };
  /** What Trax provides this person, one plain sentence each. */
  provides: string[];
  quotes: Quote[];
  /** Where to see more of it. */
  more: { href: string; label: string };
}

const SHOP = "Trax.Samples/book/Shopfront";

export const feature = { source: `${SHOP}/features/returns.feature`, label: "returns.feature" };

export const scenario: ScenarioLine[] = [
  { text: "Scenario: A return with no reason is refused", marked: "A return with no reason is refused" },
  { text: "Given Ada's return has no reason", marked: "has no reason" },
  { text: "When Ada sends her return", marked: "sends" },
  { text: 'Then Ada is told "Say why you are sending it back."', marked: '"Say why you are sending it back."' },
  { text: "And Ada's return is still a draft", marked: "is still a draft" },
];

export const roles: Role[] = [
  {
    id: "product",
    who: "Product",
    hue: "violet",
    from: "has no reason",
    preview: [{ text: "Not sent → Being checked" }, { text: "needs a reason", tone: "muted" }],
    shows: {
      source: `${SHOP}/machines/from-features/order-return.ir.json`,
      names: ['"from":"Draft","guard":{"field":"reason","rule":"nonEmpty"', '"to":"Checking","trigger":"Send"'],
    },
    provides: [
      "Trax reads the scenarios, with a lexicon, the short glossary of what the scenarios' words mean, and builds the process from them: the stages a return goes through, the moves between them, and who may make each move.",
      "The scenarios stay the specification. Change a sentence and regenerate, and the app and its tests change with it.",
      "Developers write code only for the work behind a step, such as checking that the order is the customer's.",
    ],
    quotes: [
      {
        source: `${SHOP}/features/returns.lexicon`,
        label: "the lexicon the returns scenarios use, in",
        lines: [
          'State: Draft     "is a draft"',
          'State: Checking  "is being checked"',
          'Trigger: Send "sends {subject}"',
          "Guard: hasReason when reason is not empty",
          'Fails: "has no reason"',
        ],
      },
    ],
    more: { href: "#features", label: "A longer example, step by step" },
  },
  {
    id: "frontend",
    who: "Frontend",
    hue: "blue",
    from: '"Say why you are sending it back."',
    preview: [{ text: "Reason", tone: "muted" }, { text: "Say why you are sending it back.", tone: "refused" }],
    shows: {
      source: `${SHOP}/web/src/trax/order-return/order-return.machine.g.ts`,
      names: ['"guardMessage":"Say why you are sending it back."'],
    },
    provides: [
      "trax client generates the TypeScript that talks to the server: a typed call for every move, and a React hook for each process.",
      "The hook knows which moves are allowed right now, so a button can be disabled before anyone clicks it.",
      "When the server moves the return, the page updates on its own.",
      "A refusal arrives with the scenario's own message, ready to show.",
    ],
    quotes: [
      {
        source: `${SHOP}/web/src/trax/order-return/order-return.client.g.ts`,
        label: "a page over the hook trax client generated in",
        lines: [
          "const ret = useRememberedOrderReturn();",
          "",
          '<button disabled={!ret.can("Send")} onClick={() => ret.send("Send")}>',
          "  Send it back",
          "</button>",
          '{ret.problem && <p role="alert">{ret.problem.message}</p>}',
        ],
        names: ["export const useRememberedOrderReturn = hooks.useRemembered"],
      },
    ],
    more: { href: "#live-updates", label: "Pages that update live" },
  },
  {
    id: "qa",
    who: "QA",
    hue: "green",
    from: "A return with no reason is refused",
    preview: [{ text: "✓ A return with no reason is refused", tone: "passed" }],
    shows: { source: `${SHOP}/features/returns.feature`, names: ["Scenario: A return with no reason is refused"] },
    provides: [
      "Trax supplies the code behind every sentence of the scenario, so the scenario runs as a test as written.",
      "It runs against the real server, the one you deploy, on every change.",
      "It also runs in memory, without a server, while the scenario is still being written.",
    ],
    quotes: [
      {
        source: `${SHOP}/features/returns.feature`,
        label: "the test, which is the scenario, in",
        lines: [
          "Scenario: A return with no reason is refused",
          "  Given Ada's return has no reason",
          "  When Ada sends her return",
          '  Then Ada is told "Say why you are sending it back."',
          "  And Ada's return is still a draft",
        ],
      },
    ],
    more: { href: "#features", label: "How each phrase becomes a check" },
  },
  {
    id: "security",
    who: "Security",
    hue: "pink",
    from: "sends",
    preview: [{ text: "Send a return" }, { text: "customers, support", tone: "muted" }],
    shows: { source: `${SHOP}/machines/from-features/access.txt`, names: ["order-return Send: customer, support"] },
    provides: [
      "The lexicon says who a customer is: anyone signed in with the Customer role. The role comes from the sign-in the app already has; Trax reads the roles ASP.NET Core hands it. Each move goes only to the people the scenarios have make it.",
      "Trax writes every grant to a file, one line each, so a change in who may do what shows up in review.",
      "Everyone else is refused on the server before anything changes, and a move nobody was given, nobody may make. Ada sees and sends only her own returns.",
    ],
    quotes: [
      {
        source: `${SHOP}/machines/from-features/access.txt`,
        label: "every grant, generated from the scenarios, in",
        lines: ["@customer: roles Customer", "@support: roles SupportAgent", "order-return Send: customer, support", "order-return read: customer"],
      },
      {
        source: "Trax.StateMachine/dotnet/src/Trax.StateMachine.Persistence/CallerRules.cs",
        label: "what anyone else is told, from",
        lines: ['{ "code": "FORBIDDEN", "message": "You may not do this." }'],
        names: ["You may not do this."],
      },
    ],
    more: { href: "#on-the-server", label: "Every move is checked on the server" },
  },
  {
    id: "operations",
    who: "Operations",
    hue: "teal",
    from: "is still a draft",
    preview: [
      { text: "Ada's return", tone: "muted" },
      { text: "Draft", tone: "dot-grey" },
    ],
    shows: { source: `${SHOP}/features/returns.lexicon`, names: ['State: Draft     "is a draft"'] },
    provides: [
      "A return is a state machine: at any moment it is in exactly one state (Draft, Checking, Accepted, Refused), and it moves only the ways the scenarios allow. The server keeps that state, not the browser.",
      "Checking the order is a workflow: steps the server runs in the background, on a separate worker. Each run is recorded, retried if it fails, and set aside for a person if it keeps failing.",
      "The operations console, which comes with Trax, shows each return's state and history (what moved it, who, and when) and each workflow run, step by step.",
      "The console shows each state by its name. Customers and staff see the label the lexicon gives it, such as Not sent for Draft.",
    ],
    quotes: [
      {
        source: `${SHOP}/features/returns.lexicon`,
        label: "the states the console shows, and the labels customers and staff see, from",
        lines: [
          'State: Draft     "is a draft"',
          'State: Checking  "is being checked"',
          'Label: Draft     "Not sent"',
          'Label: Checking  "Being checked"',
        ],
      },
    ],
    more: { href: "/dashboard", label: "Open the console" },
  },
  {
    id: "agents",
    who: "AI agents",
    hue: "amber",
    from: '"Say why you are sending it back."',
    preview: [{ text: "agent sends it", tone: "muted" }, { text: "Say why you are sending it back.", tone: "refused" }],
    shows: { source: `${SHOP}/web/src/trax/manifest.json`, names: ['"guardMessage":"Say why you are sending it back."'] },
    provides: [
      "An agent uses the same API as the page, signed in as itself, with a role of its own.",
      "It can make only the moves the scenarios declare, and a refusal tells it why, so it can fix its request instead of guessing.",
      "What an agent did is in the same history as what people did.",
    ],
    quotes: [
      {
        source: `${SHOP}/web/src/trax/manifest.json`,
        label: "the request, from the API Trax serves, in",
        lines: ["send(id: $id, requestId: $requestId)", "  { state problem { code message } }"],
        names: ["send(id: $id, requestId: $requestId", "problem { code message }"],
      },
      {
        source: `${SHOP}/features/returns.feature`,
        label: "the answer, with the message from",
        lines: ['{ "code": "GUARD_FAILED",', '  "message": "Say why you are sending it back." }'],
        names: ["Say why you are sending it back."],
      },
    ],
    more: { href: "#agents", label: "AI agents follow the same rules" },
  },
];

/** Where a quote is read on GitHub. */
export const sourceOf = (path: string) => `https://github.com/TraxSharp/Trax/blob/main/${path}`;
