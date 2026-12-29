import classNames from "classnames";
import { useValue } from "cs2/api";
import { Button, Panel, Scrollable, Tooltip } from "cs2/ui";
import { useEffect, useState } from "react";
import { deleteDesign, designs$, editDesign, editRequest$, newDesign, newRequest$, panelOpen$, ready$, saveDraft, setPanelOpen } from "bindings";
import { BuildMode, BuildPhase, buildTool$, startNewBuilding, stopBuildTool } from "buildTool";
import { CellFunction, MAX_DEPTH, MAX_WIDTH, MIN_DEPTH, MIN_WIDTH, ParkingMode, isLargeLot, isService, variantGroup } from "domain";
import { useT } from "l10n";
import { NewBuildingTab, PlaceTab } from "./BuildInCity";
import { PlotEditor, PlotPlaceTab } from "./PlotEditor";
import { plotTool$ } from "plotTool";
import { Collapsible, GrowthPicker, ParkingPicker, PreviewCard, SeedRow, WarningsList, ZonePickers, useEditorModel } from "./EditorParts";
import { GridPainter } from "./GridPainter";
import { LevelsStrip } from "./LevelsStrip";
import { LibraryList } from "./LibraryList";
import { Section } from "./Section";
import { SharePanel } from "./SharePanel";
import { StatusLine } from "./StatusLine";
import { parseTour, uiTour$ } from "tour";
import { Stepper } from "./Stepper";
import { TextField } from "./TextField";
import styles from "../Architecte.module.scss";

type Tab = "new" | "place" | "library";
const TABS: Tab[] = ["new", "place", "library"];
// Reopening the panel returns to the last tab.
let lastTab: Tab = "new";
/** Dev harness: open the panel on this tab. */
export const setInitialTab = (tab: string) => {
  if ((TABS as string[]).includes(tab)) lastTab = tab as Tab;
};

// Last EditRequest (C# OpenDesignEditor, e.g. the inspector's "Edit design") the panel has acted on.
let handledEditRequest = 0;
// Last NewRequest (a toolbar shortcut tile: New building with a service type) the panel has acted on.
let handledNewRequest = 0;

/** Mounted in "Game"; renders nothing while closed. */
export const ArchitectePanelHost = () => {
  const open = useValue(panelOpen$);
  const editRequest = useValue(editRequest$);
  const newRequest = useValue(newRequest$);
  // Requests made before this UI loaded (e.g. a UI reload) are old news.
  const [baseline] = useState(editRequest);
  const [newBaseline] = useState(newRequest);
  return open ? <ArchitectePanel editRequest={editRequest > baseline ? editRequest : 0} newRequest={newRequest > newBaseline ? newRequest : 0} /> : null;
};

const ArchitectePanel = ({ editRequest, newRequest }: { editRequest: number; newRequest: number }) => {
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
        {ready ? <Body editRequest={editRequest} newRequest={newRequest} /> : <div className={styles.notReady}>{t("NotReady")}</div>}
      </Panel>
    </div>
  );
};

