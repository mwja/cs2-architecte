import { ModRegistrar } from "cs2/modding";
import mod from "mod.json";
import { setRegistry } from "vanilla";
import { ModButton } from "components/ModButton";
import { ArchitectePanelHost } from "components/ArchitectePanel";

const register: ModRegistrar = (moduleRegistry) => {
  setRegistry(moduleRegistry);
  moduleRegistry.append("GameTopLeft", ModButton);
  moduleRegistry.append("Game", ArchitectePanelHost);
  console.log(`${mod.id} UI module registered`);
};

export default register;
