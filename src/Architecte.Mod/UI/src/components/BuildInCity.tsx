// "New building" and "Place existing" tabs: the lot tool's panel side.
import classNames from "classnames";
import { useValue } from "cs2/api";
import { Button, Scrollable, Tooltip } from "cs2/ui";
import { useEffect, useState } from "react";
import { designs$, draft$ } from "bindings";
import {
  BuildMode,
  BuildPhase,
  BuildToolDto,
  LotStatus,
  MAX_LOT_DEPTH,
  MIN_LOT_DEPTH,
  buildBack,
  buildDraft,
  canBuild,
  setLotDepth,
  startNewBuilding,
  startPlace,
  stopBuildTool,
} from "buildTool";
import { CellFunction, DesignSummaryDto, ParkingMode, isLargeLot, isService } from "domain";
import { useT } from "l10n";
import { Collapsible, GrowthPicker, ParkingPicker, PreviewCard, SeedRow, WarningsList, ZonePickers, useEditorModel } from "./EditorParts";
import { GridPainter } from "./GridPainter";
import { LevelsStrip } from "./LevelsStrip";
import { Stepper } from "./Stepper";
import { TextField } from "./TextField";
import base from "../Architecte.module.scss";
import styles from "./BuildInCity.module.scss";

const statusClass = (s: number) =>
  s === LotStatus.Ok ? styles.ok : s === LotStatus.Replace ? styles.replace : s === LotStatus.None ? styles.none : styles.bad;

// ------------------------------------------------------------------ shared bits

const Steps = ({ active }: { active: 1 | 2 | 3 }) => {
  const t = useT();
  return (
    <div className={styles.steps}>
      {[1, 2, 3].map((n) => (
        <div key={n} className={classNames(styles.step, n === active && styles.stepActive, n < active && styles.stepDone)}>
          <div className={styles.stepNumber}>{String(n)}</div>
          <div>{t(`Build.Step.${n}`)}</div>
        </div>
      ))}
    </div>
  );
};

/** Hovered / locked lot: colour swatch, size, what's on it now. */
const LotLine = ({ state, right }: { state: BuildToolDto; right?: JSX.Element }) => {
  const t = useT();
  const draft = useValue(draft$);
  // Service designs never zone their lot (Place existing hands them to the vanilla tool, so only New building sees them).
  const service = state.Mode === BuildMode.New && isService(draft);
  if (!state.HasLot) return <div className={classNames(styles.lotRow, styles.lotRowEmpty)}>{t(state.Mode === BuildMode.Place ? "Place.NoLot" : "Build.NoLot")}</div>;
  const locked = state.Phase === BuildPhase.Editing || state.Phase === BuildPhase.Building;
  return (
    <div className={styles.lotRow}>
      <div className={classNames(styles.swatch, locked && canBuild(state.Status) ? styles.locked : statusClass(state.Status))} />
      <div className={styles.lotMain}>
        <div className={styles.lotSize}>
          <div>{t("Build.LotSize", state.Width, state.Depth)}</div>
          <div className={classNames(base.dim, styles.lotZone)}>
            {`· ${service ? t("Build.ServiceLot") : state.Zone >= 0 ? `${t(`Zone.${state.Zone}`)} · ${t(`Density.${state.Density}`)}` : t("Build.Unzoned")}`}
          </div>
        </div>
        <div className={classNames(styles.lotStatus, statusClass(state.Status))}>{t(`Build.Status.${state.Status}`, state.Replace, state.Available)}</div>
      </div>
      {right}
    </div>
  );
};

/** Last tool message (built / failed / can't build) for a few seconds. */
export const Toast = ({ state }: { state: BuildToolDto }) => {
  const t = useT();
  const [hidden, setHidden] = useState(-1);
  const ok = state.MessageKey === "Build.Msg.Built" || state.MessageKey === "Build.Msg.Placing";
  useEffect(() => {
    if (!state.MessageKey) return;
    const id = window.setTimeout(() => setHidden(state.MessageSeq), ok ? 5000 : 9000);
    return () => window.clearTimeout(id);
  }, [state.MessageSeq]);
  if (!state.MessageKey || hidden === state.MessageSeq) return null;
  return <div className={classNames(styles.toast, ok ? styles.toastOk : styles.toastBad)}>{t(state.MessageKey, state.MessageDetail)}</div>;
};

