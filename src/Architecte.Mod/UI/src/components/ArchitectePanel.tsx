import classNames from "classnames";
import { useValue } from "cs2/api";
import { Button, Panel, Scrollable, Tooltip } from "cs2/ui";
import { useMemo, useState } from "react";
import { deleteDesign, designs$, newDesign, panelOpen$, preview$, ready$, saveDraft, setPanelOpen, styles$ } from "bindings";
import {
  CellFunction,
  Density,
  DraftDto,
  MAX_DEPTH,
  MAX_WIDTH,
  MIN_DEPTH,
  MIN_WIDTH,
  ZoneKind,
  randomSeed,
  resizeCells,
} from "domain";
import { hasEnglish, useT } from "l10n";
import { GridPainter } from "./GridPainter";
import { LevelsStrip } from "./LevelsStrip";
import { LibraryList } from "./LibraryList";
import { Section } from "./Section";
import { Select, SelectOption } from "./Select";
import { SharePanel } from "./SharePanel";
import { StatusLine } from "./StatusLine";
import { Stepper } from "./Stepper";
import { TextField } from "./TextField";
import { useDraft } from "./useDraft";
import { BuildInCityLauncher, BuildInCityView } from "./BuildInCity";
import { BuildPhase, buildTool$ } from "buildTool";
import styles from "../Architecte.module.scss";

const ZONES = [ZoneKind.Residential, ZoneKind.Commercial, ZoneKind.Office, ZoneKind.Industrial, ZoneKind.MixedUse];
const DENSITIES = [Density.Low, Density.Medium, Density.High];

/** Mounted in "Game"; renders nothing while closed. */
export const ArchitectePanelHost = () => {
  const open = useValue(panelOpen$);
  return open ? <ArchitectePanel /> : null;
};

const ArchitectePanel = () => {
  const t = useT();
  const ready = useValue(ready$);
  return (
    <div className={styles.panelHost}>
      <Panel
        className={styles.panel}
        contentClassName={styles.panelContent}
        header={<div className={styles.panelTitle}>{t("Title")}</div>}
        onClose={() => setPanelOpen(false)}
      >
        {ready ? <Body /> : <div className={styles.notReady}>{t("NotReady")}</div>}
      </Panel>
    </div>
  );
};

/** The editor, or the "Build in city" view while that tool is active. */
const Body = () => {
  const buildTool = useValue(buildTool$);
  return buildTool && buildTool.Phase !== BuildPhase.Off ? <BuildInCityView state={buildTool} /> : <Editor />;
};

