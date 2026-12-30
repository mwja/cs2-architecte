// The panel's "New building" and "Place existing" tabs. Every building stands on an Architecte plot:
// - not editing a plot: "new" opens the plot size picker; "place" lists the library, a card places plots of that
//   design's size which are built as it right away (service designs: the game's own building tool);
// - editing a plot's draft (after placing it, or inspector → "Design this plot"): "new" is the plot editor (size locked
//   to the plot, Build replaces the plot with the building), "place" lists library designs of the same size that can be
//   built on the plot. C# side: src/Architecte.Mod/Systems/Plots/PlotUISystem.cs.
import classNames from "classnames";
import { useValue } from "cs2/api";
import { Button, Scrollable, Tooltip } from "cs2/ui";
import { useEffect, useState } from "react";
import { designs$ } from "bindings";
import { CellFunction, DesignSummaryDto, ParkingMode, isLargeLot, isService } from "domain";
import { useT } from "l10n";
import { PlotToolDto, plotBuild, plotBuildDesign, plotOpenPicker, plotPlaceDesign, plotStopEditing } from "plotTool";
import { Collapsible, ColorsPicker, GrowthPicker, ParkingPicker, PreviewCard, SeedRow, WarningsList, ZonePickers, useEditorModel } from "./EditorParts";
import { GridPainter } from "./GridPainter";
import { LevelsStrip } from "./LevelsStrip";
import { TextField } from "./TextField";
import base from "../Architecte.module.scss";
import styles from "./PlotPanels.module.scss";

/** Plot build result / problem for a few seconds. */
const PlotToast = ({ s }: { s: PlotToolDto }) => {
  const t = useT();
  const [hidden, setHidden] = useState(-1);
  const ok = s.MessageKey === "Plot.Msg.Building" || s.MessageKey === "Plot.Msg.Built";
  useEffect(() => {
    if (!s.MessageKey) return;
    const id = window.setTimeout(() => setHidden(s.MessageSeq), ok ? 5000 : 9000);
    return () => window.clearTimeout(id);
  }, [s.MessageSeq]);
  if (!s.MessageKey || hidden === s.MessageSeq || s.MessageKey === "Plot.Msg.Failed" && !s.Editing) return null;
  return <div className={classNames(styles.toast, ok ? styles.toastOk : styles.toastBad)}>{t(s.MessageKey, s.MessageDetail)}</div>;
};

/** Header row: which plot is being designed, and a way out. */
const PlotLine = ({ s }: { s: PlotToolDto }) => {
  const t = useT();
  return (
    <div className={styles.lotRow}>
      <div className={classNames(styles.swatch, styles.locked)} />
      <div className={styles.lotMain}>
        <div className={styles.lotSize}>
          <div>{t("Plot.EditingTitle", s.EditWidth, s.EditDepth)}</div>
        </div>
        <div className={classNames(styles.lotStatus, base.dim)}>{t("Plot.SizeLabel", s.EditWidth, s.EditDepth, s.EditWidth * 8, s.EditDepth * 8)}</div>
      </div>
      <Tooltip tooltip={t("Plot.CloseTooltip")}>
        <Button variant="flat" className={base.smallButton} disabled={s.Building} onSelect={plotStopEditing}>
          {t("Plot.StopEditing")}
        </Button>
      </Tooltip>
    </div>
  );
};

export const PlotEditor = ({ s }: { s: PlotToolDto }) => {
  const m = useEditorModel();
  const { t, draft, preview, previewMatches, set, paint, toggleGeometry, flush } = m;
  const [brush, setBrush] = useState<CellFunction>(CellFunction.Building);
  const building = s.Building;
  const sized = !!draft && draft.Width === s.EditWidth && draft.Depth === s.EditDepth;
  const warnings = preview?.Warnings?.length ?? 0;

  const build = () => {
    flush(); // triggers run in order: C# has the latest draft before it builds
    plotBuild();
  };

  return (
    <div className={base.editorHost}>
      <Scrollable className={classNames(base.scroll, base.scrollAboveFooter)} vertical>
        <PlotLine s={s} />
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
                  serviceType={isService(draft) ? draft.ServiceType : ""}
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
              <ColorsPicker m={m} />
              {!isService(draft) && <div className={styles.subTitle}>{t("Section.Levels")}</div>}
              {!isService(draft) && (
                <LevelsStrip levels={preview?.Levels ?? []} surface={preview?.ParkingSpots ?? 0} parkingMode={draft.ParkingMode} geometryLevels={draft.GeometryLevels} onToggleGeometry={toggleGeometry} />
              )}
              <div className={styles.subTitle}>{t("Section.Warnings")}</div>
              <WarningsList preview={preview} />
            </Collapsible>
            <div className={base.hint}>{t("Plot.SavedHint")}</div>
          </>
        ) : (
          <div className={base.dim}>…</div>
        )}
        <div className={base.scrollEnd} />
      </Scrollable>
      <div className={styles.buildBar}>
        <PlotToast s={s} />
        <div className={styles.buildRow}>
          <div className={styles.buildHint}>{building ? t("Build.BuildingHint", s.BuildingName) : t("Plot.BuildHint", s.EditWidth, s.EditDepth)}</div>
          <Tooltip tooltip={t("Plot.BuildTooltip")}>
            <Button variant="primary" className={styles.buildButton} disabled={building || !sized} onSelect={build}>
              {building ? t("Build.Building") : t("Build.Build")}
            </Button>
          </Tooltip>
        </div>
      </div>
    </div>
  );
};

