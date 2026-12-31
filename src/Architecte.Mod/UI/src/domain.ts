// Mirrors the C# DTOs in src/Architecte.Mod/Systems/UI/UIDtos.cs. Keep the PascalCase names in sync: the
// C# GenericUIReader matches JSON property names exactly.

/** Same numbering as Architecte.Core.Layout.CellFunction (stored as bytes; never renumber). */
export enum CellFunction {
  Empty = 0,
  Building = 1,
  Walkway = 2,
  Parking = 3,
  Courtyard = 4,
  Garden = 5,
  Plaza = 6,
  /** Driveway: real car lanes in game; parking cells next to it become 2 spots each. */
  Road = 7,
  /** City service vehicle bay: the station's own vehicles park here, facing the adjacent Road cell; their number
   * sets the vehicle count. Plain asphalt elsewhere. */
  ServiceBay = 8,
}

export enum ZoneKind {
  Residential = 0,
  Commercial = 1,
  Office = 2,
  Industrial = 3,
  MixedUse = 4,
}

export enum Density {
  Low = 0,
  Medium = 1,
  High = 2,
}

/** Same numbering as Architecte.Core.Layout.ParkingMode. */
export enum ParkingMode {
  Surface = 0,
  Underground = 1,
}

/** Mirrors core DesignMigration.VariantGroup (the game zones a design is registered for): residential by exact
 * density, commercial/office Low vs Medium/High, industrial and mixed use any density. A saved design whose group
 * changes gets new prefabs, and its placed copies are rebuilt as construction sites. */
export function variantGroup(zone: number, density: number): string {
  if (zone === ZoneKind.Residential) return `R${density}`;
  if (zone === ZoneKind.Commercial || zone === ZoneKind.Office) return `${zone}-${density === Density.Low ? "L" : "H"}`;
  return `${zone}`;
}

/** Mirrors core ParkingModes.DefaultFor: Underground for Medium/High residential, mixed use and office. */
export function defaultParkingMode(zone: number, density: number): ParkingMode {
  if (density === Density.Low) return ParkingMode.Surface;
  return zone === ZoneKind.Residential || zone === ZoneKind.MixedUse || zone === ZoneKind.Office ? ParkingMode.Underground : ParkingMode.Surface;
}

/** Mirrors core ParkingModes.ReplacementFor: front row -> Walkway; behind it Walkway (commercial/industrial) or Garden. */
export function parkingReplacement(zone: number, z: number): CellFunction {
  if (z === 0) return CellFunction.Walkway;
  return zone === ZoneKind.Commercial || zone === ZoneKind.Industrial ? CellFunction.Walkway : CellFunction.Garden;
}

/** Mirrors core ParkingModes.ConvertForUnderground: painted Parking cells and Road cells behind the front row become
 * open space; front-row Road cells stay (the garage ramp); auto cells are untouched. */
export function convertForUnderground(cells: number[], width: number, zone: number): number[] {
  return cells.map((c, i) => {
    const z = Math.floor(i / width);
    return c === CellFunction.Parking || (c === CellFunction.Road && z > 0) ? parkingReplacement(zone, z) : c;
  });
}

// Same as LotLayout.MaxWidth / MaxDepth in the core (16 x 12). Lots beyond the vanilla 8 x 6 are plopped designs.
export const MIN_WIDTH = 1;
export const MAX_WIDTH = 16;
export const MIN_DEPTH = 1;
export const MAX_DEPTH = 12;
export const VANILLA_MAX_WIDTH = 8;
export const VANILLA_MAX_DEPTH = 6;

/** A lot larger than the vanilla 8 x 6 in either direction (LotLayout.IsLarge). */
export const isLargeLot = (width: number, depth: number) => width > VANILLA_MAX_WIDTH || depth > VANILLA_MAX_DEPTH;
export const LEVELS = [1, 2, 3, 4, 5] as const;

/** The design being edited. Cells: row-major (index = z * Width + x), z = 0 is the road side. 0 = auto-fill. */
export interface DraftDto {
  /** Bumped by C# only when it replaces the draft (load, new, import, save). The UI adopts a draft whose
   * revision differs from the one it last adopted; otherwise its local copy wins. */
  Revision: number;
  Id: string;
  Name: string;
  Width: number;
  Depth: number;
  Zone: number;
  Density: number;
  StyleId: string;
  /** ulong as a decimal string (JS numbers can't hold 64 bits). */
  Seed: string;
  Cells: number[];
  GeometryLevels: number[];
  /** true = podium/towers/setbacks (style default); false = purely vertical growth. */
  Stepped: boolean;
  /** Colour variant of the style (brick tone); "" = automatic (picked from the seed). */
  Variant?: string;
  /** Decorated lot sides of party-wall styles: "" none (blank party walls), "left", "right", "both" (seen from the street). */
  Sides?: string;
  /** StyleOptions growth=natural: the zone spawner may also pick it. false/absent = place-only (Build in city). */
  GrowNaturally?: boolean;
  /** Basement levels when ParkingMode is Underground: -1 Auto (default/absent), 1..3 (StyleOptions basementParking).
   * Surface designs report 0. */
  BasementParking?: number;
  /** ParkingMode (StyleOptions parking): Surface lots or an Underground garage, never both. Legacy designs arrive
   * with their mapped mode. */
  ParkingMode?: number;
  /** Core BuildingKind: 0 growable, 1 city service building. Absent/-1 = keep. */
  Kind?: number;
  /** Service designs: core ServiceType id ("police", "fire", "clinic", "power-solar", "power-gas", "school-elementary", ...), "" otherwise. */
  ServiceType?: string;
  /** Growables: floors at L1 / L5 (core BuildingConfig.MinFloors / MaxFloors); 0 / 0 or absent = automatic.
   * Service designs: their single floor count in both (min = max). */
  MinFloors?: number;
  MaxFloors?: number;
  /** Colour variety between the design's buildings: "off" (default), "subtle", "varied" (StyleOptions color.variety). */
  ColorVariety?: string;
  /** The design's own wall / trim / roof colour "#rrggbb"; "" = the style's colour (StyleOptions color.wall etc.). */
  WallColor?: string;
  TrimColor?: string;
  RoofColor?: string;
}

