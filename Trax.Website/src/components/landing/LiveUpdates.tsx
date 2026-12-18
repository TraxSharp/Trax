import DemoSection from "./DemoSection";
import LiveReplay from "./LiveReplay";

// One checkout in the shop, in the ChatService demo's shape: Ada's laptop, her phone, and Bo, another customer, who
// asks for her checkout by its id and gets nothing. Recorded from the shop, played a move at a time.
export default function LiveUpdates() {
  return (
    <DemoSection
      id="live-updates"
      title="Changes reach the people allowed to see them"
      intro={
        <p>
          Ada checks out on her laptop with the same checkout open on her phone. Each change she makes is pushed to both
          screens as it happens. Bo, another customer, has the checkout&apos;s id and asks to follow it and to read it.
          The shop answers him as if there were no such checkout, because it is not his.
        </p>
      }
      links={[
        { href: "/docs/book/the-machine-places-the-order", label: "The checkout, step by step" },
        { href: "/docs/security/authorization-rules", label: "Authorization rules" },
      ]}
      source={{
        root: "book",
        folder: "Shopfront",
        files: [
          { path: "Shopfront.Core/Machines/Checkout/CheckoutMachine.cs", label: "the checkout, owned by the customer who starts it" },
          { path: "Shopfront.Hub/Program.cs", label: "the hub that serves it and pushes each change" },
        ],
        docs: "/docs/book/the-machine-places-the-order",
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
