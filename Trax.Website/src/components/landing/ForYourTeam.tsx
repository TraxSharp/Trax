import FeatureWalk from "./FeatureWalk";
import DemoSection from "./DemoSection";

export default function ForYourTeam() {
  return (
    <DemoSection
      id="features"
      title="Write how the app behaves in plain English"
      intro={
        <p>
          In the online shop, returning an order is written as scenarios. From them Trax derives the states a return
          goes through, the moves between them, who may make each move, and the API, and the same scenarios run as the
          tests. A developer writes only the code that does real work, here checking that the order belongs to the
          customer. Step through to see what each phrase becomes.
        </p>
      }
      links={[
        { href: "/docs/statemachine/write-machines-as-features", label: "Write machines as features" },
        { href: "/docs/reference/feature-files", label: "What each step means" },
      ]}
      source={{
        root: "book",
        folder: "Shopfront",
        files: [
          { path: "features/returns.feature", label: "the scenarios shown above, and the rest of them" },
          { path: "features/returns.lexicon", label: "the lexicon, the short glossary of what each phrase means" },
          { path: "machines/from-features/order-return.ir.json", label: "a return's states and moves, derived" },
          { path: "machines/from-features/access.txt", label: "who may do what, derived, one line each" },
          { path: "machines/from-features/glossary.json", label: "what Trax derived from the lexicon, including the screen labels" },
          { path: "Shopfront.Core/Trains/ReturnOrder/Junctions/CheckTheOrderJunction.cs", label: "the order check, the one piece of code behind the returns" },
        ],
        docs: "/docs/book/returns-are-written-as-features",
        run: [
          "cd book/Shopfront",
          "# start Postgres and RabbitMQ as README.md shows, then",
          "dotnet run --project Shopfront.Hub --urls http://localhost:5080",
          "dotnet run --project Shopfront.Worker --urls http://localhost:5081 --environment Development",
          "cd web && npm install && npm run dev",
        ],
      }}
    >
      <FeatureWalk />
    </DemoSection>
  );
}
