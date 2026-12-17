import DemoSection from "./DemoSection";
import FraudReplay from "./FraudReplay";

// The shop's fraud check on three first orders, recorded from real checkouts: the live rule decides, and a
// stricter candidate rule is asked beside it and recorded, without changing any order.
export default function FraudCheck() {
  return (
    <DemoSection
      id="fraud-check"
      title="A new rule can run beside the live one"
      intro={
        <p>
          When an order is placed, the shop checks it for fraud. The live rule holds a new customer&apos;s first order of
          $100 or more. The shop is weighing a stricter rule, from $60, so the order workflow asks that one too, beside
          the live one, and stores both answers with the run. Only the live rule decides what happens to the order. The
          stored answers show what the stricter rule would have done, before anyone switches to it.
        </p>
      }
      links={[
        { href: "/docs/core/try-a-decider-in-shadow", label: "Try a rule beside the live one" },
        { href: "/docs/book/does-this-order-look-like-fraud", label: "The fraud check, step by step" },
      ]}
      source={{
        root: "book",
        folder: "Shopfront",
        files: [
          { path: "Shopfront.Core/Fraud/FraudRules.cs", label: "the live rule" },
          { path: "Shopfront.Core/Fraud/StricterFraudRules.cs", label: "the stricter rule, asked beside it" },
          { path: "Shopfront.Core/Trains/PlaceOrder/PlaceOrderTrain.cs", label: "where the order is checked, and what each answer does" },
        ],
        docs: "/docs/book/does-this-order-look-like-fraud",
        run: [
          "cd book/Shopfront",
          "# start Postgres and RabbitMQ as README.md shows, then",
          "dotnet run --project Shopfront.Hub --urls http://localhost:5080",
          "dotnet run --project Shopfront.Worker --urls http://localhost:5081 --environment Development",
        ],
      }}
    >
      <FraudReplay />
    </DemoSection>
  );
}
