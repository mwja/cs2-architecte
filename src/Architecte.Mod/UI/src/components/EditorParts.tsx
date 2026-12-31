// Pieces shared by the lot editor (New building) and the library editor (Library → Edit).
import classNames from "classnames";
import { useValue } from "cs2/api";
import { Button, Tooltip } from "cs2/ui";
import { PropsWithChildren, ReactNode, useEffect, useMemo, useRef, useState } from "react";
import { preview$, serviceTypes$, styles$ } from "bindings";
import { BuildingKind, CellFunction, Density, DraftDto, ParkingMode, PreviewDto, SERVICE_ZONE, ZoneKind, convertForUnderground, defaultParkingMode, isService, randomSeed, resizeCells } from "domain";
import { hasEnglish, useT } from "l10n";
import { parseTour, revealInScroll, uiTour$ } from "tour";
import { FloorsPicker } from "./FloorsPicker";
import { Schematic } from "./Schematic";
import { Select, SelectOption } from "./Select";
import { useDraft } from "./useDraft";
import styles from "../Architecte.module.scss";

// Mixed use sits next to residential, as in the game's Zones menu (it grows in the residential "Mixed" zones).
export const ZONES = [ZoneKind.Residential, ZoneKind.MixedUse, ZoneKind.Commercial, ZoneKind.Office, ZoneKind.Industrial];
export const DENSITIES = [Density.Low, Density.Medium, Density.High];
/** "Decorate sides" choices of party-wall styles ("" = none: blank party walls). */
const SIDES = ["", "left", "right", "both"];

/** Draft + preview + the edit operations both editors use. */
export function useEditorModel() {
  const t = useT();
  const { draft, update, flush } = useDraft();
  const preview = useValue(preview$);
  const styleList = useValue(styles$);

  const styleName = useMemo(() => {
    const names = new Map(styleList.map((s) => [s.Id, s.Name]));
    return (id: string) => (hasEnglish(`Style.${id}`) ? t(`Style.${id}`) : names.get(id) || id);
  }, [styleList, t]);

  const set = (patch: Partial<DraftDto>) => update((d) => ({ ...d, ...patch }));
  const resize = (w: number, dp: number) =>
    update((d) => (d.Width === w && d.Depth === dp ? d : { ...d, Width: w, Depth: dp, Cells: resizeCells(d.Cells, d.Width, d.Depth, w, dp) }));
  const paint = (i: number, fn: CellFunction) =>
    update((d) => {
      if (d.Cells[i] === fn) return d;
      const cells = d.Cells.slice();
      cells[i] = fn;
      return { ...d, Cells: cells };
    });
  const toggleGeometry = (level: number) =>
    update((d) => {
      const has = d.GeometryLevels.includes(level);
      const next = has ? d.GeometryLevels.filter((l) => l !== level) : [...d.GeometryLevels, level];
      if (!next.includes(1)) next.push(1);
      return { ...d, GeometryLevels: next.sort((a, b) => a - b) };
    });

  // Parking: the zone's default is re-picked on zone/density changes of an unsaved design until the player
  // chooses Surface / Underground themselves (per draft revision, i.e. until New / Load replaces the draft).
  const parkingTouched = useRef<{ rev?: number; touched: boolean }>({ touched: false });
  if (draft && parkingTouched.current.rev !== draft.Revision) parkingTouched.current = { rev: draft.Revision, touched: false };
  const withParking = (d: DraftDto, mode: ParkingMode): DraftDto =>
    mode === ParkingMode.Underground
      ? { ...d, ParkingMode: mode, BasementParking: (d.BasementParking ?? -1) > 0 ? d.BasementParking : -1, Cells: convertForUnderground(d.Cells, d.Width, d.Zone) }
      : { ...d, ParkingMode: mode, BasementParking: 0 };
  const setParking = (mode: ParkingMode) => {
    parkingTouched.current.touched = true;
    update((d) => (d.ParkingMode === mode ? d : withParking(d, mode)));
  };
  const setBasementLevels = (levels: number) => update((d) => ({ ...d, BasementParking: levels }));
  const setZoneDensity = (patch: { Zone?: number; Density?: number }) =>
    update((d) => {
      // Picking a zone turns a service draft back into a growable (C# restores zone/density defaults).
      // A service's single floor count is not a growable range: back to automatic floors.
      const next = { ...d, ...patch, ...(isService(d) ? { Kind: BuildingKind.Growable, ServiceType: "", MinFloors: 0, MaxFloors: 0 } : {}) };
      if (isService(d)) return next;
      if (parkingTouched.current.touched || d.Id) return next;
      const mode = defaultParkingMode(next.Zone, next.Density);
      if (mode === (d.ParkingMode ?? ParkingMode.Surface)) return next;
      // Never repaint the player's cells implicitly: keep Surface if they painted parking or roads.
      if (mode === ParkingMode.Underground && d.Cells.some((c) => c === CellFunction.Parking || c === CellFunction.Road)) return next;
      return withParking(next, mode);
    });

  // Service designs: one level, surface parking, appearance zone/density all set by C# (core BuildingProfile).
  const setServiceType = (id: string) =>
    update((d) =>
      isService(d) && d.ServiceType === id
        ? d
        : {
            ...d,
            Kind: BuildingKind.Service,
            ServiceType: id,
            ParkingMode: ParkingMode.Surface,
            BasementParking: 0,
            GeometryLevels: [1],
            // A growable's floor range doesn't carry over (another service type keeps its floors; C# fits them to the cap).
            ...(isService(d) ? {} : { MinFloors: 0, MaxFloors: 0 }),
          },
    );

  const previewMatches = !!(draft && preview && preview.Width === draft.Width && preview.Depth === draft.Depth);
  return { t, draft, update, flush, preview, previewMatches, styleList, styleName, set, resize, paint, toggleGeometry, setParking, setBasementLevels, setZoneDensity, setServiceType };
}

