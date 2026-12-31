// Floors. Growables: a floor range (core BuildingConfig.MinFloors / MaxFloors, Generation/FloorRange): L1 gets the
// minimum, L5 the maximum, levels in between are interpolated by the generator. 0 / 0 = automatic (zone table + seed);
// the steppers then show the automatic floors, and the first click turns them into an explicit range.
import { useValue } from "cs2/api";
import { Button, Tooltip } from "cs2/ui";
import { serviceTypes$ } from "bindings";
import { Density, LEVELS, PreviewDto, ZoneKind, isService } from "domain";
import { EditorModel } from "./EditorParts";
import { Stepper } from "./Stepper";
import base from "../Architecte.module.scss";
import styles from "./FloorsPicker.module.scss";

/** Mirrors core FloorRange.Cap: industrial 3, else low 5 / medium 15 / high 40. */
export function floorCap(zone: number, density: number): number {
  if (zone === ZoneKind.Industrial) return 3;
  return density === Density.Low ? 5 : density === Density.Medium ? 15 : 40;
}

/** Mirrors core FloorRange.ForGeometryLevel (min at 1, max at 5, rounded half up). */
export function floorsForLevel(min: number, max: number, level: number): number {
  return min + Math.floor(((Math.max(max, min) - min) * (level - 1) * 2 + 4) / 8);
}

/** Largest listed geometry level ≤ level (core LevelProgression.GetGeometryLevel for valid lists). */
function geometryLevel(level: number, levels: number[]): number {
  let best = 1;
  for (const g of levels) if (g <= level && g > best) best = g;
  return best;
}

export const FloorsPicker = ({ m }: { m: EditorModel }) => {
  if (!m.draft) return null;
  return isService(m.draft) ? <ServiceFloorsPicker m={m} /> : <GrowableFloorsPicker m={m} />;
};

/** Service designs (one level): a single floor count, stored as MinFloors = MaxFloors (core FloorRange.ServiceFloors),
 * 1..the type's cap. 0 / 0 = automatic (the height service designs had before the setting existed). More floors =
 * more floor area = higher capacity, workers and upkeep (core ServiceScaling, within its size-ratio clamp). */
const ServiceFloorsPicker = ({ m }: { m: EditorModel }) => {
  const { t, draft, preview, previewMatches, update } = m;
  const types = useValue(serviceTypes$);
  if (!draft) return null;
  const type = types.find((s) => s.Id === draft.ServiceType);
  const p: PreviewDto | null = previewMatches ? preview : null;
  const cap = Math.max(1, type?.MaxFloors || p?.FloorsCap || 6);
  const set = (draft.MinFloors ?? 0) > 0 && (draft.MaxFloors ?? 0) > 0;
  const auto = Math.min(cap, Math.max(1, p?.Levels?.find((l) => l.Level === 1)?.Floors ?? p?.FloorsMin ?? 1));
  const value = set ? Math.max(1, Math.min(cap, draft.MaxFloors!)) : auto;
  const setFloors = (v: number) => update((d) => ({ ...d, MinFloors: v, MaxFloors: v }));
  return (
    <div className={styles.floors}>
      <div className={styles.line}>
        <Tooltip tooltip={t("Floors.ServiceTooltip", cap)}>
          <div className={base.fieldLabel}>{t("Floors")}</div>
        </Tooltip>
        <Stepper label="" value={value} min={1} max={cap} onChange={setFloors} />
        {set ? (
          <Button variant="flat" className={base.smallButton} onSelect={() => setFloors(0)}>
            {t("Floors.Auto")}
          </Button>
        ) : (
          <div className={styles.auto}>{t("Floors.IsAuto")}</div>
        )}
      </div>
    </div>
  );
};

const GrowableFloorsPicker = ({ m }: { m: EditorModel }) => {
  const { t, draft, preview, previewMatches, update } = m;
  if (!draft) return null;
  const cap = floorCap(draft.Zone, draft.Density);
  const set = (draft.MinFloors ?? 0) > 0 && (draft.MaxFloors ?? 0) > 0;
  const p: PreviewDto | null = previewMatches ? preview : null;
  // Shown values: the design's range (fitted to the cap, as C# does), else the automatic floors of the preview.
  const autoMax = Math.min(cap, Math.max(1, p?.FloorsMax ?? 1));
  const autoMin = Math.min(autoMax, Math.max(1, p?.FloorsMin ?? 1));
  const max = set ? Math.min(cap, draft.MaxFloors!) : autoMax;
  const min = set ? Math.max(1, Math.min(draft.MinFloors!, max)) : autoMin;
  const setRange = (lo: number, hi: number) => update((d) => ({ ...d, MinFloors: lo, MaxFloors: hi }));
  // Raising the minimum past the maximum carries the maximum along (and vice versa).
  const onMin = (v: number) => setRange(v, Math.max(v, max));
  const onMax = (v: number) => setRange(Math.min(min, v), v);

  // Read-out: the preview's floors per level when it is current, else the interpolation of the range.
  const levels = draft.GeometryLevels?.length ? draft.GeometryLevels : [1, 3, 5];
  const perLevel = LEVELS.map((l) => {
    const pl = p?.Levels?.find((x) => x.Level === l);
    if (pl) return pl.Floors;
    return floorsForLevel(min, max, geometryLevel(l, levels));
  });
  const readout = LEVELS.map((l, i) => `L${l} ${perLevel[i]}`).join(" · ");

  return (
    <div className={styles.floors}>
      {/* Tooltip on the label only: a Tooltip is a pass-through focus controller that hosts a single focusable
          child, and wrapping the steppers' buttons logged "Cannot register second focus key" in UI.log. */}
      <div className={styles.line}>
        <Tooltip tooltip={t("Floors.Tooltip", cap)}>
          <div className={base.fieldLabel}>{t("Floors")}</div>
        </Tooltip>
        <Stepper label={t("Floors.Min")} value={min} min={1} max={cap} onChange={onMin} />
        <Stepper label={t("Floors.Max")} value={max} min={1} max={cap} onChange={onMax} />
        {set ? (
          <Button variant="flat" className={base.smallButton} onSelect={() => setRange(0, 0)}>
            {t("Floors.Auto")}
          </Button>
        ) : (
          <div className={styles.auto}>{t("Floors.IsAuto")}</div>
        )}
      </div>
      <div className={styles.readout}>{readout}</div>
    </div>
  );
};
