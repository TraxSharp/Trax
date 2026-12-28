import DemoSection from "./DemoSection";
import RefundReplay from "./RefundReplay";

// The shop's refund, replayed from one recorded run: it asks two questions and times out while refunding, the retry
// replays both answers instead of asking again and fails to send the email, and the last retry starts from the
// checkpoint.
export default function Decisions() {
  return (
    <DemoSection
      title="A workflow can choose its path at run time"
      intro={
        <p>
          When the shop accepts a return, a refund workflow asks two questions: did the order go wrong or did the
          customer change their mind, and can the refund be paid without a person checking it. The workflow lists the
          paths and the answers only pick one of them. Each answer is saved, so a retry after a failure takes the same
          path without asking again, and a checkpoint keeps the retry from refunding twice.
        </p>
      }
      links={[
        { href: "/docs/core/decisions", label: "How a workflow asks a question" },
        { href: "/docs/effect/decisions", label: "How answers are recorded and replayed" },
        { href: "/docs/core/semantic-control-flow", label: "Decisions written in features" },
      ]}
      source={{
        root: "book",
        folder: "Shopfront",
        files: [
          { path: "Shopfront.Core/Trains/RefundReturn/RefundReturnTrain.cs", label: "the refund: two questions and a checkpoint" },
          { path: "Shopfront.Core/Trains/RefundReturn/Models/WhatWentWrong.cs", label: "the first question" },
          { path: "Shopfront.Core/Trains/RefundReturn/Models/RefundWithoutACheck.cs", label: "the second question" },
          { path: "Shopfront.Core/Returns/ReturnReader.cs", label: "the stand-in that answers them" },
          { path: "Shopfront.Core/Trains/ReturnOrder/Junctions/ScheduleRefundJunction.cs", label: "an accepted return schedules the refund, with retries" },
        ],
        docs: "/docs/book/refunding-a-return",
        run: [
          "cd book/Shopfront",
          "# start Postgres and RabbitMQ as README.md shows, then",
          "dotnet run --project Shopfront.Hub --urls http://localhost:5080",
          "dotnet run --project Shopfront.Worker --urls http://localhost:5081 --environment Development",
          "cd web && npm install && npm run dev",
        ],
      }}
    >
      <RefundReplay />
    </DemoSection>
  );
}