export type EditorModel = ReturnType<typeof useEditorModel>;

/** Zone (or "Service"), density (or the service type), style and (when the style has one) massing, two per row. */
export const ZonePickers = ({ m }: { m: EditorModel }) => {
  const { t, draft, styleList, styleName, set, setZoneDensity, setServiceType } = m;
  const serviceTypes = useValue(serviceTypes$);
  if (!draft) return null;
  const service = isService(draft);
  const available = serviceTypes.filter((s) => s.Available || s.Id === draft.ServiceType);
  const zoneOptions: SelectOption<number>[] = ZONES.map((z) => ({ value: z, label: t(`Zone.${z}`) }));
  if (available.length > 0 || service) zoneOptions.push({ value: SERVICE_ZONE, label: t("Zone.Service") });
  const onZone = (v: number) => {
    if (v !== SERVICE_ZONE) return setZoneDensity({ Zone: v });
    if (!service) setServiceType(available[0]?.Id ?? "police");
  };
  const typeOptions: SelectOption<string>[] = available.map((s) => ({ value: s.Id, label: t(`Service.${s.Id}`) }));
  if (service && !typeOptions.some((o) => o.value === draft.ServiceType)) typeOptions.push({ value: draft.ServiceType ?? "", label: t(`Service.${draft.ServiceType}`) });
  const styleOptions: SelectOption<string>[] = styleList.map((s) => ({ value: s.Id, label: styleName(s.Id) }));
  if (!styleOptions.some((o) => o.value === draft.StyleId)) styleOptions.push({ value: draft.StyleId, label: styleName(draft.StyleId) });
  const styleDto = styleList.find((st) => st.Id === draft.StyleId);
  const massing = styleDto?.MassingToggle;
  const variants = styleDto?.Variants ?? [];
  const partyWalls = !!styleDto?.PartyWalls;
  return (
    <>
    <div className={styles.pickers}>
      <div className={styles.pickerCol}>
        <Select<number> label={t("Zone")} value={service ? SERVICE_ZONE : draft.Zone} options={zoneOptions} onChange={onZone} />
        <Select<string> label={t("Style")} value={draft.StyleId} options={styleOptions} onChange={(v) => set({ StyleId: v })} />
      </div>
      <div className={styles.pickerCol}>
        {service ? (
          <Select<string> label={t("ServiceType")} value={draft.ServiceType ?? ""} options={typeOptions} onChange={(v) => setServiceType(v)} />
        ) : (
          <Select<number> label={t("Density")} value={draft.Density} options={DENSITIES.map((d) => ({ value: d, label: t(`Density.${d}`) }))} onChange={(v) => setZoneDensity({ Density: v })} />
        )}
        {massing ? (
          <Select<boolean>
            label={t("Massing")}
            value={draft.Stepped !== false}
            options={[
              { value: true, label: t(`Massing.Stepped.${draft.StyleId}`) },
              { value: false, label: t("Massing.Vertical") },
            ]}
            onChange={(v) => set({ Stepped: v })}
          />
        ) : variants.length > 0 ? (
          <Select<string>
            label={t("Variant")}
            value={variants.includes(draft.Variant ?? "") ? draft.Variant ?? "" : ""}
            options={[{ value: "", label: t("Variant.Auto") }, ...variants.map((v) => ({ value: v, label: t(`Variant.${draft.StyleId}.${v}`) }))]}
            onChange={(v) => set({ Variant: v })}
          />
        ) : partyWalls ? (
          <Select<string>
            label={t("Sides")}
            value={SIDES.includes(draft.Sides ?? "") ? draft.Sides ?? "" : ""}
            options={SIDES.map((v) => ({ value: v, label: t(`Sides.${v || "none"}`) }))}
            onChange={(v) => set({ Sides: v })}
          />
        ) : (
          <div className={styles.pickerPlaceholder} />
        )}
      </div>
    </div>
    {!service && draft.Zone === ZoneKind.MixedUse && <div className={styles.hint}>{t("Zone.MixedHint")}</div>}
    {partyWalls && <div className={styles.hint}>{t("Sides.Hint")}</div>}
    <FloorsPicker m={m} />
    </>
  );
};