/** Place existing while a plot is being designed: library designs of exactly the plot's size, built on it. */
export const PlotPlaceTab = ({ s }: { s: PlotToolDto }) => {
  const t = useT();
  const designs = useValue(designs$);
  const fitting = designs.filter((d) => d.Width === s.EditWidth && d.Depth === s.EditDepth);
  return (
    <Scrollable className={base.scroll} vertical>
      <PlotLine s={s} />
      <PlotToast s={s} />
      <div className={classNames(base.hint, styles.placeIntro)}>{t("Plot.PlaceIntro", s.EditWidth, s.EditDepth)}</div>
      {fitting.length === 0 ? (
        <div className={base.dim}>{t("Plot.PlaceNone", s.EditWidth, s.EditDepth)}</div>
      ) : (
        <div className={styles.cards}>
          {fitting.map((d) => (
            <Tooltip key={d.Id} tooltip={t("Plot.PlaceCardTooltip")}>
              <div className={classNames(styles.card, s.Building && styles.cardDisabled)} onClick={() => !s.Building && plotBuildDesign(d.Id)}>
                <div className={styles.thumb}>{d.Thumb ? <img src={d.Thumb} /> : <div className={styles.thumbEmpty} />}</div>
                <div className={styles.cardName}>{d.Name || t("NamePlaceholder")}</div>
                <div className={base.dim}>{cardLine(t, d)}</div>
              </div>
            </Tooltip>
          ))}
        </div>
      )}
      <div className={base.scrollEnd} />
    </Scrollable>
  );
};

const cardLine = (t: ReturnType<typeof useT>, d: DesignSummaryDto) =>
  `${d.Width} × ${d.Depth} · ${d.ServiceType ? `${t("Zone.Service")} · ${t(`Service.${d.ServiceType}`)}` : `${t(`Zone.${d.Zone}`)} · ${t(`Density.${d.Density}`)}`}`;

/** New building without a plot: the way in is the plot size picker (the same one as Zones menu → Architecte). */
export const NewBuildingStart = () => {
  const t = useT();
  return (
    <Scrollable className={base.scroll} vertical>
      <div className={styles.startCard}>
        <div className={styles.startText}>{t("New.StartText")}</div>
        <Button variant="primary" className={styles.bigButton} onSelect={plotOpenPicker}>
          {t("New.PickSize")}
        </Button>
      </div>
      <div className={base.hint}>{t("New.ZonesHint")}</div>
      <div className={base.hint}>{t("New.ServicesHint")}</div>
      <div className={base.scrollEnd} />
    </Scrollable>
  );
};

/** Place existing without a plot: a card places plots of the design's size, each one built as that design. */
export const PlaceExistingTab = ({ s }: { s: PlotToolDto }) => {
  const t = useT();
  const designs = useValue(designs$);
  return (
    <Scrollable className={base.scroll} vertical>
      <PlotToast s={s} />
      <div className={classNames(base.hint, styles.placeIntro)}>{t("Place.Intro")}</div>
      {designs.length === 0 ? (
        <div className={base.dim}>{t("LibraryEmpty")}</div>
      ) : (
        <div className={styles.cards}>
          {designs.map((d) => (
            <Tooltip key={d.Id} tooltip={t(d.ServiceType ? "Place.ServiceCardTooltip" : "Place.CardTooltip")}>
              <div className={styles.card} onClick={() => plotPlaceDesign(d.Id)}>
                <div className={styles.thumb}>{d.Thumb ? <img src={d.Thumb} /> : <div className={styles.thumbEmpty} />}</div>
                <div className={styles.cardName}>{d.Name || t("NamePlaceholder")}</div>
                <div className={base.dim}>{cardLine(t, d)}</div>
              </div>
            </Tooltip>
          ))}
        </div>
      )}
      <div className={base.scrollEnd} />
    </Scrollable>
  );
};