const Body = ({ editRequest, newRequest }: { editRequest: number; newRequest: number }) => {
  const t = useT();
  const state = useValue(buildTool$);
  // Designing an Architecte plot: "new" is the plot editor, "place" builds a same-size design on it; no lot tool.
  const plot = useValue(plotTool$);
  const plotMode = plot.Editing;
  const pendingEdit = editRequest > handledEditRequest;
  const pendingNew = newRequest > handledNewRequest;
  const [tab, setTabState] = useState<Tab>(pendingEdit ? "library" : pendingNew ? "new" : lastTab);
  const [libraryEditing, setLibraryEditing] = useState(pendingEdit);

  const setTab = (next: Tab) => {
    lastTab = next;
    setTabState(next);
    if (next !== "library") setLibraryEditing(false);
    if (plotMode) return;
    // The lot tool belongs to the first two tabs; the library doesn't use it.
    if (next === "new") startNewBuilding();
    else if (next === "library" && state.Phase !== BuildPhase.Off) stopBuildTool();
    else if (next === "place" && state.Mode === BuildMode.New && state.Phase !== BuildPhase.Off) stopBuildTool();
  };

  // Opening the panel on "New building" starts picking straight away (not during the AutoTest uiTour: the
  // harness drives the tool itself).
  const tour = useValue(uiTour$);
  useEffect(() => {
    if (tab === "new" && state.Phase === BuildPhase.Off && !plotMode && !parseTour(tour).active) startNewBuilding();
  }, []);

  // C# asked for Library → Edit (the draft is already that design): no build tool there.
  useEffect(() => {
    if (editRequest <= handledEditRequest) return;
    handledEditRequest = editRequest;
    lastTab = "library";
    setTabState("library");
    setLibraryEditing(true);
    stopBuildTool(); // unconditional: a just-mounted "New building" tab may have started it this frame
  }, [editRequest]);

  // C# (a shortcut tile) asked for New building with a service type: the tool is already picking, the draft is set.
  useEffect(() => {
    if (newRequest <= handledNewRequest) return;
    handledNewRequest = newRequest;
    lastTab = "new";
    setTabState("new");
    setLibraryEditing(false);
  }, [newRequest]);

  // AutoTest uiTour: switch tabs without the tool side effects of a click (the harness sets the tool state).
  useEffect(() => {
    const want = parseTour(tour).tab;
    if (want && (TABS as string[]).includes(want) && want !== tab) {
      lastTab = want as Tab;
      setTabState(want as Tab);
      if (want !== "library") setLibraryEditing(false);
    }
  }, [tour]);

  return (
    <>
      <div className={styles.tabs}>
        {TABS.map((k) => (
          <div key={k} className={classNames(styles.tab, tab === k && styles.tabActive)} onClick={() => tab !== k && setTab(k)}>
            {t(plotMode && k === "new" ? "Tab.plot" : `Tab.${k}`)}
          </div>
        ))}
      </div>
      {tab === "new" && (plotMode ? <PlotEditor s={plot} /> : <NewBuildingTab state={state} />)}
      {tab === "place" && (plotMode ? <PlotPlaceTab s={plot} /> : <PlaceTab state={state} />)}
      {tab === "library" && <LibraryTab editing={libraryEditing} setEditing={setLibraryEditing} />}
    </>
  );
};

// ------------------------------------------------------------------ Library

const LibraryTab = ({ editing, setEditing }: { editing: boolean; setEditing: (editing: boolean) => void }) => {
  const t = useT();
  const designs = useValue(designs$);
  const m = useEditorModel();
  if (editing) return <DesignEditor onBack={() => setEditing(false)} />;
  return (
    <Scrollable className={styles.scroll} vertical>
      <div className={styles.libraryHeader}>
        <div className={classNames(styles.hint, styles.grow)}>{t("Library.Intro")}</div>
        <Tooltip tooltip={t("Library.NewTooltip")}>
          <Button
            variant="flat"
            className={styles.smallButton}
            onSelect={() => {
              newDesign();
              setEditing(true);
            }}
          >
            {t("Library.New")}
          </Button>
        </Tooltip>
      </div>
      <LibraryList
        designs={designs}
        currentId={m.draft?.Id ?? ""}
        styleName={m.styleName}
        onEdit={(id) => {
          editDesign(id);
          setEditing(true);
        }}
      />
      <Collapsible title={t("Section.Share")} tourKey="share">
        <SharePanel designId={m.draft?.Id ?? ""} />
      </Collapsible>
      <StatusLine />
      <div className={styles.scrollEnd} />
    </Scrollable>
  );
};

