// Fake C# side for the harness: same binding names and DTO shapes as ArchitecteUISystem.cs.
import { mockOnTrigger, mockSet } from "./mocks/api";
import mod from "../mod.json";
import { CellFunction, DesignSummaryDto, DraftDto, PreviewDto } from "../src/domain";

const G = mod.id;
let revision = 1;
let seq = 0;
let draft: DraftDto = blank();
const library = new Map<string, DraftDto>();

function blank(): DraftDto {
  return { Revision: revision, Id: "", Name: "", Width: 2, Depth: 3, Zone: 0, Density: 1, StyleId: "vanilla", Seed: "12345", Cells: new Array(6).fill(0), GeometryLevels: [1, 3, 5], Stepped: true };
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
    [...library.values()].map<DesignSummaryDto>((d) => ({ Id: d.Id, Name: d.Name, Width: d.Width, Depth: d.Depth, Zone: d.Zone, Density: d.Density, StyleId: d.StyleId, Thumb: "mock-thumb.png" }))
  );

function preview(d: DraftDto): PreviewDto {
  const cells = d.Cells.map((c, i) => (c !== CellFunction.Empty ? c : Math.floor(i / d.Width) === 0 ? CellFunction.Walkway : CellFunction.Building));
  const built = cells.filter((c) => c === CellFunction.Building).length;
  const warnings = built === 0 ? ["Lot has no building cells."] : [];
  const Levels = [1, 2, 3, 4, 5].map((L) => {
    const floors = (d.Density + 1) * 2 + L;
    return { Level: L, HeightMeters: floors * 3.2, Floors: floors, Households: d.Zone === 0 ? built * floors * 2 : 0, Jobs: d.Zone === 0 ? 0 : built * floors * 3, Triangles: 800 + built * floors * 40 };
  });
  // Same rule as the core SiteLanes planner (simplified): 2 spots per parking cell 4-adjacent to a road cell.
  const at = (x: number, z: number) => (x >= 0 && z >= 0 && x < d.Width && z < d.Depth ? cells[z * d.Width + x] : -1);
  let ParkingSpots = 0;
  cells.forEach((c, i) => {
    const x = i % d.Width, z = Math.floor(i / d.Width);
    if (c === CellFunction.Parking && [at(x - 1, z), at(x + 1, z), at(x, z - 1), at(x, z + 1)].includes(CellFunction.Road)) ParkingSpots += 2;
  });
  if (cells.includes(CellFunction.Parking) && !cells.includes(CellFunction.Road))
    warnings.push("Warning: Parking without a road is just paving: paint Road cells from the street to it to get parking spots.");
  return { Width: d.Width, Depth: d.Depth, Cells: cells, Levels, Warnings: warnings, Error: "", ParkingSpots, Image: "mock-preview.png" };
}

export function startMockBackend() {
  mockSet(G, "Active", true);
  mockSet(G, "Ready", true);
  mockSet(G, "PanelOpen", true);
  mockSet(G, "Styles", [
    { Id: "vanilla", Name: "Vanilla", MassingToggle: false },
    { Id: "metro-podium", Name: "Metro podium", MassingToggle: true },
    { Id: "metro-terrace", Name: "Metro terrace", MassingToggle: true },
  ]);
  publishDraft(blank(), false);
  library.set("demo_podium", { ...blank(), Id: "demo_podium", Name: "Downtown offices", Width: 6, Depth: 4, Zone: 3, Density: 2, StyleId: "metro-podium" });
  library.set("demo_terrace", { ...blank(), Id: "demo_terrace", Name: "Terrace flats", Width: 6, Depth: 4, Zone: 0, Density: 2, StyleId: "metro-terrace" });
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
