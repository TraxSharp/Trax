import Link from "next/link";
import SampleSource from "./SampleSource";

// Decisions written in features, from the SupportDesk sample. Each row says only what ships.
const rows: { who: string; body: string }[] = [
  {
    who: "You write",
    body: "The question, every answer it may get, and where each answer goes. In the sample, a refund over 200 goes to a person however sure the model is.",
  },
  {
    who: "The model",
    body: "Reads one field, the customer's message, and picks one of the answers you wrote. It never adds a path.",
  },
  {
    who: "CI checks",
    body: "Every answer goes where the scenarios say, with no model. The model's recorded answers are fresh and right often enough.",
  },
];

export default function DecisionsInFeatures() {
  return (
    <section className="border-b border-border py-24">
      <div className="mx-auto max-w-7xl px-4 sm:px-8">
        <div className="grid gap-10 lg:grid-cols-[minmax(0,2fr)_minmax(0,3fr)] lg:gap-16">
          <div>
            <h2 className="text-2xl font-semibold text-text-primary">A model judges, your rules choose the path</h2>
            <p className="mt-3 text-text-secondary">
              A decision can be written in the features too: which team a support ticket goes to, whether a customer
              is upset, how bad a problem is. The scenarios are the examples. They check the routing in CI, and
              <span className="font-mono text-sm"> trax machine eval</span> measures how often the model agrees with
              them.
            </p>
            <Link
              href="/docs/core/semantic-control-flow"
              className="mt-6 inline-block text-sm font-medium text-accent hover:text-accent-hover"
            >
              How a model judges without choosing the path &rarr;
            </Link>
          </div>

          <dl className="grid gap-4 sm:grid-cols-3 lg:grid-cols-1">
            {rows.map((r) => (
              <div key={r.who} className="rounded-lg border border-border bg-bg-secondary p-5">
                <dt className="text-sm font-semibold text-text-primary">{r.who}</dt>
                <dd className="mt-2 text-sm leading-relaxed text-text-secondary">{r.body}</dd>
              </div>
            ))}
          </dl>
        </div>

        <SampleSource
          folder="SupportDesk"
          files={[
            { path: "features/supportdesk.lexicon", label: "three decisions and where each answer goes" },
            { path: "features/triage.feature", label: "the examples: what a ticket says, and where it goes" },
            { path: "features/triage.answers", label: "the model's recorded answers, checked in CI" },
            { path: "Trax.Samples.SupportDesk.Api/Deciders/KeywordTriage.cs", label: "a keyword table standing in for a model" },
          ]}
          docs="/docs/core/semantic-control-flow"
          run={["samples/SupportDesk/demo.sh"]}
        />
      </div>
    </section>
  );
}
