// "Build in city" tool: DTOs + bindings. C# side: src/Architecte.Mod/Systems/Placement/BuildInCityUISystem.cs.
import { bindValue, trigger } from "cs2/api";
import mod from "mod.json";

const G = mod.id;

export enum BuildPhase {
  Off = 0,
  /** Hovering / dragging along a zoned road. */
  Picking = 1,
  /** Lot chosen: pick a design. */
  Choosing = 2,
}

/** Same numbering as Architecte.Core.Placement.LotStatus. */
export enum LotStatus {
  None = 0,
  Ok = 1,
  Replace = 2,
  NotZoned = 3,
  Occupied = 4,
}

/** Same numbering as Architecte.Core.Placement.LotFit. */
export enum LotFit {
  Fits = 0,
  WrongWidth = 1,
  TooShallow = 2,
  TooTall = 3,
  WrongZone = 4,
}

export interface BuildCandidateDto {
  Id: string;
  Name: string;
  Width: number;
  Depth: number;
  StyleId: string;
  Thumb: string;
  /** L1 height in metres. */
  Height: number;
  Fit: number;
  GrowsNaturally: boolean;
}

export interface BuildToolDto {
  Phase: number;
  HasLot: boolean;
  Width: number;
  /** Zoned depth available from the road. */
  Depth: number;
  Status: number;
  /** Growables that building here would replace. */
  Replace: number;
  /** ZoneKind, -1 = none. */
  Zone: number;
  Density: number;
  ZoneName: string;
  /** Localization key suffix of the last tool message ("" = none). */
  MessageKey: string;
  MessageDetail: string;
  Candidates: BuildCandidateDto[];
}

export const EMPTY_BUILD_TOOL: BuildToolDto = {
  Phase: BuildPhase.Off,
  HasLot: false,
  Width: 0,
  Depth: 0,
  Status: LotStatus.None,
  Replace: 0,
  Zone: -1,
  Density: -1,
  ZoneName: "",
  MessageKey: "",
  MessageDetail: "",
  Candidates: [],
};

export const buildTool$ = bindValue<BuildToolDto>(G, "BuildTool", EMPTY_BUILD_TOOL);
export const startBuildTool = () => trigger(G, "StartBuildTool");
export const stopBuildTool = () => trigger(G, "StopBuildTool");
/** Choosing → picking (choose another lot). */
export const buildBack = () => trigger(G, "BuildBack");
export const buildDesign = (id: string) => trigger(G, "BuildDesign", id);
/** Opens the editor on a new draft sized and zoned for the chosen lot (and closes the tool). */
export const newDesignForLot = () => trigger(G, "NewDesignForLot");