export enum BuildingKind {
  Growable = 0,
  Service = 1,
}

/** Zone picker value standing for "city service building" (not a zone; ZoneKind values are 0..4). */
export const SERVICE_ZONE = -1;

export const isService = (d: { Kind?: number } | null | undefined) => d?.Kind === BuildingKind.Service;

export interface ServiceStatDto {
  /** Localization suffix: "Service.Stat.{Key}". */
  Key: string;
  /** Number formatted with its unit. */
  Text: string;
}

export interface ServiceTypeDto {
  Id: string;
  Template: string;
  /** False when this game has no such template building (DLC / renamed prefab). */
  Available: boolean;
  /** Vanilla toolbar category. */
  Category: string;
  /** Ground vehicles parked in Service bay cells (police, fire, clinic): shows the Service bay brush. */
  Vehicles?: boolean;
  /** Schools: 1 elementary, 2 high school, 3 college, 4 university; 0 otherwise. */
  EducationLevel?: number;
  /** Most floors the editor offers for this type (core ServiceType.MaxFloors). */
  MaxFloors?: number;
}

export interface LevelPreviewDto {
  Level: number;
  HeightMeters: number;
  Floors: number;
  Households: number;
  Jobs: number;
  Triangles: number;
  /** Basement garage spaces at this level (0 when none). */
  BasementParking?: number;
  /** The level's massing volumes (lot metres, z = 0 road side), for the schematic drawing. */
  Boxes?: MassBoxDto[];
}

/** One massing volume: footprint X0..X1 / Z0..Z1 and Base..Top in metres. Floors 0 = crown/roof element. */
export interface MassBoxDto {
  X0: number;
  Z0: number;
  X1: number;
  Z1: number;
  Base: number;
  Top: number;
  Floors: number;
}

export interface PreviewDto {
  Width: number;
  Depth: number;
  /** Resolved cell functions (auto-filled), row-major. */
  Cells: number[];
  Levels: LevelPreviewDto[];
  Warnings: string[];
  /** Non-empty when the previewer threw. */
  Error: string;
  /** Parking spots from Road + Parking cells (two per parking cell next to a road). */
  ParkingSpots: number;
  /** Of ParkingSpots: spots on a driveway that reaches only the back or a side edge (rear access: need a road there). */
  RearParkingSpots?: number;
  /** Basement levels the design gets (Underground: setting or Auto), 0 = none (always 0 for Surface). */
  BasementLevels?: number;
  /** Service designs: the template's figures scaled to the design. */
  ServiceStats?: ServiceStatDto[];
  ServiceTemplate?: string;
  ServiceRatio?: number;
  /** Floors at L1 / L5 the design gets (its range, or the automatic pick) and the editor's maximum (core FloorRange). */
  FloorsMin?: number;
  FloorsMax?: number;
  FloorsCap?: number;
}

export interface DesignSummaryDto {
  Id: string;
  Name: string;
  Width: number;
  Depth: number;
  Zone: number;
  Density: number;
  StyleId: string;
  /** coui:// URL of the card image (L1/L3/L5), "" until the design has been registered once. */
  Thumb: string;
  /** Service type id for service designs, "" for growables. */
  ServiceType?: string;
}

export interface StyleDto {
  Id: string;
  Name: string;
  /** The style has podium/tower/setback massing that the Stepped toggle can switch off. */
  MassingToggle: boolean;
  /** Colour variants the style offers (e.g. brick tones); empty = none. */
  Variants?: string[];
  /** The style builds blank party walls on the lot sides and offers "Decorate sides" (corner buildings). */
  PartyWalls?: boolean;
}

export interface StatusDto {
  /** Increments on every new message so repeated identical messages still show. */
  Seq: number;
  IsError: boolean;
  /** Localization key suffix (Architecte.UI.<Key>), e.g. "Status.Saved". */
  Key: string;
  /** Extra text (exception message, design name). */
  Detail: string;
}

export function cellIndex(width: number, x: number, z: number) {
  return z * width + x;
}

/** Resizes a row-major grid keeping each cell at the same (x, z). New cells are Empty. */
export function resizeCells(cells: number[], oldW: number, oldD: number, newW: number, newD: number): number[] {
  const out = new Array<number>(newW * newD).fill(CellFunction.Empty);
  for (let z = 0; z < Math.min(oldD, newD); z++)
    for (let x = 0; x < Math.min(oldW, newW); x++) out[z * newW + x] = cells[z * oldW + x] ?? CellFunction.Empty;
  return out;
}

/** Random 53-bit seed as a decimal string (the C# side parses it as ulong). */
export function randomSeed(): string {
  const hi = Math.floor(Math.random() * 0x200000); // 21 bits
  const lo = Math.floor(Math.random() * 0x100000000); // 32 bits
  return (hi * 0x100000000 + lo).toString();
}
