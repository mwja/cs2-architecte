// Fake C# side for the harness: same binding names and DTO shapes as ArchitecteUISystem.cs.
import { mockOnTrigger, mockSet } from "./mocks/api";
import mod from "../mod.json";
import { CellFunction, DesignSummaryDto, DraftDto, MassBoxDto, ParkingMode, PreviewDto, parkingReplacement } from "../src/domain";

const G = mod.id;

// Inline images so screenshots don't show broken images: card (three massing boxes) and the editor preview.
const svg = (w: number, h: number, body: string) =>
  "data:image/svg+xml;utf8," + encodeURIComponent(`<svg xmlns='http://www.w3.org/2000/svg' width='${w}' height='${h}'>${body}</svg>`);
export const THUMB = svg(
  240,
  96,
  `<rect width='240' height='96' fill='#2b3a4f'/><rect y='84' width='240' height='12' fill='#55606e'/>` +
    `<rect x='20' y='50' width='50' height='34' fill='#c9b79c'/><rect x='95' y='34' width='50' height='50' fill='#b89f80'/><rect x='170' y='14' width='50' height='70' fill='#a98d6c'/>`
);
(window as any).ARCH_THUMB = THUMB;
let revision = 1;
let seq = 0;
let draft: DraftDto = blank();
const library = new Map<string, DraftDto>();

function blank(): DraftDto {
  return { Revision: revision, Id: "", Name: "", Width: 2, Depth: 3, Zone: 0, Density: 1, StyleId: "vanilla", Seed: "12345", Cells: new Array(6).fill(0), GeometryLevels: [1, 3, 5], Stepped: true, ParkingMode: ParkingMode.Underground, BasementParking: -1 };
}
const status = (Key: string, IsError = false, Detail = "") => mockSet(G, "Status", { Seq: ++seq, IsError, Key, Detail });
const publishDraft = (d: DraftDto, bump: boolean) => {
  if (bump) revision++;
  draft = { ...d, Revision: revision };
  mockSet(G, "Draft", draft);
  mockSet(G, "Preview", preview(draft));
};
const publishLibrary = () =>
  mockSet(
    G,
    "Designs",
    [...library.values()].map<DesignSummaryDto>((d) => ({ Id: d.Id, Name: d.Name, Width: d.Width, Depth: d.Depth, Zone: d.Zone, Density: d.Density, StyleId: d.StyleId, Thumb: THUMB }))
  );

/** Rough massing like the core: one podium volume per row run of Building cells, a tower on the deepest run when
 * stepped (Stepped + more than 4 floors), a roof crown on top. Lot metres, z = 0 road side. */
function mockBoxes(cells: number[], d: DraftDto, floors: number): MassBoxDto[] {
  const boxes: MassBoxDto[] = [];
  const podium = d.Stepped && floors > 4 ? 3 : floors;
  for (let z = 0; z < d.Depth; z++) {
    let x = 0;
    while (x < d.Width) {
      if (cells[z * d.Width + x] !== CellFunction.Building) { x++; continue; }
      const x0 = x;
      while (x < d.Width && cells[z * d.Width + x] === CellFunction.Building) x++;
      boxes.push({ X0: x0 * 8, Z0: z * 8, X1: x * 8, Z1: (z + 1) * 8, Base: 0, Top: podium * 3.2, Floors: podium });
    }
  }
  if (podium < floors && boxes.length > 0) {
    const b = boxes[boxes.length - 1];
    const tw = Math.min(16, b.X1 - b.X0);
    boxes.push({ X0: b.X0, Z0: b.Z0, X1: b.X0 + tw, Z1: b.Z1, Base: b.Top, Top: floors * 3.2, Floors: floors - podium });
    boxes.push({ X0: b.X0 + 2, Z0: b.Z0 + 2, X1: b.X0 + tw - 2, Z1: b.Z1 - 2, Base: floors * 3.2, Top: floors * 3.2 + 2, Floors: 0 });
  }
  return boxes;
}

