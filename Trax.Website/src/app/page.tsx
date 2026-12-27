import Hero from "@/components/landing/Hero";
import OneScenarioSection from "@/components/landing/OneScenarioSection";
import ForYourTeam from "@/components/landing/ForYourTeam";
import LessCode from "@/components/landing/LessCode";
import MachineOnServer from "@/components/landing/MachineOnServer";
import LiveUpdates from "@/components/landing/LiveUpdates";
import Decisions from "@/components/landing/Decisions";
import AgentsFollowTheRules from "@/components/landing/AgentsFollowTheRules";
import ShipIt from "@/components/landing/ShipIt";
import TryWithAgent from "@/components/landing/TryWithAgent";
import PackageList from "@/components/landing/PackageList";

// One app all the way down, the online shop, so a reader builds one picture: the hero says what Trax built for its
// returns, the map shows what each person gets from one of their scenarios, the walk shows what each phrase becomes,
// then what it saves, the checkout on the server, a refund that picks its path and recovers after a crash, live updates, agents,
// and releasing.
// The prompt to try it comes last, for a reader who already knows what Trax is.
export default function Home() {
  return (
    <main>
      <Hero />
      <OneScenarioSection />
      <ForYourTeam />
      <LessCode />
      <MachineOnServer />
      <Decisions />
      <LiveUpdates />
      <AgentsFollowTheRules />
      <ShipIt />
      <TryWithAgent />
      <PackageList />
    </main>
  );
}