const Editor = () => {
  const t = useT();
  const { draft, update, flush } = useDraft();
  const preview = useValue(preview$);
  const designs = useValue(designs$);
  const styleList = useValue(styles$);
  const [brush, setBrush] = useState<CellFunction>(CellFunction.Building);
  const [confirmDelete, setConfirmDelete] = useState(false);

  const styleName = useMemo(() => {
    const names = new Map(styleList.map((s) => [s.Id, s.Name]));
    return (id: string) => (hasEnglish(`Style.${id}`) ? t(`Style.${id}`) : names.get(id) || id);
  }, [styleList, t]);

  if (!draft) return <div className={styles.notReady}>…</div>;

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
  const save = (asNew: boolean) => {
    flush(); // triggers are processed in order: C# has the latest draft before it saves.
    saveDraft(asNew);
  };

  const previewMatches = preview && preview.Width === draft.Width && preview.Depth === draft.Depth;
  const styleOptions: SelectOption<string>[] = styleList.map((s) => ({ value: s.Id, label: styleName(s.Id) }));
  if (!styleOptions.some((o) => o.value === draft.StyleId)) styleOptions.push({ value: draft.StyleId, label: styleName(draft.StyleId) });
  const warnings = preview?.Warnings ?? [];

  return (
    <Scrollable className={styles.scroll} vertical>
      <BuildInCityLauncher />
      <Section
        title={t("Section.Design")}
        right={
          <Button variant="flat" className={styles.smallButton} onSelect={newDesign}>
            {t("New")}
          </Button>
        }
      >
        <div className={styles.field}>
          <div className={styles.fieldLabel}>{t("Name")}</div>
          <TextField value={draft.Name} placeholder={t("NamePlaceholder")} className={styles.grow} onChange={(v) => set({ Name: v })} />
        </div>
        {!draft.Id && <div className={styles.hint}>{t("Unsaved")}</div>}
      </Section>

      <Section title={t("Section.Lot")}>
        <div className={styles.row}>
          <Stepper label={t("Width")} value={draft.Width} min={MIN_WIDTH} max={MAX_WIDTH} suffix={t("Cells")} onChange={(w) => resize(w, draft.Depth)} />
          <Stepper label={t("Depth")} value={draft.Depth} min={MIN_DEPTH} max={MAX_DEPTH} suffix={t("Cells")} onChange={(dp) => resize(draft.Width, dp)} />
        </div>
      </Section>

      <Section
        title={t("Section.Layout")}
        right={
          <Tooltip tooltip={t("AutoLayoutTooltip")}>
            <Button variant="flat" className={styles.smallButton} onSelect={() => set({ Cells: draft.Cells.map(() => CellFunction.Empty) })}>
              {t("AutoLayout")}
            </Button>
          </Tooltip>
        }
      >
        <GridPainter
          width={draft.Width}
          depth={draft.Depth}
          cells={draft.Cells}
          resolved={previewMatches ? preview!.Cells : undefined}
          brush={brush}
          onBrushChange={setBrush}
          onPaint={paint}
        />
        <div className={styles.field}>
          <div className={styles.fieldLabel}>{t("Seed")}</div>
          <div className={classNames(styles.seed, styles.grow)}>{draft.Seed}</div>
          <Tooltip tooltip={t("ReseedTooltip")}>
            <Button variant="flat" className={styles.smallButton} onSelect={() => set({ Seed: randomSeed() })}>
              {t("Reseed")}
            </Button>
          </Tooltip>
        </div>
      </Section>

      <Section title={t("Section.Zoning")}>
        <Select<number> label={t("Zone")} value={draft.Zone} options={ZONES.map((z) => ({ value: z, label: t(`Zone.${z}`) }))} onChange={(v) => set({ Zone: v })} />
        <Select<number>
          label={t("Density")}
          value={draft.Density}
          options={DENSITIES.map((d) => ({ value: d, label: t(`Density.${d}`) }))}
          onChange={(v) => set({ Density: v })}
        />
        <Select<string> label={t("Style")} value={draft.StyleId} options={styleOptions} onChange={(v) => set({ StyleId: v })} />
        {styleList.find((st) => st.Id === draft.StyleId)?.MassingToggle && (
          <Select<boolean>
            label={t("Massing")}
            value={draft.Stepped !== false}
            options={[
              { value: true, label: t(`Massing.Stepped.${draft.StyleId}`) },
              { value: false, label: t("Massing.Vertical") },
            ]}
            onChange={(v) => set({ Stepped: v })}
          />
        )}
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
      </Section>

      <Section title={t("Section.Preview")}>
        {preview?.Image ? (
          <img className={styles.previewImage} src={preview.Image} />
        ) : (
          <div className={styles.dim}>{t("PreviewNone")}</div>
        )}
        {preview && (
          <Tooltip tooltip={t("ParkingSpotsTooltip")}>
            <div className={preview.ParkingSpots > 0 ? undefined : styles.dim}>
              {preview.ParkingSpots > 0 ? `${t("ParkingSpots")}: ${preview.ParkingSpots}` : t("ParkingSpotsNone")}
            </div>
          </Tooltip>
        )}
      </Section>

      <Section title={t("Section.Levels")}>
        <LevelsStrip levels={preview?.Levels ?? []} geometryLevels={draft.GeometryLevels} onToggleGeometry={toggleGeometry} />
      </Section>

      <Section title={t("Section.Warnings")}>
        {preview?.Error ? (
          <div className={styles.warningError}>
            {t("PreviewError")}: {preview.Error}
          </div>
        ) : warnings.length === 0 ? (
          <div className={styles.dim}>{t("NoWarnings")}</div>
        ) : (
          warnings.map((w, i) => (
            <div key={i} className={styles.warning}>
              {hasEnglish(w) ? t(w) : w}
            </div>
          ))
        )}
      </Section>

      <div className={styles.actions}>
        <Tooltip tooltip={t("SaveTooltip")}>
          <Button variant="primary" className={styles.actionButton} onSelect={() => save(false)}>
            {t("Save")}
          </Button>
        </Tooltip>
        <Button variant="flat" className={styles.actionButton} disabled={!draft.Id} onSelect={() => save(true)}>
          {t("SaveAsNew")}
        </Button>
        <Button
          variant="flat"
          className={classNames(styles.actionButton, confirmDelete && styles.danger)}
          disabled={!draft.Id}
          onSelect={() => {
            if (!confirmDelete) return setConfirmDelete(true);
            setConfirmDelete(false);
            deleteDesign(draft.Id);
          }}
          onMouseLeave={() => setConfirmDelete(false)}
        >
          {confirmDelete ? t("ConfirmDelete") : t("Delete")}
        </Button>
        <StatusLine />
      </div>

      <Section title={t("Section.Library")}>
        <LibraryList designs={designs} currentId={draft.Id} styleName={styleName} />
      </Section>

      <Section title={t("Section.Share")}>
        <SharePanel designId={draft.Id} />
      </Section>
    </Scrollable>
  );
};
