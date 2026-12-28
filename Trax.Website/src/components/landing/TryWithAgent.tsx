import AgentPrompt from "./AgentPrompt";

// The prompt that builds a small game with Trax through an AI coding assistant, kept near the end of the page: it is
// for a reader who already knows what Trax is and wants to try it.
export default function TryWithAgent() {
  return (
    <section className="border-b border-border py-24">
      <div className="mx-auto grid max-w-7xl gap-10 px-4 sm:px-8 lg:grid-cols-[minmax(0,1fr)_minmax(0,1.2fr)]">
        <div>
          <h2 className="text-2xl font-semibold text-text-primary">Try it with an AI coding assistant</h2>
          <p className="mt-3 text-text-secondary">
            Paste this into an AI coding assistant that can run commands. It builds a game of
            Battleship the way the shop is built: the rules as scenarios, the server and the page from them. It reads the
            docs as it goes.
          </p>
        </div>
        <AgentPrompt />
      </div>
    </section>
  );
}
