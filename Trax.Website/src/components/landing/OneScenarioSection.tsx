import DemoSection from "./DemoSection";
import OneScenario from "./OneScenario";

// The map of the page: one scenario from an online shop, and what each person on the team gets from it, each column
// linking down to the section that shows more of it. Same picture as the README's (Trax.Docs/images/one-sentence.svg).
export default function OneScenarioSection() {
  return (
    <DemoSection
      title="One scenario, and what each person gets from it"
      intro={
        <p>
          The examples on this page come from one app, an online shop built with Trax. Its customers can send an order
          back, as long as they say why. This is one of the scenarios for that, and each column shows what Trax gives one
          person on the team from those five lines. Open a column to see it.
        </p>
      }
      links={[{ href: "/docs/statemachine/write-machines-as-features", label: "Write the rules as scenarios" }]}
    >
      <OneScenario />
    </DemoSection>
  );
}