/** Preset colours per channel ("" = the style's own colour). Simple Select lists: the game tints the building's
 * neutral texture with the chosen colour (Assets/ColorMasks), so these read as paint / brick / roofing colours. */
const COLOR_PRESETS: Record<"WallColor" | "TrimColor" | "RoofColor", string[]> = {
  WallColor: ["", "#e8dcc0", "#efede6", "#e9d9a0", "#cfcfca", "#d9c29a", "#e0b8a0", "#c5cfb2", "#c4d0d8", "#a35944", "#99714e", "#5d3b35", "#c4c2bc"],
  TrimColor: ["", "#f4f1ea", "#f0e4c8", "#d9cdb2", "#9a9c9e", "#303234", "#2f4a3a", "#6a5038"],
  RoofColor: ["", "#b4b3af", "#8f8b85", "#5e5e62", "#3a3a3c", "#9a5040", "#6f9a88"],
};

/** Colours: per-building variety (off / subtle / varied) and the design's own wall, trim and roof colours. */
export const ColorsPicker = ({ m }: { m: EditorModel }) => {
  const { t, draft, set } = m;
  if (!draft) return null;
  const channel = (key: "WallColor" | "TrimColor" | "RoofColor") => {
    const value = (draft[key] ?? "").toLowerCase();
    const presets = COLOR_PRESETS[key].includes(value) ? COLOR_PRESETS[key] : [...COLOR_PRESETS[key], value];
    return (
      <Select<string>
        label={t(`Colors.${key}`)}
        value={value}
        options={presets.map((c) => ({ value: c, label: c === "" ? t("Colors.Style") : hasEnglish(`Colors.${c}`) ? t(`Colors.${c}`) : c }))}
        onChange={(v) => set({ [key]: v } as Partial<typeof draft>)}
      />
    );
  };
  return (
    <>
      <Select<string>
        label={t("Colors.Variety")}
        value={draft.ColorVariety ?? "off"}
        options={["off", "subtle", "varied"].map((v) => ({ value: v, label: t(`Colors.Variety.${v}`) }))}
        onChange={(v) => set({ ColorVariety: v })}
      />
      {channel("WallColor")}
      {channel("TrimColor")}
      {channel("RoofColor")}
      <div className={styles.hint}>{t("Colors.Hint")}</div>
    </>
  );
};

export const GrowthPicker = ({ m }: { m: EditorModel }) => {
  const { t, draft, set } = m;
  if (!draft) return null;
  return (
    <>
      <Select<boolean>
        label={t("Growth")}
        value={draft.GrowNaturally === true}
        options={[
          { value: false, label: t("Growth.PlaceOnly") },
          { value: true, label: t("Growth.Natural") },
        ]}
        onChange={(v) => set({ GrowNaturally: v })}
      />
      <div className={styles.hint}>{t(draft.GrowNaturally ? "Growth.NaturalHint" : "Growth.PlaceOnlyHint")}</div>
    </>
  );
};