// ------------------------------------------------------------------ New building

export const NewBuildingTab = ({ state }: { state: BuildToolDto }) => {
  const t = useT();
  const draft = useValue(draft$);
  const ours = state.Mode === BuildMode.New;
  const phase = ours ? state.Phase : BuildPhase.Off;
  if (phase === BuildPhase.Editing || phase === BuildPhase.Building) return <LotEditor state={state} />;
  return (
    <Scrollable className={base.scroll} vertical>
      <Steps active={1} />
      <Toast state={state} />
      {phase === BuildPhase.Off ? (
        <div className={styles.startCard}>
          <div className={styles.startText}>{t("Build.StartText")}</div>
          <Button variant="primary" className={styles.bigButton} onSelect={startNewBuilding}>
            {t("Build.PickLot")}
          </Button>
        </div>
      ) : (
        <>
          <LotLine state={state} />
          <div className={styles.depthRow}>
            <Stepper label={t("Build.LotDepth")} value={state.LotDepth} min={MIN_LOT_DEPTH} max={MAX_LOT_DEPTH} suffix={t("Cells")} onChange={setLotDepth} />
          </div>
          <div className={base.hint}>{t(state.Dragging ? "Build.DraggingHint" : "Build.DepthHint")}</div>
          <div className={styles.howTo}>
            <div className={styles.howToLine}>
              <span className={styles.key}>{t("Build.Key.Drag")}</span>
              <div className={styles.howToText}>{t("Build.How.Drag")}</div>
            </div>
            <div className={styles.howToLine}>
              <span className={styles.key}>{t("Build.Key.Right")}</span>
              <div className={styles.howToText}>{t("Build.How.Cancel")}</div>
            </div>
            <div className={base.hint}>{t(isService(draft) ? "Build.How.ServiceNoZoning" : "Build.How.NoZoning")}</div>
          </div>
        </>
      )}
      <div className={base.scrollEnd} />
    </Scrollable>
  );
};

/** The editor for the locked lot: size fixed by the lot, one Build button. */
const LotEditor = ({ state }: { state: BuildToolDto }) => {
  const m = useEditorModel();
  const { t, draft, preview, previewMatches, set, paint, toggleGeometry, flush } = m;
  const [brush, setBrush] = useState<CellFunction>(CellFunction.Building);
  const building = state.Phase === BuildPhase.Building;
  // The draft is preset to the lot by C# right after the lock; until then (a frame) it may have another size.
  const sized = !!draft && draft.Width === state.Width && draft.Depth === state.Depth;
  const warnings = preview?.Warnings?.length ?? 0;

  const build = () => {
    flush(); // triggers run in order: C# has the latest draft before it saves
    buildDraft();
  };

  return (
    <div className={base.editorHost}>
      <Scrollable className={classNames(base.scroll, base.scrollAboveFooter)} vertical>
        <Steps active={building ? 3 : 2} />
        <LotLine
          state={state}
          right={
            <Button variant="flat" className={base.smallButton} disabled={building} onSelect={buildBack}>
              {t("Build.ChangeLot")}
            </Button>
          }
        />
        {draft && sized ? (
          <>
            <div className={base.field}>
              <div className={base.fieldLabel}>{t("Name")}</div>
              <TextField value={draft.Name} placeholder={t("NamePlaceholder")} className={base.grow} onChange={(v) => set({ Name: v })} />
            </div>
            <div className={classNames(base.editorRow, isLargeLot(draft.Width, draft.Depth) && base.editorRowStacked)}>
              <div className={base.editorLeft}>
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
                <Tooltip tooltip={t("AutoLayoutTooltip")}>
                  <Button variant="flat" className={classNames(base.smallButton, styles.autoButton)} onSelect={() => set({ Cells: draft.Cells.map(() => CellFunction.Empty) })}>
                    {t("AutoLayout")}
                  </Button>
                </Tooltip>
              </div>
              <div className={base.editorRight}>
                <PreviewCard preview={previewMatches ? preview : null} zone={draft.Zone} parkingMode={draft.ParkingMode} service={isService(draft)} />
              </div>
            </div>
            <ZonePickers m={m} />
            <ParkingPicker m={m} />
            <Collapsible
              title={t("Build.MoreOptions")}
              tourKey="more"
              badge={warnings > 0 ? <div className={styles.badge}>{t("Build.WarningsN", warnings)}</div> : undefined}
            >
              <SeedRow m={m} />
              {!isService(draft) && <GrowthPicker m={m} />}
              {!isService(draft) && (
<><div className={styles.subTitle}>{t("Section.Levels")}</div>
              <LevelsStrip levels={preview?.Levels ?? []} surface={preview?.ParkingSpots ?? 0} parkingMode={draft.ParkingMode} geometryLevels={draft.GeometryLevels} onToggleGeometry={toggleGeometry} /></>
)}
              <div className={styles.subTitle}>{t("Section.Warnings")}</div>
              <WarningsList preview={preview} />
            </Collapsible>
          </>
        ) : (
          <div className={base.dim}>…</div>
        )}
        <div className={base.scrollEnd} />
      </Scrollable>
      <div className={styles.buildBar}>
        <Toast state={state} />
        <div className={styles.buildRow}>
          <div className={styles.buildHint}>{building ? t("Build.BuildingHint", state.BuildingName) : t("Build.BuildHint", state.Width, state.Depth)}</div>
          <Tooltip tooltip={t("Build.BuildTooltip")}>
            <Button variant="primary" className={styles.buildButton} disabled={building || !sized || !canBuild(state.Status)} onSelect={build}>
              {building ? t("Build.Building") : t("Build.Build")}
            </Button>
          </Tooltip>
        </div>
      </div>
    </div>
  );
};