function preview(d: DraftDto): PreviewDto {
  const underground = d.ParkingMode === ParkingMode.Underground;
  const painted = d.Cells.map((c, i) => (underground && c === CellFunction.Parking ? parkingReplacement(d.Zone, Math.floor(i / d.Width)) : c));
  const cells = painted.map((c, i) => (c !== CellFunction.Empty ? c : Math.floor(i / d.Width) === 0 ? CellFunction.Walkway : CellFunction.Building));
  const built = cells.filter((c) => c === CellFunction.Building).length;
  const warnings = built === 0 ? ["Lot has no building cells."] : [];
  const Levels = [1, 2, 3, 4, 5].map((L) => {
    const floors = (d.Density + 1) * 2 + L;
    return { Level: L, HeightMeters: floors * 3.2, Floors: floors, Households: d.Zone === 0 ? built * floors * 2 : 0, Jobs: d.Zone === 0 ? 0 : built * floors * 3, Triangles: 800 + built * floors * 40, BasementParking: 0, Boxes: mockBoxes(cells, d, floors) };
  });
  // Same rule as the core SiteLanes planner (simplified): 2 spots per parking cell 4-adjacent to a road cell.
  const at = (x: number, z: number) => (x >= 0 && z >= 0 && x < d.Width && z < d.Depth ? cells[z * d.Width + x] : -1);
  let ParkingSpots = 0;
  cells.forEach((c, i) => {
    const x = i % d.Width, z = Math.floor(i / d.Width);
    if (c === CellFunction.Parking && [at(x - 1, z), at(x + 1, z), at(x, z - 1), at(x, z + 1)].includes(CellFunction.Road)) ParkingSpots += 2;
  });
  // Basement (simplified core BasementParking): target 1/household or max(2, jobs/20), minus surface, capped by
  // levels x floor(footprint m² / 30); Surface = no basement, Underground Auto = fewest levels for the need.
  const setting = underground ? d.BasementParking ?? -1 : 0;
  const perLevel = Math.floor((built * 64) / 30);
  const target = (l: (typeof Levels)[0]) => (d.Zone === 0 || d.Zone === 4 ? l.Households : l.Jobs > 0 ? Math.max(2, Math.floor(l.Jobs / 20)) : 0);
  const maxNeed = Math.max(0, ...Levels.map((l) => target(l) - ParkingSpots));
  const BasementLevels = setting === 0 || perLevel === 0 ? 0 : setting > 0 ? setting : maxNeed > 0 ? Math.min(3, Math.ceil(maxNeed / perLevel)) : 0;
  let prev = 0;
  Levels.forEach((l) => (l.BasementParking = prev = Math.max(prev, Math.min(Math.max(0, target(l) - ParkingSpots), BasementLevels * perLevel))));
  if (underground && d.Cells.includes(CellFunction.Parking))
    warnings.push("Warning: Underground parking: Parking cells are not used (built as open space instead). Repaint them or switch parking to Surface.");
  if (cells.includes(CellFunction.Parking) && !cells.includes(CellFunction.Road))
    warnings.push("Warning: Parking without a road is just paving: paint Road cells from the street to it to get parking spots.");
  return { Width: d.Width, Depth: d.Depth, Cells: cells, Levels, Warnings: warnings, Error: "", ParkingSpots, BasementLevels };
}

export const libraryName = (id: string) => library.get(id)?.Name ?? id;

