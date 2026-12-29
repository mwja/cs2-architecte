import { ModRegistrar } from "cs2/modding";
import mod from "mod.json";
import { setRegistry } from "vanilla";
import { ModButton } from "components/ModButton";
import { ArchitectePanelHost } from "components/ArchitectePanel";
import { addArchitecteInfoSection, SELECTED_INFO_SECTIONS } from "components/InfoSection";
import { addPlotInfoSection } from "components/PlotInfoSection";
import { PlotPickerHost } from "components/PlotPicker";
// Toolbar shortcut tile icon (C#: Prefabs/ArchitecteShortcutPrefab.cs, coui://ui-mods/images/Architecte_Shortcut.svg):
// imported only so webpack emits it.
import "images/Shortcut.svg";

const register: ModRegistrar = (moduleRegistry) => {
  setRegistry(moduleRegistry);
  moduleRegistry.append("GameTopLeft", ModButton);
  moduleRegistry.append("Game", ArchitectePanelHost);
  // Plot size picker (Zones menu → Architecte) and the placing card; error-bounded inside.
  moduleRegistry.append("Game", PlotPickerHost);
  // "Architecte" section (name + Edit design) in the selected-info panel of our buildings.
  try {
    moduleRegistry.extend(SELECTED_INFO_SECTIONS, "selectedInfoSectionComponents", addArchitecteInfoSection as any);
  } catch (e) {
    console.warn(`${mod.id}: selected-info section not added`, e);
  }
  // "Architecte plot" section (size + Design this plot) for placed plots.
  try {
    moduleRegistry.extend(SELECTED_INFO_SECTIONS, "selectedInfoSectionComponents", addPlotInfoSection as any);
  } catch (e) {
    console.warn(`${mod.id}: plot info section not added`, e);
  }
  console.log(`${mod.id} UI module registered`);
};

export default register;
