// Fake "Build in city" backend for the harness (C#: Systems/Placement/BuildInCityUISystem.cs).
// Open build-harness/index.html#build=picking | choosing | replace | red | none to start in that state.
import { mockOnTrigger, mockSet } from "./mocks/api";
import mod from "../mod.json";
import { BuildCandidateDto, BuildPhase, BuildToolDto, EMPTY_BUILD_TOOL, LotFit, LotStatus } from "../src/buildTool";

const G = mod.id;

// Tiny inline card image (three massing boxes) so screenshots don't show broken images.
const THUMB =
  "data:image/svg+xml;utf8," +
  encodeURIComponent(
    `<svg xmlns='http://www.w3.org/2000/svg' width='240' height='96'><rect width='240' height='96' fill='#2b3a4f'/><rect y='84' width='240' height='12' fill='#55606e'/>` +
      `<rect x='20' y='50' width='50' height='34' fill='#c9b79c'/><rect x='95' y='34' width='50' height='50' fill='#b89f80'/><rect x='170' y='14' width='50' height='70' fill='#a98d6c'/></svg>`
  );

const candidates: BuildCandidateDto[] = [
  { Id: "demo_terrace", Name: "Terrace flats", Width: 3, Depth: 4, StyleId: "metro-terrace", Thumb: THUMB, Height: 18, Fit: LotFit.Fits, GrowsNaturally: false },
  { Id: "demo_brick", Name: "Brick walk-up", Width: 3, Depth: 3, StyleId: "vanilla", Thumb: THUMB, Height: 14, Fit: LotFit.Fits, GrowsNaturally: true },
  { Id: "demo_deep", Name: "Courtyard block", Width: 3, Depth: 6, StyleId: "metro-podium", Thumb: "", Height: 22, Fit: LotFit.TooShallow, GrowsNaturally: false },
];

const lot = (status: LotStatus, replace = 0): BuildToolDto => ({
  ...EMPTY_BUILD_TOOL,
  Phase: BuildPhase.Picking,
  HasLot: true,
  Width: 3,
  Depth: 4,
  Status: status,
  Replace: replace,
  Zone: status === LotStatus.NotZoned ? -1 : 0,
  Density: 1,
  ZoneName: "EU_Residential_Medium",
});

let state: BuildToolDto = EMPTY_BUILD_TOOL;
const publish = (s: BuildToolDto) => mockSet(G, "BuildTool", (state = s));

export function startMockBuildTool() {
  const mode = /build=(\w+)/.exec(location.hash)?.[1];
  if (mode === "none") publish({ ...EMPTY_BUILD_TOOL, Phase: BuildPhase.Picking });
  else if (mode === "picking") publish(lot(LotStatus.Ok));
  else if (mode === "replace") publish(lot(LotStatus.Replace, 1));
  else if (mode === "red") publish({ ...lot(LotStatus.NotZoned), MessageKey: "Build.Msg.CantBuild", MessageDetail: "NotZoned" });
  else if (mode === "choosing") publish({ ...lot(LotStatus.Ok), Phase: BuildPhase.Choosing, Candidates: candidates });
  else if (mode === "nofit") publish({ ...lot(LotStatus.Ok), Phase: BuildPhase.Choosing, Width: 5, Candidates: [] });
  else publish(EMPTY_BUILD_TOOL);

  mockOnTrigger(G, "StartBuildTool", () => publish(lot(LotStatus.Ok)));
  mockOnTrigger(G, "StopBuildTool", () => publish(EMPTY_BUILD_TOOL));
  mockOnTrigger(G, "BuildBack", () => publish({ ...state, Phase: BuildPhase.Picking, Candidates: [] }));
  mockOnTrigger(G, "BuildDesign", (id: string) =>
    publish({ ...EMPTY_BUILD_TOOL, Phase: BuildPhase.Picking, MessageKey: "Build.Msg.Built", MessageDetail: candidates.find((c) => c.Id === id)?.Name ?? id })
  );
  mockOnTrigger(G, "NewDesignForLot", () => publish(EMPTY_BUILD_TOOL));
}
