// Dev harness: renders the panel in a normal browser against mocked cs2/* modules and a fake backend.
// Build with `npm run harness`, then open build-harness/index.html. Not shipped.
import { createRoot } from "react-dom/client";
import type { ModuleRegistry } from "cs2/modding";
import register from "../src/index";
import { startMockBackend } from "./mockBackend";
import { startMockBuildTool } from "./mockBuildTool";

const appended: { target: string; component: any }[] = [];
const registry = {
  registry: new Map(),
  append: (target: string, component: any) => appended.push({ target, component }),
} as unknown as ModuleRegistry;

startMockBackend();
startMockBuildTool();
register(registry);

const App = () => (
  <div style={{ position: "relative", width: "100vw", height: "100vh", background: "#556", fontFamily: "sans-serif", fontSize: 14 }}>
    {appended.map(({ target, component: C }, i) => (
      <div key={i} data-target={target}>
        <C />
      </div>
    ))}
  </div>
);

createRoot(document.getElementById("root")!).render(<App />);
