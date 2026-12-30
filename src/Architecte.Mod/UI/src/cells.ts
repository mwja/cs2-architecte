import { CellFunction } from "domain";
import iconEmpty from "images/CellEmpty.svg";
import iconBuilding from "images/CellBuilding.svg";
import iconWalkway from "images/CellWalkway.svg";
import iconParking from "images/CellParking.svg";
import iconCourtyard from "images/CellCourtyard.svg";
import iconGarden from "images/CellGarden.svg";
import iconPlaza from "images/CellPlaza.svg";
import iconRoad from "images/CellRoad.svg";
import iconServiceBay from "images/CellServiceBay.svg";

export interface CellStyle {
  fn: CellFunction;
  color: string;
  icon: string;
}

/** Brush palette order. Colours are chosen to stay distinct on the game's dark-blue panel. */
export const CELL_STYLES: CellStyle[] = [
  { fn: CellFunction.Building, color: "#c9874f", icon: iconBuilding },
  { fn: CellFunction.Walkway, color: "#b9b4a6", icon: iconWalkway },
  { fn: CellFunction.Road, color: "#3b4048", icon: iconRoad },
  { fn: CellFunction.Parking, color: "#5d6673", icon: iconParking },
  { fn: CellFunction.ServiceBay, color: "#9a4b3c", icon: iconServiceBay },
  { fn: CellFunction.Courtyard, color: "#8aa65f", icon: iconCourtyard },
  { fn: CellFunction.Garden, color: "#3f9150", icon: iconGarden },
  { fn: CellFunction.Plaza, color: "#c7a64a", icon: iconPlaza },
  { fn: CellFunction.Empty, color: "#2c3a4a", icon: iconEmpty },
];

const byFn = new Map(CELL_STYLES.map((s) => [s.fn, s]));

export function cellStyle(fn: number): CellStyle {
  return byFn.get(fn as CellFunction) ?? byFn.get(CellFunction.Empty)!;
}
