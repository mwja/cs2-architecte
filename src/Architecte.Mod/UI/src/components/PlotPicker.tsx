// Plot size picker (Zones menu → Architecte → "Architecte plot"), Platter-like: hover a W × D rectangle growing from
// the front-left corner (the road is at the bottom), click to pick; the last picked size stays outlined (and named
// under the size) while hovering. The vanilla placement tool then places a plot of that size and the editor opens
// for it. While placing, the card keeps the size grid open: clicking another size (or Ctrl / Alt + wheel in the world)
// swaps the plot being placed at once; when the panel's Place existing started it, the card names the design every
// placed plot is built as (fixed size, no grid).
// C# side: src/Architecte.Mod/Systems/Plots/PlotUISystem.cs and PlotPickerToolSystem.cs.
import classNames from "classnames";
import { useValue } from "cs2/api";
import { Button, Panel } from "cs2/ui";
import { Component, MouseEvent, ReactNode, useEffect, useState } from "react";
import { useT } from "l10n";
import { PlotFlow, PlotToolDto, plotClosePicker, plotPick, plotTool$ } from "plotTool";
import styles from "./PlotPicker.module.scss";

class Guard extends Component<{ children?: ReactNode }, { failed: boolean }> {
  state = { failed: false };
  static getDerivedStateFromError() { return { failed: true }; }
  componentDidCatch(e: unknown) { console.error("[Architecte] plot picker failed", e); }
  render() { return this.state.failed ? null : this.props.children; }
}

/** Mounted in "Game"; renders nothing unless the picker is open or plots are being placed. */
export const PlotPickerHost = () => (
  <Guard>
    <PlotPickerSwitch />
  </Guard>
);

const PlotPickerSwitch = () => {
  const s = useValue(plotTool$);
  if (s.Flow === PlotFlow.Picking || s.Flow === PlotFlow.Preparing) return <SizePicker s={s} />;
  if (s.Flow === PlotFlow.Placing) return <PlacingCard s={s} />;
  return null;
};

/** Message shown for a few seconds after it arrives (only failures matter here). */
const useRecentMessage = (s: PlotToolDto) => {
  const [hidden, setHidden] = useState(s.MessageSeq);
  useEffect(() => {
    const id = window.setTimeout(() => setHidden(s.MessageSeq), 8000);
    return () => window.clearTimeout(id);
  }, [s.MessageSeq]);
  return s.MessageKey === "Plot.Msg.Failed" && hidden !== s.MessageSeq ? s.MessageKey : "";
};

const SizePicker = ({ s }: { s: PlotToolDto }) => {
  const t = useT();
  const [hover, setHover] = useState<[number, number] | null>(null);
  const preparing = s.Flow === PlotFlow.Preparing;
  const message = useRecentMessage(s);
  const maxW = Math.max(1, s.MaxWidth);
  const maxD = Math.max(1, s.MaxDepth);
  const [w, d] = preparing ? [s.Width, s.Depth] : hover ?? [s.LastWidth, s.LastDepth];
  const hot = preparing || hover !== null;
  // The last picked size stays outlined under the hover, so a quick re-adjust starts from what was used before.
  const lastW = Math.max(0, s.LastWidth);
  const lastD = Math.max(0, s.LastDepth);
  const showLast = hot && lastW > 0 && lastD > 0 && (lastW !== w || lastD !== d);

  // Right-click anywhere on the picker closes it (in the world the tool's cancel does the same).
  const onContext = (e: MouseEvent) => {
    e.preventDefault();
    plotClosePicker();
  };
  const onDown = (e: MouseEvent) => {
    if (e.button === 2) {
      e.preventDefault();
      e.stopPropagation();
      plotClosePicker();
    }
  };

  return (
    <div className={styles.host} onContextMenu={onContext} onMouseDown={onDown}>
      <Panel className={styles.panel} header={<div className={styles.title}>{t("Plot.PickerTitle")}</div>} onClose={plotClosePicker}>
        <div className={styles.body}>
          <div className={styles.intro}>{t("Plot.PickerIntro")}</div>
          {s.ServiceType ? <div className={styles.intro}>{t("Plot.ForService", t(`Service.${s.ServiceType}`))}</div> : null}
          <SizeGrid
            maxW={maxW}
            maxD={maxD}
            w={w}
            d={d}
            hot={hot}
            lastW={lastW}
            lastD={lastD}
            showLast={showLast}
            onHover={preparing ? undefined : setHover}
            onPick={preparing ? undefined : plotPick}
          />
          <div className={hot ? styles.size : styles.sizeDim}>{t("Plot.SizeLabel", w, d, w * 8, d * 8)}</div>
          {showLast ? <div className={styles.lastLine}>{t("Plot.LastSizeLabel", lastW, lastD)}</div> : null}
          <div className={styles.hint}>{preparing ? t("Plot.Preparing") : hover ? t("Plot.ClickToPick") : t("Plot.LastSize")}</div>
          {message && <div className={styles.error}>{t(message, s.MessageDetail)}</div>}
        </div>
      </Panel>
    </div>
  );
};

interface SizeGridProps {
  maxW: number;
  maxD: number;
  /** The highlighted size. */
  w: number;
  d: number;
  /** Highlight as hovered / being prepared (else as the last / current size). */
  hot: boolean;
  /** Outlined size under the highlight (the last picked, or the size being placed). */
  lastW: number;
  lastD: number;
  showLast: boolean;
  /** Absent = not interactive. */
  onHover?: (size: [number, number] | null) => void;
  onPick?: (w: number, d: number) => void;
}

