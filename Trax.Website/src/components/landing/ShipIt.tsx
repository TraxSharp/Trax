import DemoSection from "./DemoSection";
import ShipItTabs from "./ShipItTabs";

// Deploying with trax, in two tabs (ShipItTabs): one release of the shop while people use it, and who can reach whom
// once it runs, both read off recordings.
export default function ShipIt() {
  return (
    <DemoSection
      title="Release while people are using the app"
      intro={
        <p>
          The shop&apos;s <code className="font-mono text-[0.9em]">trax.deploy.json</code> says where its hub and worker run, and{" "}
          <code className="font-mono text-[0.9em]">trax deploy</code> writes the rest from what the code reports it needs. A release drains
          first: no host starts new work, and it waits for what is already running to finish. Then the new version starts beside the old one,
          gets requests once it is ready, and the drain ends. The normal release below is that sequence run on the shop in Trax&apos;s test
          runner, not on a cluster. The broken one is a recorded trax deploy of another sample on Kubernetes, rolled back when the new version
          never gets ready.
        </p>
      }
      links={[
        { href: "/docs/reference/deploy-a-trax-app", label: "Deploy a Trax app" },
        { href: "/docs/reference/deployment-topologies", label: "The shapes an app can take" },
      ]}
      source={{
        root: "book",
        folder: "Shopfront",
        files: [
          { path: "trax.deploy.json", label: "the one file you write" },
          { path: "Shopfront.Hub/Program.cs", label: "the hub, which reports what it needs, and migrates, drains and resumes" },
        ],
        docs: "/docs/reference/deploy-a-trax-app",
        run: ["cd book/Shopfront", "trax deploy --env cluster   # on a Kubernetes cluster you can reach"],
      }}
    >
      <ShipItTabs />
    </DemoSection>
  );
}
