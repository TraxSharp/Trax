import Hero from "@/components/landing/Hero";
import OneScenarioSection from "@/components/landing/OneScenarioSection";
import ForYourTeam from "@/components/landing/ForYourTeam";
import LessCode from "@/components/landing/LessCode";
import MachineOnServer from "@/components/landing/MachineOnServer";
import FraudCheck from "@/components/landing/FraudCheck";
import LiveUpdates from "@/components/landing/LiveUpdates";
import CrashAndResume from "@/components/landing/CrashAndResume";
import AgentsOnTheBoard from "@/components/landing/AgentsOnTheBoard";
import ShipIt from "@/components/landing/ShipIt";
import Adopting from "@/components/landing/Adopting";
import TryWithAgent from "@/components/landing/TryWithAgent";
import PackageList from "@/components/landing/PackageList";

// One app all the way down, the online shop, so a reader builds one picture: the hero says what Trax built for its
// returns, the map shows what each person gets from one of their scenarios, the walk shows what each phrase becomes,
// then what it saves, the checkout on the server, the fraud check with a rule tried beside it, recovering after a crash, live updates, agents, and releasing,
// then what a team asks before adding it to an app it has. The prompt to try it comes last, for a reader who already knows what Trax is.
export default function Home() {
  return (
    <main>
      <Hero />
      <OneScenarioSection />
      <ForYourTeam />
      <LessCode />
      <MachineOnServer />
      <FraudCheck />
      <CrashAndResume />
      <LiveUpdates />
      <AgentsOnTheBoard />
      <ShipIt />
      <Adopting />
      <TryWithAgent />
      <PackageList />
    </main>
  );
}
