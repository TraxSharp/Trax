import DemoSection from "./DemoSection";
import FulfilmentReplay from "./FulfilmentReplay";

// The shop's fulfilment, recorded with its worker killed mid-pack: the hub fails the stuck run, and staff resume it
// after its checkpoint, so the label it bought is not bought again.
export default function CrashAndResume() {
  return (
    <DemoSection
      id="crash-and-resume"
      title="A crash halfway through does not repeat the work before it"
      intro={
        <p>
          Once an order is placed, a worker in the online shop fulfils it: it chooses a box and gets the courier&apos;s
          rates, buys a shipping label, and packs. Buying the label costs money, so the workflow keeps the label at a
          checkpoint once it has one. Here the worker is killed while it packs. The run is marked failed, and when
          staff resume it, it starts at packing with the label it kept, instead of buying another.
        </p>
      }
      links={[
        { href: "/docs/core/checkpoints-and-branches", label: "How checkpoints work" },
        { href: "/docs/book/checks-in-parallel-and-resuming", label: "Fulfilment, step by step" },
      ]}
      source={{
        root: "book",
        folder: "Shopfront",
        files: [
          { path: "Shopfront.Core/Trains/FulfilOrder/FulfilOrderTrain.cs", label: "fulfilment: the steps and the checkpoint" },
          { path: "Shopfront.Core/Trains/FulfilOrder/Junctions/BuyLabelJunction.cs", label: "buying the label" },
          { path: "Shopfront.Worker/Program.cs", label: "the worker that runs it" },
        ],
        docs: "/docs/book/checks-in-parallel-and-resuming",
        run: [
          "cd book/Shopfront",
          "# start Postgres and RabbitMQ as README.md shows, then",
          "dotnet run --project Shopfront.Hub --urls http://localhost:5080",
          "dotnet run --project Shopfront.Worker --urls http://localhost:5081 --environment Development",
        ],
      }}
    >
      <FulfilmentReplay />
    </DemoSection>
  );
}
