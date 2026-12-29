// Fake lot tool backend for the harness (C#: Systems/Placement/BuildInCityUISystem.cs + BuildInCityToolSystem.cs).
// Open build-harness/index.html#build=<state>[&tab=new|place|library], state one of:
//   off | picking | dragging | replace | red | shallow | editing | building | built | place | placing
import { mockOnTrigger, mockSet } from "./mocks/api";
import mod from "../mod.json";
import { BuildMode, BuildPhase, BuildToolDto, EMPTY_BUILD_TOOL, LotStatus } from "../src/buildTool";
import { presetDraftForLot, libraryName } from "./mockBackend";

const G = mod.id;

let state: BuildToolDto = EMPTY_BUILD_TOOL;
let seq = 0;
const publish = (s: BuildToolDto) => mockSet(G, "BuildTool", (state = s));
const msg = (key: string, detail = ""): Partial<BuildToolDto> => ({ MessageKey: key, MessageDetail: detail, MessageSeq: ++seq });

const hover = (status: LotStatus, extra: Partial<BuildToolDto> = {}): BuildToolDto => ({
  ...state,
  Phase: BuildPhase.Picking,
  Mode: BuildMode.New,
  HasLot: true,
  Width: 3,
  Depth: state.LotDepth,
  Available: 6,
  Status: status,
  Replace: status === LotStatus.Replace ? 1 : 0,
  Zone: -1,
  Density: -1,
  ZoneName: "",
  ...extra,
});

const lock = () => {
  presetDraftForLot(3, state.LotDepth);
  publish({ ...hover(LotStatus.Ok), Phase: BuildPhase.Editing });
};

export function startMockBuildTool() {
  const mode = /build=(\w+)/.exec(location.hash)?.[1];
  state = { ...EMPTY_BUILD_TOOL };
  if (mode === "picking") publish(hover(LotStatus.Ok));
  else if (mode === "dragging") publish(hover(LotStatus.Ok, { Width: 5, Depth: 6, LotDepth: 6, Dragging: true }));
  else if (mode === "replace") publish(hover(LotStatus.Replace, { Zone: 0, Density: 1, ZoneName: "EU Residential Medium" }));
  else if (mode === "red") publish(hover(LotStatus.Blocked));
  else if (mode === "shallow") publish(hover(LotStatus.TooShallow, { Available: 3 }));
  else if (mode === "editing") lock();
  else if (mode === "building") {
    lock();
    publish({ ...state, Phase: BuildPhase.Building, BuildingName: "Building 3" });
  } else if (mode === "built") publish({ ...hover(LotStatus.None), HasLot: false, ...msg("Build.Msg.Built", "Building 3") });
  else if (mode === "place") publish({ ...EMPTY_BUILD_TOOL });
  else if (mode === "placing")
    publish({
      ...hover(LotStatus.Ok, { Width: 6, Depth: 4 }),
      Mode: BuildMode.Place,
      PlaceId: "demo_terrace",
      PlaceName: "Terrace flats",
      PlaceWidth: 6,
      PlaceDepth: 4,
      PlaceThumb: (window as any).ARCH_THUMB,
      ...msg("Build.Msg.Placing", "Terrace flats"),
    });
  else publish({ ...EMPTY_BUILD_TOOL });

  mockOnTrigger(G, "StartNewBuilding", () => {
    if (state.Phase === BuildPhase.Off || state.Mode !== BuildMode.New) publish(hover(LotStatus.Ok, { MessageKey: "" }));
  });
  mockOnTrigger(G, "StartPlace", (id: string) =>
    publish({
      ...hover(LotStatus.Ok),
      Mode: BuildMode.Place,
      PlaceId: id,
      PlaceName: libraryName(id),
      PlaceWidth: 6,
      PlaceDepth: 4,
      Width: 6,
      Depth: 4,
      PlaceThumb: (window as any).ARCH_THUMB,
    })
  );
  mockOnTrigger(G, "StopBuildTool", () => publish({ ...state, Phase: BuildPhase.Off, HasLot: false }));
  mockOnTrigger(G, "BuildBack", () => publish(hover(LotStatus.Ok)));
  mockOnTrigger(G, "SetLotDepth", (d: number) => publish({ ...state, LotDepth: d, Depth: state.Mode === BuildMode.New ? d : state.Depth }));
  mockOnTrigger(G, "BuildDraft", () => {
    publish({ ...state, Phase: BuildPhase.Building, BuildingName: "Building 3" });
    window.setTimeout(() => publish({ ...hover(LotStatus.None), HasLot: false, ...msg("Build.Msg.Built", "Building 3") }), 1200);
  });
  // Harness only: click in the "city" (the backdrop) to lock the hovered lot.
  (window as any).archLock = lock;
}
