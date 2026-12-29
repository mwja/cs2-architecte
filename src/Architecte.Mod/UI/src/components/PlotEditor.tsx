// The panel while it edits an Architecte plot's draft (inspector → "Design this plot"): the "new" tab becomes the plot
// editor (size locked to the plot, Build replaces the plot with the building), the "place" tab lists library designs
// of the same size that can be built on the plot. C# side: src/Architecte.Mod/Systems/Plots/PlotUISystem.cs.
import classNames from "classnames";
import { useValue } from "cs2/api";
import { Button, Scrollable, Tooltip } from "cs2/ui";
import { useEffect, useState } from "react";
import { designs$ } from "bindings";
import { CellFunction, ParkingMode, isLargeLot, isService } from "domain";
import { useT } from "l10n";
import { PlotToolDto, plotBuild, plotBuildDesign, plotStopEditing } from "plotTool";
import { Collapsible, GrowthPicker, ParkingPicker, PreviewCard, SeedRow, WarningsList, ZonePickers, useEditorModel } from "./EditorParts";
import { GridPainter } from "./GridPainter";
import { LevelsStrip } from "./LevelsStrip";
import { TextField } from "./TextField";
import base from "../Architecte.module.scss";
import styles from "./BuildInCity.module.scss";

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
                <div className={base.dim}>{`${d.Width} × ${d.Depth} · ${d.ServiceType ? `${t("Zone.Service")} · ${t(`Service.${d.ServiceType}`)}` : `${t(`Zone.${d.Zone}`)} · ${t(`Density.${d.Density}`)}`}`}</div>
              </div>
            </Tooltip>
          ))}
        </div>
      )}
      <div className={base.scrollEnd} />
    </Scrollable>
  );
};
