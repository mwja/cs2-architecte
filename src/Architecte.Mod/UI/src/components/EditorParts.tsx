// Pieces shared by the lot editor (New building) and the library editor (Library → Edit).
import classNames from "classnames";
import { useValue } from "cs2/api";
import { Button, Tooltip } from "cs2/ui";
import { PropsWithChildren, ReactNode, useEffect, useMemo, useRef, useState } from "react";
import { preview$, styles$ } from "bindings";
import { CellFunction, Density, DraftDto, PreviewDto, ZoneKind, randomSeed, resizeCells } from "domain";
import { hasEnglish, useT } from "l10n";
import { parseTour, uiTour$ } from "tour";
import { Select, SelectOption } from "./Select";
import { useDraft } from "./useDraft";
import styles from "../Architecte.module.scss";

export const ZONES = [ZoneKind.Residential, ZoneKind.Commercial, ZoneKind.Office, ZoneKind.Industrial, ZoneKind.MixedUse];
export const DENSITIES = [Density.Low, Density.Medium, Density.High];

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

  const previewMatches = !!(draft && preview && preview.Width === draft.Width && preview.Depth === draft.Depth);
  return { t, draft, update, flush, preview, previewMatches, styleList, styleName, set, resize, paint, toggleGeometry };
}

export type EditorModel = ReturnType<typeof useEditorModel>;

/** Zone, density, style and (when the style has one) massing, two per row. */
export const ZonePickers = ({ m }: { m: EditorModel }) => {
  const { t, draft, styleList, styleName, set } = m;
  if (!draft) return null;
  const styleOptions: SelectOption<string>[] = styleList.map((s) => ({ value: s.Id, label: styleName(s.Id) }));
  if (!styleOptions.some((o) => o.value === draft.StyleId)) styleOptions.push({ value: draft.StyleId, label: styleName(draft.StyleId) });
  const massing = styleList.find((st) => st.Id === draft.StyleId)?.MassingToggle;
  return (
    <div className={styles.pickers}>
      <div className={styles.pickerCol}>
        <Select<number> label={t("Zone")} value={draft.Zone} options={ZONES.map((z) => ({ value: z, label: t(`Zone.${z}`) }))} onChange={(v) => set({ Zone: v })} />
        <Select<string> label={t("Style")} value={draft.StyleId} options={styleOptions} onChange={(v) => set({ StyleId: v })} />
      </div>
      <div className={styles.pickerCol}>
        <Select<number> label={t("Density")} value={draft.Density} options={DENSITIES.map((d) => ({ value: d, label: t(`Density.${d}`) }))} onChange={(v) => set({ Density: v })} />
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
        ) : (
          <div className={styles.pickerPlaceholder} />
        )}
      </div>
    </div>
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

/** Basement parking: Auto / Off / 1-3 levels (StyleOptions basementParking). */
export const BasementPicker = ({ m }: { m: EditorModel }) => {
  const { t, draft, set } = m;
  if (!draft) return null;
  const value = draft.BasementParking ?? -1;
  return (
    <Tooltip tooltip={t("Basement.Tooltip")}>
      <div>
        <Select<number>
          label={t("Basement")}
          value={value}
          options={[-1, 0, 1, 2, 3].map((v) => ({ value: v, label: v < 0 ? t("Basement.Auto") : v === 0 ? t("Basement.Off") : v === 1 ? t("Basement.Level1") : t("Basement.Levels", v) }))}
          onChange={(v) => set({ BasementParking: v })}
        />
      </div>
    </Tooltip>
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

/** Rendered preview + one line per shown level (L1 / L3 / L5): floors, height, households or jobs, parking. */
export const PreviewCard = ({ preview, zone }: { preview: PreviewDto | null; zone: number }) => {
  const t = useT();
  const shown = (preview?.Levels ?? []).filter((l) => l.Level === 1 || l.Level === 3 || l.Level === 5);
  const basementTop = preview?.Levels?.find((l) => l.Level === 5)?.BasementParking ?? 0;
  return (
    <div className={styles.previewCard}>
      {preview?.Image ? <img className={styles.previewImage} src={preview.Image} /> : <div className={styles.previewEmpty}>{t("PreviewNone")}</div>}
      {shown.length > 0 && (
        <div className={styles.statsTable}>
          {shown.map((l) => (
            <div key={l.Level} className={styles.statsRow}>
              <span className={styles.statsLevel}>{t("Level", l.Level)}</span>
              <span>{t("Stats.Floors", l.Floors)}</span>
              <span className={styles.dim}>{l.HeightMeters.toFixed(0)} m</span>
              <span>{zone === ZoneKind.Residential || zone === ZoneKind.MixedUse ? t("Stats.Households", fmt(l.Households)) : t("Stats.Jobs", fmt(l.Jobs))}</span>
            </div>
          ))}
        </div>
      )}
      {preview && (
        <Tooltip tooltip={t("ParkingSpotsTooltip")}>
          <div className={classNames(styles.parkingLine, preview.ParkingSpots > 0 || basementTop > 0 ? undefined : styles.dim)}>
            {preview.ParkingSpots > 0 || basementTop > 0
              ? `${t("ParkingSpots")}: ` +
                [preview.ParkingSpots > 0 ? String(preview.ParkingSpots) : "", basementTop > 0 ? t("Basement.Line", basementTop, preview.BasementLevels ?? 1) : ""].filter((x) => x).join(" + ")
              : t("ParkingSpotsShort")}
          </div>
        </Tooltip>
      )}
    </div>
  );
};

export const WarningsList = ({ preview }: { preview: PreviewDto | null }) => {
  const t = useT();
  const warnings = preview?.Warnings ?? [];
  if (preview?.Error)
    return (
      <div className={styles.warningError}>
        {t("PreviewError")}: {preview.Error}
      </div>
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
    if (want)
      window.setTimeout(() => {
        try {
          root.current?.scrollIntoView?.();
        } catch {
          /* not supported by Gameface: the section may need scrolling */
        }
      }, 50);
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
