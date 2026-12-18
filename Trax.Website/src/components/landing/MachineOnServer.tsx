import DemoSection from "./DemoSection";
import OrderReplay from "./OrderReplay";

// The shop's checkout, replayed from recorded runs: the laptop goes through the checkout, the server holds the
// CheckoutMachine and runs the PlaceOrder workflow, and the laptop and the phone are both told each move.
export default function MachineOnServer() {
  return (
    <DemoSection
      id="on-the-server"
      title="Every move is checked on the server"
      intro={
        <p>
          In the online shop, each checkout lives on the server, not in the browser. Every move, from filling the cart
          to placing the order, is checked against the shop&apos;s rules and the customer before anything is saved, so
          a page cannot skip a step or decide the outcome itself. Placing the order starts a workflow on the server:
          price the cart, check for fraud, reserve the stock, take the payment, confirm. The laptop and the phone both
          see each change as it happens.
        </p>
      }
      links={[
        { href: "/docs/statemachine/authoring", label: "How a machine is written" },
        { href: "/docs/statemachine#three-engines-one-behavior", label: "What travels and what does not" },
      ]}
      source={{
        root: "book",
        folder: "Shopfront",
        files: [
          { path: "Shopfront.Core/Machines/Checkout/CheckoutMachine.cs", label: "the checkout: its states, moves and timer" },
          { path: "Shopfront.Core/Trains/PlaceOrder/PlaceOrderTrain.cs", label: "the steps placing an order runs" },
          { path: "Shopfront.Hub/Program.cs", label: "the server: machines, step events and pushes" },
          { path: "web/src/Checkout.tsx", label: "the storefront's checkout page" },
        ],
        docs: "/docs/book/checkout-is-a-state-machine",
        run: [
          "cd book/Shopfront",
          "# start Postgres and RabbitMQ as README.md shows, then",
          "dotnet run --project Shopfront.Hub --urls http://localhost:5080",
          "dotnet run --project Shopfront.Worker --urls http://localhost:5081 --environment Development",
          "cd web && npm install && npm run dev",
        ],
      }}
    >
      <OrderReplay />
    </DemoSection>
  );
}