/** Parking: one choice per design, Surface lots or an Underground garage (core ParkingMode), as a two-button
 * segmented control; the basement level count (Auto / 1-3) only shows for Underground. */
export const ParkingPicker = ({ m }: { m: EditorModel }) => {
  const { t, draft, setParking, setBasementLevels } = m;
  if (!draft) return null;
  if (isService(draft)) return <div className={styles.hint}>{t("Service.ParkingHint")}</div>;
  const mode = draft.ParkingMode ?? ParkingMode.Surface;
  const levels = (draft.BasementParking ?? -1) > 0 ? draft.BasementParking! : -1;
  const segment = (value: ParkingMode, label: string, tooltip: string) => (
    <Tooltip tooltip={tooltip}>
      <Button
        variant="flat"
        className={classNames(styles.segment, mode === value ? styles.segmentSelected : styles.segmentIdle)}
        onSelect={() => setParking(value)}
      >
        {label}
      </Button>
    </Tooltip>
  );
  return (
    <div className={styles.parkingPicker}>
      <div className={styles.field}>
        <div className={styles.fieldLabel}>{t("Parking")}</div>
        <div className={styles.segmented}>
          {segment(ParkingMode.Surface, t("Parking.Surface"), t("Parking.SurfaceTooltip"))}
          {segment(ParkingMode.Underground, t("Parking.Underground"), t("Parking.UndergroundTooltip"))}
        </div>
      </div>
      {mode === ParkingMode.Underground ? (
        <Tooltip tooltip={t("Basement.Tooltip")}>
          <div>
            <Select<number>
              label={t("Basement")}
              value={levels}
              options={[-1, 1, 2, 3].map((v) => ({ value: v, label: v < 0 ? t("Basement.Auto") : v === 1 ? t("Basement.Level1") : t("Basement.Levels", v) }))}
              onChange={(v) => setBasementLevels(v)}
            />
          </div>
        </Tooltip>
      ) : (
        <div className={styles.hint}>{t("Parking.SurfaceHint")}</div>
      )}
    </div>
  );
};

export const SeedRow = ({ m }: { m: EditorModel }) => {
  const { t, draft, set } = m;
  if (!draft) return null;
  return (
    <div className={styles.field}>
      <div className={styles.fieldLabel}>{t("Seed")}</div>
      <div className={classNames(styles.seed, styles.grow)}>{draft.Seed}</div>
      <Tooltip tooltip={t("ReseedTooltip")}>
        <Button variant="flat" className={styles.smallButton} onSelect={() => set({ Seed: randomSeed() })}>
          {t("Reseed")}
        </Button>
      </Tooltip>
    </div>
  );
};

const fmt = (n: number) => (n >= 10000 ? `${(n / 1000).toFixed(1)}k` : String(n));

/** Schematic drawing (fixed size) + one line per shown level (L1 / L3 / L5): floors, height, households or jobs, parking. */
export const PreviewCard = ({ preview, zone, parkingMode, service }: { preview: PreviewDto | null; zone: number; parkingMode?: number; service?: boolean }) => {
  const t = useT();
  if (service) return <ServicePreviewCard preview={preview} />;
  const underground = parkingMode === ParkingMode.Underground;
  const shown = (preview?.Levels ?? []).filter((l) => l.Level === 1 || l.Level === 3 || l.Level === 5);
  const basementTop = preview?.Levels?.find((l) => l.Level === 5)?.BasementParking ?? 0;
  return (
    <div className={styles.previewCard}>
      <Schematic preview={preview} service={service} />
      {shown.length > 0 && (
        <div className={styles.statsTable}>
          {shown.map((l) => (
            <div key={l.Level} className={styles.statsRow}>
              <span className={styles.statsLevel}>{t("Level", l.Level)}</span>
              <span>{t("Stats.Floors", l.Floors)}</span>
              <span className={styles.dim}>{`${l.HeightMeters.toFixed(0)} m`}</span>
              <span>{zone === ZoneKind.Residential || zone === ZoneKind.MixedUse ? t("Stats.Households", fmt(l.Households)) : t("Stats.Jobs", fmt(l.Jobs))}</span>
            </div>
          ))}
        </div>
      )}
      {preview && (
        <Tooltip tooltip={t(underground ? "Parking.UndergroundTooltip" : "ParkingSpotsTooltip")}>
          <div className={classNames(styles.parkingLine, (underground ? basementTop : preview.ParkingSpots) > 0 ? undefined : styles.dim)}>
            {underground
              ? basementTop > 0
                ? `${t("ParkingSpots")}: ${t("Parking.UndergroundLine", basementTop, preview.BasementLevels ?? 1)}`
                : t("Parking.UndergroundNone")
              : preview.ParkingSpots > 0
                ? `${t("ParkingSpots")}: ${t("Parking.SurfaceLine", preview.ParkingSpots)}`
                : t("ParkingSpotsShort")}
          </div>
        </Tooltip>
      )}
      {preview && !underground && (preview.RearParkingSpots ?? 0) > 0 && (
        <Tooltip tooltip={t("Parking.RearTooltip")}>
          <div className={classNames(styles.parkingLine, styles.dim)}>{t("Parking.RearLine", preview.RearParkingSpots ?? 0)}</div>
        </Tooltip>
      )}
    </div>
  );
};

