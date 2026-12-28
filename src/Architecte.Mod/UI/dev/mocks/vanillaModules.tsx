// Harness stand-ins for the vanilla tool-options pieces the UI looks up in the module registry, so the
// tool-options box can be screenshotted. In game the real modules are used.
import { PropsWithChildren, ReactNode } from "react";

const Section = ({ title, children }: PropsWithChildren<{ title?: ReactNode }>) => (
  <div style={{ display: "flex", alignItems: "center", padding: "4px 8px", color: "white", fontSize: 13 }}>
    <div style={{ width: 110, textTransform: "uppercase", opacity: 0.75, fontSize: 11 }}>{title}</div>
    <div style={{ display: "flex", alignItems: "center" }}>{children}</div>
  </div>
);
const ToolButton = ({ src, disabled, onSelect }: { src?: string; disabled?: boolean; onSelect?: () => void }) => (
  <button
    disabled={disabled}
    onClick={onSelect}
    style={{ width: 32, height: 32, margin: "0 2px", background: "rgba(255,255,255,0.15)", border: "none", color: "white", borderRadius: 3 }}
  >
    {src?.includes("Left") ? "◀" : src?.includes("Right") ? "▶" : "↻"}
  </button>
);

export const vanillaModules = new Map<string, any>([
  ["game-ui/game/components/tool-options/mouse-tool-options/mouse-tool-options.tsx", { Section }],
  ["game-ui/game/components/tool-options/tool-button/tool-button.tsx", { ToolButton }],
  ["game-ui/game/components/tool-options/tool-options-panel.module.scss", { classes: { toolOptionsPanel: "harnessToolOptions" } }],
  ["game-ui/game/components/tool-options/mouse-tool-options/mouse-tool-options.module.scss", { classes: { numberField: "harnessNumber" } }],
]);