export function startMockBackend() {
  mockSet(G, "Active", true);
  mockSet(G, "Ready", true);
  mockSet(G, "PanelOpen", true);
  mockSet(G, "Styles", [
    { Id: "vanilla", Name: "Vanilla", MassingToggle: false },
    { Id: "metro-podium", Name: "Metro podium", MassingToggle: true },
    { Id: "metro-terrace", Name: "Metro terrace", MassingToggle: true },
    { Id: "brick", Name: "Brick (historic)", MassingToggle: false, Variants: ["red", "brown", "dark"] },
    { Id: "glass", Name: "Glass (contemporary)", MassingToggle: true },
    { Id: "haussmann", Name: "Haussmann (Paris)", MassingToggle: false, PartyWalls: true },
    { Id: "altbau", Name: "Altbau (German)", MassingToggle: false, PartyWalls: true },
    { Id: "georgian", Name: "Georgian (London)", MassingToggle: false, PartyWalls: true },
  ]);
  mockSet(G, "ServiceTypes", [
    { Id: "police", Template: "PoliceStation02", Available: true, Category: "Police", Vehicles: true, MaxFloors: 8 },
    { Id: "fire", Template: "FireHouse01", Available: true, Category: "Fire & Rescue" },
    { Id: "clinic", Template: "MedicalClinic02", Available: true, Category: "Healthcare" },
    { Id: "power-solar", Template: "SolarPowerStation01", Available: true, Category: "Electricity" },
    { Id: "power-gas", Template: "GasPowerPlant01", Available: true, Category: "Electricity" },
  ]);
  publishDraft(blank(), false);
  library.set("demo_podium", { ...blank(), Id: "demo_podium", Name: "Downtown offices", Width: 6, Depth: 4, Zone: 3, Density: 2, StyleId: "metro-podium" });
  library.set("demo_terrace", { ...blank(), Id: "demo_terrace", Name: "Terrace flats", Width: 6, Depth: 4, Zone: 0, Density: 2, StyleId: "metro-terrace" });
  library.set("demo_corner", { ...blank(), Id: "demo_corner", Name: "Corner shop", Width: 2, Depth: 2, Zone: 1, Density: 0, StyleId: "vanilla" });
  library.set("demo_brick", { ...blank(), Id: "demo_brick", Name: "Brick walk-up", Width: 3, Depth: 3, Zone: 0, Density: 1, StyleId: "vanilla" });
  publishLibrary();
  mockOnTrigger(G, "TogglePanel", () => mockSet(G, "PanelOpen", true));
  mockOnTrigger(G, "SetPanelOpen", (o: boolean) => mockSet(G, "PanelOpen", o));
  mockOnTrigger(G, "SetDraft", (d: DraftDto) => publishDraft({ ...d, Id: draft.Id }, false));
  mockOnTrigger(G, "NewDesign", () => publishDraft(blank(), true));
  mockOnTrigger(G, "EditDesign", (id: string) => library.has(id) && publishDraft(library.get(id)!, true));
  mockOnTrigger(G, "SaveDraft", (asNew: boolean) => {
    const id = !draft.Id || asNew ? `design-${library.size + 1}-${Date.now() % 10000}` : draft.Id;
    const stored = { ...draft, Id: id };
    library.set(id, stored);
    publishLibrary();
    publishDraft(stored, true);
    status("Status.Saved", false, stored.Name);
  });
  mockOnTrigger(G, "DuplicateDesign", (id: string) => {
    const d = library.get(id);
    if (!d) return status("Status.NotFound", true);
    const copy = { ...d, Id: `${id}-copy`, Name: `${d.Name} (copy)` };
    library.set(copy.Id, copy);
    publishLibrary();
    publishDraft(copy, true);
    status("Status.Duplicated");
  });
  mockOnTrigger(G, "DeleteDesign", (id: string) => {
    library.delete(id);
    publishLibrary();
    if (draft.Id === id) publishDraft({ ...draft, Id: "" }, true);
    status("Status.Deleted");
  });
  mockOnTrigger(G, "ExportCode", (id: string) => {
    const d = library.get(id);
    if (!d) return status("Status.SaveFirst", true);
    mockSet(G, "ShareCode", "ARCH1:" + btoa(JSON.stringify(d)));
    status("Status.Exported");
  });
  mockOnTrigger(G, "ImportCode", (code: string) => {
    try {
      if (!code.startsWith("ARCH1:")) throw new Error("missing ARCH1: prefix");
      publishDraft({ ...JSON.parse(atob(code.slice(6))), Id: "" }, true);
      status("Status.Imported");
    } catch (e) {
      status("Status.InvalidCode", true, String((e as Error).message));
    }
  });
}