// ------------------------------------------------------------------ Place existing

export const PlaceTab = ({ state }: { state: BuildToolDto }) => {
  const t = useT();
  const designs = useValue(designs$);
  const placing = state.Mode === BuildMode.Place && state.Phase !== BuildPhase.Off;
  return (
    <Scrollable className={base.scroll} vertical>
      <Toast state={state} />
      {placing ? (
        <>
          <div className={styles.placingCard}>
            <div className={styles.placingThumb}>{state.PlaceThumb ? <img src={state.PlaceThumb} /> : <div className={styles.thumbEmpty} />}</div>
            <div className={styles.lotMain}>
              <div className={styles.placingLabel}>{t("Place.Placing")}</div>
              <div className={styles.cardName}>{state.PlaceName || t("NamePlaceholder")}</div>
              <div className={base.dim}>{t("Build.LotSize", state.PlaceWidth, state.PlaceDepth)}</div>
            </div>
            <Button variant="flat" className={base.smallButton} onSelect={stopBuildTool}>
              {t("Place.Other")}
            </Button>
          </div>
          <LotLine state={state} />
          <div className={styles.howTo}>
            <div className={styles.howToLine}>
              <span className={styles.key}>{t("Build.Key.Click")}</span>
              <div className={styles.howToText}>{t("Place.How.Click")}</div>
            </div>
            <div className={styles.howToLine}>
              <span className={styles.key}>{t("Build.Key.Right")}</span>
              <div className={styles.howToText}>{t("Place.How.Stop")}</div>
            </div>
          </div>
        </>
      ) : (
        <>
          <div className={classNames(base.hint, styles.placeIntro)}>{t("Place.Intro")}</div>
          {designs.length === 0 ? <div className={base.dim}>{t("LibraryEmpty")}</div> : <DesignCards designs={designs} />}
        </>
      )}
      <div className={base.scrollEnd} />
    </Scrollable>
  );
};

const DesignCards = ({ designs }: { designs: DesignSummaryDto[] }) => {
  const t = useT();
  return (
    <div className={styles.cards}>
      {designs.map((d) => (
        <Tooltip key={d.Id} tooltip={t("Place.CardTooltip")}>
          <div className={styles.card} onClick={() => startPlace(d.Id)}>
            <div className={styles.thumb}>{d.Thumb ? <img src={d.Thumb} /> : <div className={styles.thumbEmpty} />}</div>
            <div className={styles.cardName}>{d.Name || t("NamePlaceholder")}</div>
            <div className={base.dim}>{`${d.Width} × ${d.Depth} · ${d.ServiceType ? `${t("Zone.Service")} · ${t(`Service.${d.ServiceType}`)}` : `${t(`Zone.${d.Zone}`)} · ${t(`Density.${d.Density}`)}`}`}</div>
          </div>
        </Tooltip>
      ))}
    </div>
  );
};
