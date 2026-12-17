import Link from "next/link";
import { answers } from "@/lib/adopting";

// What a team asks before it adds Trax to an app it already has: what it needs, where to start, how access works and
// how to leave. Each answer links to the docs page that says it in full.
export default function Adopting() {
  return (
    <section id="adopting" className="scroll-mt-20 border-b border-border py-24">
      <div className="mx-auto max-w-7xl px-4 sm:px-8">
        <h2 className="text-2xl font-semibold text-text-primary">Adding Trax to an app you already have</h2>
        <dl className="mt-8 grid gap-x-10 gap-y-8 md:grid-cols-2">
          {answers.map((a) => (
            <div key={a.question}>
              <dt className="font-medium text-text-primary">{a.question}</dt>
              <dd className="mt-1.5 text-text-secondary">
                {a.answer}{" "}
                <Link href={a.href} className="whitespace-nowrap text-sm font-medium text-accent hover:text-accent-hover">
                  {a.label} &rarr;
                </Link>
              </dd>
            </div>
          ))}
        </dl>
      </div>
    </section>
  );
}
