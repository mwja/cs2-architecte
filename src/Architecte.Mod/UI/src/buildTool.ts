// Lot tool ("New building" / "Place existing"): DTO + bindings.
// C# side: src/Architecte.Mod/Systems/Placement/BuildInCityUISystem.cs and BuildInCityToolSystem.cs.
import { bindValue, trigger } from "cs2/api";
import mod from "mod.json";

const G = mod.id;

export enum BuildPhase {
  Off = 0,
  /** Hovering / dragging along a road (zoned or not). */
  Picking = 1,
  /** New building: lot locked, the panel is its editor. */
  Editing = 2,
  /** Build pressed: saving, registering, waiting for the prefab, spawning. */
  Building = 3,
}

export enum BuildMode {
  New = 0,
  Place = 1,
}

/** Same numbering as Architecte.Core.Placement.LotStatus. */
export enum LotStatus {
  None = 0,
  Ok = 1,
  Replace = 2,
  NotZoned = 3,
  Occupied = 4,
  TooShallow = 5,
  Blocked = 6,
  TooNarrow = 7,
}

export const MIN_LOT_DEPTH = 1;
export const MAX_LOT_DEPTH = 6;

export interface BuildToolDto {
  Phase: number;
  Mode: number;
  HasLot: boolean;
  Width: number;
  /** Depth of the lot (new: the depth setting; place: the design's). */
  Depth: number;
  /** Usable depth of the block from the road. */
  Available: number;
  Status: number;
  /** Growables that building here would replace. */
  Replace: number;
  /** ZoneKind the lot cells already have, -1 = unzoned / mixed. */
  Zone: number;
  Density: number;
  ZoneName: string;
  /** New-building lot depth setting (follows a drag away from the road). */
  LotDepth: number;
  /** New building: a press-drag is marking the lot (width along the road, depth away from it). */
  Dragging: boolean;
  PlaceId: string;
  PlaceName: string;
  PlaceWidth: number;
  PlaceDepth: number;
  PlaceThumb: string;
  /** Design being built (phase Building). */
  BuildingName: string;
  /** Localization key suffix of the last tool message ("" = none). */
  MessageKey: string;
  MessageDetail: string;
  /** Bumps per message (toasts). */
  MessageSeq: number;
}

export const EMPTY_BUILD_TOOL: BuildToolDto = {
  Phase: BuildPhase.Off,
  Mode: BuildMode.New,
  HasLot: false,
  Width: 0,
  Depth: 0,
  Available: 0,
  Status: LotStatus.None,
  Replace: 0,
  Zone: -1,
  Density: -1,
  ZoneName: "",
  LotDepth: 4,
  Dragging: false,
  PlaceId: "",
  PlaceName: "",
  PlaceWidth: 0,
  PlaceDepth: 0,
  PlaceThumb: "",
  BuildingName: "",
  MessageKey: "",
  MessageDetail: "",
  MessageSeq: 0,
};

export const canBuild = (s: number) => s === LotStatus.Ok || s === LotStatus.Replace;

export const buildTool$ = bindValue<BuildToolDto>(G, "BuildTool", EMPTY_BUILD_TOOL);
/** Activates the lot tool for a new unique building. */
export const startNewBuilding = () => trigger(G, "StartNewBuilding");
/** Activates the lot tool placing copies of a saved design. */
export const startPlace = (id: string) => trigger(G, "StartPlace", id);
export const stopBuildTool = () => trigger(G, "StopBuildTool");
/** Editing → picking ("Change lot"). */
export const buildBack = () => trigger(G, "BuildBack");
export const setLotDepth = (depth: number) => trigger(G, "SetLotDepth", depth);
/** The Build button: saves the current draft as a new design and builds it on the locked lot. Flush the draft first. */
export const buildDraft = () => trigger(G, "BuildDraft");
