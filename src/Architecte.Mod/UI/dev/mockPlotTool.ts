// Fake plot backend for the harness (C#: Systems/Plots/PlotUISystem.cs).
// Open build-harness/index.html#plot=<state>[&tab=new|place|library], state one of: picking | placing | place | editing
import { mockOnTrigger, mockSet } from "./mocks/api";
import mod from "../mod.json";
import { EMPTY_PLOT_TOOL, PlotFlow, PlotToolDto } from "../src/plotTool";
import { libraryName } from "./mockBackend";

const G = mod.id;
let state: PlotToolDto = EMPTY_PLOT_TOOL;
const publish = (s: Partial<PlotToolDto>) => mockSet(G, "PlotTool", (state = { ...state, ...s }));

export function startMockPlotTool() {
  const want = /plot=(\w+)/.exec(location.hash)?.[1] ?? "";
  publish({});
  if (want === "picking") publish({ Flow: PlotFlow.Picking });
  if (want === "placing") publish({ Flow: PlotFlow.Placing, Width: 4, Depth: 3 });
  if (want === "place") publish({ Flow: PlotFlow.Placing, Width: 6, Depth: 4, PlaceId: "demo_podium", PlaceName: libraryName("demo_podium") });
  if (want === "editing") publish({ Editing: true, EditWidth: 6, EditDepth: 4 });
  mockOnTrigger(G, "PlotOpenPicker", () => { mockSet(G, "PanelOpen", false); publish({ Flow: PlotFlow.Picking, PlaceId: "", PlaceName: "" }); });
  mockOnTrigger(G, "PlotPlaceDesign", (id: string) => { mockSet(G, "PanelOpen", false); publish({ Flow: PlotFlow.Placing, Width: 6, Depth: 4, PlaceId: id, PlaceName: libraryName(id) }); });
  mockOnTrigger(G, "PlotPick", (code: number) => publish({ Flow: PlotFlow.Placing, Width: Math.floor(code / 100), Depth: code % 100, LastWidth: Math.floor(code / 100), LastDepth: code % 100 }));
  mockOnTrigger(G, "PlotClosePicker", () => publish({ Flow: PlotFlow.Closed, PlaceId: "", PlaceName: "" }));
  mockOnTrigger(G, "PlotChangeSize", () => publish({ Flow: PlotFlow.Picking, PlaceId: "", PlaceName: "" }));
  mockOnTrigger(G, "PlotStopEditing", () => { publish({ Editing: false }); mockSet(G, "PanelOpen", false); });
}
