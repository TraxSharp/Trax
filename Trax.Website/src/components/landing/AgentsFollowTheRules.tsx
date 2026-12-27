import AgentReplay from "./AgentReplay";
import DemoSection from "./DemoSection";
import data from "@/data/agent-recordings.json";
import type { AgentRecordings } from "@/lib/agent-replay";

// Recorded from the shop by Trax.Samples' book/ShopfrontRecordings (trax-test book-recordings), which prints this file
// and fails until it matches. Re-record when the returns lexicon or the storefront's documents change.
const recordings = data as unknown as AgentRecordings;

// The shop's support agent, replayed from one recorded run: it fills in and sends a customer's return, which the shop's
// rules let it do, and is refused accepting it, which only staff may.
export default function AgentsFollowTheRules() {
  return (
    <DemoSection
      id="agents"
      title="AI agents follow the same rules"
      intro={
        <p>
          The shop has a support agent that turns customers&apos; emails into returns. Trax treats it like any other
          caller: it signs in with a role, and the shop&apos;s rules say which moves that role may make. Here it fills
          in and sends a customer&apos;s return, then tries to accept it, which only staff may do. The server refuses
          and records the attempt, while the customer and staff see the return where it really is.
        </p>
      }
      links={[{ href: "/docs/book/a-support-agent", label: "Build the support agent" }]}
      source={{
        root: "book",
        folder: "Shopfront",
        files: [
          { path: "features/returns.lexicon", label: "who may move a return: support may fill it in and send it" },
          { path: "features/support.feature", label: "what the agent may and may not do, as scenarios" },
          { path: "Shopfront.Core/Auth/Roles.cs", label: "the agent's role" },
          { path: "tests/Shopfront.Tests/Agent/SupportAgent.cs", label: "the agent, on the generated client" },
        ],
        docs: "/docs/book/a-support-agent",
        run: [
          "cd book/Shopfront",
          "# start Postgres and RabbitMQ as README.md shows, then",
          "dotnet test --filter SupportAgentTests",
        ],
      }}
    >
      <AgentReplay recordings={recordings} />
    </DemoSection>
  );
}
