import DemoSection from "./DemoSection";
import LiveReplay from "./LiveReplay";

// One checkout in the shop, in the ChatService demo's shape: Ada's laptop, her phone, and Grace, another customer, who
// asks for that checkout by its id and gets nothing. Recorded from the shop, played a move at a time.
export default function LiveUpdates() {
  return (
    <DemoSection
      id="live-updates"
      title="Changes reach the people allowed to see them"
      intro={
        <p>
          Ada checks out on her laptop with the same checkout open on her phone. Each change she makes is pushed to both
          screens as it happens. Grace, another customer, has the checkout&apos;s id and asks to follow it and to read it.
          The shop answers Grace as if there were no such checkout, because it is not Grace&apos;s.
        </p>
      }
      links={[
        { href: "/docs/book/checkout-is-a-state-machine/check-out#follow-it-from-a-second-device", label: "Follow it from a second device" },
        { href: "/docs/book/staff-decide-returns", label: "Live views, pushed to each reader" },
      ]}
      source={{
        root: "book",
        folder: "Shopfront",
        files: [
          { path: "Shopfront.Core/Machines/Checkout/CheckoutMachine.cs", label: "the checkout, owned by the customer who starts it" },
          { path: "Shopfront.Hub/Program.cs", label: "the hub that serves it and pushes each change" },
        ],
        docs: "/docs/book/checkout-is-a-state-machine",
        run: [
          "cd book/Shopfront",
          "# start Postgres and RabbitMQ as README.md shows, then",
          "dotnet run --project Shopfront.Hub --urls http://localhost:5080",
        ],
      }}
    >
      <LiveReplay />
    </DemoSection>
  );
}
