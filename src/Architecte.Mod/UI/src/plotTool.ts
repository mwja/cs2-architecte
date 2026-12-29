// Architecte plots (lot-first Platter route): size picker + plot editor state and triggers.
// C# side: src/Architecte.Mod/Systems/Plots/PlotUISystem.cs.
import { bindValue, trigger } from "cs2/api";
import mod from "mod.json";

const G = mod.id;

export enum PlotFlow {
  Closed = 0,
  /** The size picker is open. */
  Picking = 1,
  /** A size was picked; its plot type is being created. */
  Preparing = 2,
  /** The vanilla placement tool is placing plots. */
  Placing = 3,
}

export interface PlotToolDto {
  Flow: number;
  Width: number;
  Depth: number;
  LastWidth: number;
  LastDepth: number;
  MaxWidth: number;
  MaxDepth: number;
  Placed: number;
  Editing: boolean;
  EditWidth: number;
  EditDepth: number;
  Building: boolean;
  BuildingName: string;
  MessageKey: string;
  MessageDetail: string;
  MessageSeq: number;
}

export const EMPTY_PLOT_TOOL: PlotToolDto = {
  Flow: PlotFlow.Closed,
  Width: 0,
  Depth: 0,
  LastWidth: 4,
  LastDepth: 4,
  MaxWidth: 16,
  MaxDepth: 12,
  Placed: 0,
  Editing: false,
  EditWidth: 0,
  EditDepth: 0,
  Building: false,
  BuildingName: "",
  MessageKey: "",
  MessageDetail: "",
  MessageSeq: 0,
};

export const plotTool$ = bindValue<PlotToolDto>(G, "PlotTool", EMPTY_PLOT_TOOL);
/** Picks a size: the vanilla placement tool then places plots of it. */
export const plotPick = (w: number, d: number) => trigger(G, "PlotPick", w * 100 + d);
export const plotClosePicker = () => trigger(G, "PlotClosePicker");
/** Placing → back to the size picker. */
export const plotChangeSize = () => trigger(G, "PlotChangeSize");
/** Builds the panel's draft on the plot being edited. Flush the draft first. */
export const plotBuild = () => trigger(G, "PlotBuild");
/** Builds a library design of the same size on the plot being edited. */
export const plotBuildDesign = (id: string) => trigger(G, "PlotBuildDesign", id);
export const plotStopEditing = () => trigger(G, "PlotStopEditing");
