// Dev harness: renders the panel in a normal browser against mocked cs2/* modules and a fake backend.
// Build with `npm run harness`, then open build-harness/index.html#build=<state>&tab=<tab> (see mockBuildTool.ts).
// Not shipped.
import { createRoot } from "react-dom/client";
import type { ModuleRegistry } from "cs2/modding";
import register from "../src/index";
import { setInitialTab } from "../src/components/ArchitectePanel";
import { startMockBackend } from "./mockBackend";
import { startMockBuildTool } from "./mockBuildTool";
import { vanillaModules } from "./mocks/vanillaModules";

const appended: { target: string; component: any }[] = [];
const extended: any[] = [];
const registry = {
  registry: vanillaModules,
  append: (target: string, component: any) => appended.push({ target, component }),
  extend: (_path: string, _name: string, ext: any) => extended.push(ext(() => null)),
} as unknown as ModuleRegistry;

startMockBackend();
startMockBuildTool();
const tab = /tab=(\w+)/.exec(location.hash)?.[1];
if (tab) setInitialTab(tab);
register(registry);

const App = () => (
  <div style={{ position: "relative", width: "100vw", height: "100vh", background: "#556", fontFamily: "sans-serif", fontSize: 14 }}>
    {appended.map(({ target, component: C }, i) => (
      <div key={i} data-target={target}>
        <C />
      </div>
    ))}
    <div style={{ position: "absolute", bottom: 20, left: "55%", width: 330, display: "flex", flexDirection: "column" }}>
      {extended.map((C, i) => (
        <C key={i} />
      ))}
    </div>
  </div>
);

createRoot(document.getElementById("root")!).render(<App />);