/** Full editor for a saved design (or a new template without a lot): any size, Save / Save as new / Delete. */
const DesignEditor = ({ onBack }: { onBack: () => void }) => {
  const m = useEditorModel();
  const { t, draft, preview, previewMatches, set, resize, paint, toggleGeometry, flush } = m;
  const [brush, setBrush] = useState<CellFunction>(CellFunction.Building);
  const [confirmDelete, setConfirmDelete] = useState(false);
  const designs = useValue(designs$);
  if (!draft) return <div className={styles.notReady}>…</div>;
  // The saved design registers for other game zones after this Save: its placed copies get rebuilt (C#
  // DesignMigrationSystem). Say so before the player presses Save.
  const stored = draft.Id ? designs.find((d) => d.Id === draft.Id) : undefined;
  const zoneChange = !!stored && !stored.ServiceType && !isService(draft) && variantGroup(stored.Zone, stored.Density) !== variantGroup(draft.Zone, draft.Density);
  const save = (asNew: boolean) => {
    flush();
    saveDraft(asNew);
  };
  return (
    <div className={styles.editorHost}>
      <Scrollable className={classNames(styles.scroll, styles.scrollAboveFooter)} vertical>
        <div className={styles.libraryHeader}>
          <Button variant="flat" className={styles.backButton} onSelect={onBack}>
            {`‹ ${t("Library.Back")}`}
          </Button>
          <div className={classNames(styles.hint, styles.grow)}>{draft.Id ? t("Library.EditingHint") : t("Unsaved")}</div>
        </div>
        <div className={styles.field}>
          <div className={styles.fieldLabel}>{t("Name")}</div>
          <TextField value={draft.Name} placeholder={t("NamePlaceholder")} className={styles.grow} onChange={(v) => set({ Name: v })} />
        </div>
        <div className={styles.row}>
          <Stepper label={t("Width")} value={draft.Width} min={MIN_WIDTH} max={MAX_WIDTH} suffix={t("Cells")} onChange={(w) => resize(w, draft.Depth)} />
          <Stepper label={t("Depth")} value={draft.Depth} min={MIN_DEPTH} max={MAX_DEPTH} suffix={t("Cells")} onChange={(dp) => resize(draft.Width, dp)} />
        </div>
        {draft.Id && <div className={styles.hint}>{t("Library.LotSizeHint")}</div>}
        <div className={classNames(styles.editorRow, isLargeLot(draft.Width, draft.Depth) && styles.editorRowStacked)}>
          <div className={styles.editorLeft}>
            <GridPainter
              width={draft.Width}
              depth={draft.Depth}
              cells={draft.Cells}
              resolved={previewMatches ? preview!.Cells : undefined}
              brush={brush}
              onBrushChange={setBrush}
              onPaint={paint}
              hideParking={draft.ParkingMode === ParkingMode.Underground}
              compact
            />
          </div>
          <div className={styles.editorRight}>
            <PreviewCard preview={previewMatches ? preview : null} zone={draft.Zone} parkingMode={draft.ParkingMode} service={isService(draft)} />
          </div>
        </div>
        <ZonePickers m={m} />
        {zoneChange && <div className={styles.hint}>{t("Library.ZoneChangeHint")}</div>}
        <ParkingPicker m={m} />
        <Collapsible title={t("Build.MoreOptions")} tourKey="more">
          <SeedRow m={m} />
          {!isService(draft) && <GrowthPicker m={m} />}
          {!isService(draft) && (
<Section title={t("Section.Levels")}>
            <LevelsStrip levels={preview?.Levels ?? []} surface={preview?.ParkingSpots ?? 0} parkingMode={draft.ParkingMode} geometryLevels={draft.GeometryLevels} onToggleGeometry={toggleGeometry} />
          </Section>
)}
          <Section title={t("Section.Warnings")}>
            <WarningsList preview={preview} />
          </Section>
        </Collapsible>
        <div className={styles.scrollEnd} />
      </Scrollable>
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
            onBack();
          }}
          onMouseLeave={() => setConfirmDelete(false)}
        >
          {confirmDelete ? t("ConfirmDelete") : t("Delete")}
        </Button>
        <StatusLine />
      </div>
    </div>
  );
};