/** The W × D grid growing from the front-left corner, with the "Back" label above and the road below. */
const SizeGrid = ({ maxW, maxD, w, d, hot, lastW, lastD, showLast, onHover, onPick }: SizeGridProps) => {
  const t = useT();
  const rows = [];
  for (let z = maxD - 1; z >= 0; z--) {
    const cells = [];
    for (let x = 0; x < maxW; x++) {
      const inside = x < w && z < d;
      const inLast = x < lastW && z < lastD;
      cells.push(
        <div
          key={x}
          className={classNames(
            styles.cell,
            inside ? (hot ? styles.hot : styles.last) : hot && inLast && styles.lastGhost,
            inside && showLast && inLast && styles.hotLast,
            x === 0 && z === 0 && styles.anchor
          )}
          onMouseEnter={() => onHover?.([x + 1, z + 1])}
          onMouseDown={(e) => {
            if (e.button !== 0 || !onPick) return;
            e.preventDefault();
            e.stopPropagation();
            onPick(x + 1, z + 1);
          }}
        />
      );
    }
    rows.push(
      <div key={z} className={styles.row}>
        {cells}
      </div>
    );
  }
  return (
    <>
      <div className={styles.edgeLabel}>{t("Plot.Back")}</div>
      <div className={styles.grid} onMouseLeave={() => onHover?.(null)}>
        {rows}
      </div>
      <div className={styles.road} style={{ width: `${maxW * 24 + 4}rem` }}>
        <div className={styles.roadMarks}>
          {[0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10].map((i) => (
            <div key={i} className={styles.dash} />
          ))}
        </div>
        <div className={styles.roadLabel}>{t("Plot.RoadSide")}</div>
      </div>
    </>
  );
};

/** Placing plain plots: the size grid stays open; clicking a size (or Ctrl / Alt + wheel in the world) changes the
 * plot being placed at once, without going back to the picker. */
const PlacingGrid = ({ s }: { s: PlotToolDto }) => {
  const t = useT();
  const [hover, setHover] = useState<[number, number] | null>(null);
  const maxW = Math.max(1, s.MaxWidth);
  const maxD = Math.max(1, s.MaxDepth);
  const [w, d] = hover ?? [s.Width, s.Depth];
  const showLast = hover !== null && (w !== s.Width || d !== s.Depth);
  return (
    <div className={styles.placingGrid}>
      <SizeGrid
        maxW={maxW}
        maxD={maxD}
        w={w}
        d={d}
        hot={hover !== null}
        lastW={s.Width}
        lastD={s.Depth}
        showLast={showLast}
        onHover={setHover}
        onPick={(pw, pd) => (pw !== s.Width || pd !== s.Depth) && plotPick(pw, pd)}
      />
      <div className={hover ? styles.size : styles.sizeDim}>{t("Plot.SizeLabel", w, d, w * 8, d * 8)}</div>
      <div className={styles.hint}>{hover ? t("Plot.ClickToResize") : s.Resizing ? t("Plot.Preparing") : t("Plot.ResizeHint")}</div>
    </div>
  );
};

const PlacingCard = ({ s }: { s: PlotToolDto }) => {
  const t = useT();
  const design = !!s.PlaceId;
  return (
    <div className={styles.host}>
      <Panel className={styles.panel} header={<div className={styles.title}>{t(design ? "Place.Title" : "Plot.PickerTitle")}</div>} onClose={plotClosePicker}>
        <div className={styles.placing}>
          {design ? (
            <div className={styles.placingDesign}>
              {s.PlaceThumb ? <img className={styles.placingThumb} src={s.PlaceThumb} /> : null}
              <div className={styles.placingTitle}>{t("Place.Placing", s.PlaceName || t("NamePlaceholder"), s.Width, s.Depth)}</div>
            </div>
          ) : (
            <div className={styles.placingTitle}>{t("Plot.Placing", s.Width, s.Depth, s.Width * 8, s.Depth * 8)}</div>
          )}
          {s.ServiceType && !design ? <div className={styles.placingLine}>{t("Plot.ForService", t(`Service.${s.ServiceType}`))}</div> : null}
          {!design && <PlacingGrid s={s} />}
          <div className={styles.keys}>
            <KeyRow k={t("Build.Key.Click")} text={t(design ? "Place.How.Click" : "Plot.How.Place")} />
            <KeyRow k={t("Build.Key.Right")} text={t("Plot.How.Rotate")} />
            {!design && <KeyRow k={t("Plot.Key.CtrlWheel")} text={t("Plot.How.Depth")} />}
            {!design && <KeyRow k={t("Plot.Key.AltWheel")} text={t("Plot.How.Width")} />}
            <KeyRow k={t("Plot.Key.Esc")} text={t(design ? "Place.How.Stop" : "Plot.How.Back")} />
          </div>
          <div className={styles.placingLine}>{t(design ? "Place.How.Built" : "Plot.How.Design")}</div>
          {design && s.MessageKey === "Plot.Msg.BuildFailed" ? <div className={styles.error}>{t(s.MessageKey, s.MessageDetail)}</div> : null}
          <div className={styles.buttons}>
            <Button variant="primary" className={styles.button} onSelect={plotClosePicker}>
              {t(design ? "Place.Done" : "Plot.Done")}
            </Button>
          </div>
        </div>
      </Panel>
    </div>
  );
};

const KeyRow = ({ k, text }: { k: string; text: string }) => (
  <div className={styles.keyRow}>
    <div className={styles.key}>{k}</div>
    <div className={styles.keyText}>{text}</div>
  </div>
);