/** Service designs: the schematic, one line for the building, then one line per scaled template figure (patrol cars,
 * MW, workers, upkeep, cost...). One text node per element (Gameface). */
const ServicePreviewCard = ({ preview }: { preview: PreviewDto | null }) => {
  const t = useT();
  const l1 = preview?.Levels?.find((l) => l.Level === 1);
  const stats = preview?.ServiceStats ?? [];
  return (
    <div className={styles.previewCard}>
      <Schematic preview={preview} service />
      {l1 && (
        <div className={styles.statsTable}>
          <div className={styles.statsRow}>
            <span>{t("Stats.Floors", l1.Floors)}</span>
            <span className={styles.dim}>{`${l1.HeightMeters.toFixed(0)} m`}</span>
            {preview?.ServiceTemplate ? <span className={styles.dim}>{t("Service.Scale", scalePercent(preview.ServiceRatio ?? 1))}</span> : null}
          </div>
          {stats.map((s) => (
            <div key={s.Key} className={styles.statsRow}>
              <span className={styles.serviceStatLabel}>{t(`Service.Stat.${s.Key}`)}</span>
              <span className={styles.serviceStatValue}>{s.Text}</span>
            </div>
          ))}
        </div>
      )}
    </div>
  );
};

export const WarningsList = ({ preview }: { preview: PreviewDto | null }) => {
  const t = useT();
  const warnings = preview?.Warnings ?? [];
  if (preview?.Error)
    return (
      <div className={styles.warningError}>{`${t("PreviewError")}: ${preview.Error}`}</div>
    );
  if (warnings.length === 0) return <div className={styles.dim}>{t("NoWarnings")}</div>;
  return (
    <>
      {warnings.map((w, i) => (
        <div key={i} className={styles.warning}>
          {hasEnglish(w) ? t(w) : w}
        </div>
      ))}
    </>
  );
};

/** A collapsible block (secondary options, details). `tourKey`: the AutoTest uiTour may open/close it. */
export const Collapsible = ({
  title,
  badge,
  defaultOpen,
  tourKey,
  children,
}: PropsWithChildren<{ title: string; badge?: ReactNode; defaultOpen?: boolean; tourKey?: string }>) => {
  const [open, setOpen] = useState(!!defaultOpen);
  const tour = useValue(uiTour$);
  const root = useRef<HTMLDivElement | null>(null);
  useEffect(() => {
    const st = parseTour(tour);
    if (!tourKey || !st.active) return; // normal play: the binding is "" and nothing changes
    const want = st.open.includes(tourKey);
    setOpen(want);
    if (want) revealInScroll(root.current);
  }, [tour]);
  return (
    <div className={styles.collapsible} ref={root}>
      <div className={styles.collapsibleHeader} onClick={() => setOpen(!open)}>
        <div className={classNames(styles.chevron, open && styles.chevronOpen)} />
        <div className={styles.collapsibleTitle}>{title}</div>
        {badge}
      </div>
      {open && <div className={styles.collapsibleBody}>{children}</div>}
    </div>
  );
};

/** Template scale in percent: one decimal below 10 % (small power plants are ~1-2 % of the vanilla lot). */
function scalePercent(ratio: number): number {
  const pct = ratio * 100;
  return pct < 10 ? Math.round(pct * 10) / 10 : Math.round(pct);
}
