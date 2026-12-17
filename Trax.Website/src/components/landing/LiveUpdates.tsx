import DemoSection from "./DemoSection";
import LiveReplay from "./LiveReplay";

// One checkout in the shop followed on the customer's laptop and phone, and another customer asking for it by its id
// and getting nothing, recorded from the shop.
export default function LiveUpdates() {
  return (
    <DemoSection
      id="live-updates"
      title="Changes reach the people allowed to see them"
      intro={
        <p>
          A customer checks out on her laptop with the same checkout open on her phone. Each change she makes is pushed
          to both screens as it happens. Another signed-in customer who has the checkout&apos;s id asks to follow it and
          to read it. The shop answers him as if there were no such checkout, because it is not his.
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
