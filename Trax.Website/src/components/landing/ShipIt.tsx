import DemoSection from "./DemoSection";
import ShipItTabs from "./ShipItTabs";

// Deploying with trax, in two tabs (ShipItTabs): one release of the DistributedWorkers sample while people use it, and
// who can reach whom once it runs, both read off recorded deploys.
export default function ShipIt() {
  return (
    <DemoSection
      title="Release while people are using the app"
      intro={
        <p>
          In the DistributedWorkers sample, a short <code className="font-mono text-[0.9em]">trax.deploy.json</code> says where
          the services run, and <code className="font-mono text-[0.9em]">trax deploy</code> writes the rest from what the code
          reports it needs. This is one release on Kubernetes, recorded: the deploy waits for a running job, starts the new
          version beside the old one, and sends it requests only once it is ready. A version that never gets ready is rolled back.
        </p>
      }
      links={[
        { href: "/docs/reference/deploy-a-trax-app", label: "Deploy a Trax app" },
        { href: "/docs/reference/deployment-topologies", label: "The shapes an app can take" },
      ]}
      source={{
        folder: "DistributedWorkers",
        files: [
          { path: "trax.deploy.json", label: "the one file you write" },
          { path: "Trax.Samples.EnergyHub.Hub/Program.cs", label: "the hub, which reports what it needs" },
          { path: "README.md", label: "each environment, and what trax deploy prints" },
        ],
        docs: "/docs/reference/deploy-a-trax-app",
        run: ["cd samples/DistributedWorkers", "trax deploy --env cluster   # after the secret its README makes"],
      }}
    >
      <ShipItTabs />
    </DemoSection>
  );
}
