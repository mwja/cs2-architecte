// Plot size picker (Zones menu → Architecte → "Architecte plot"), Platter-like: hover a W × D rectangle growing from
// the front-left corner (the road is at the bottom), click to pick; the last picked size stays outlined (and named
// under the size) while hovering. The vanilla placement tool then places a plot of that size and the editor opens
// for it. While placing, a small card with the size and how to go back; when the panel's Place existing started it, the
// card names the design every placed plot is built as.
// C# side: src/Architecte.Mod/Systems/Plots/PlotUISystem.cs and PlotPickerToolSystem.cs.
import classNames from "classnames";
import { useValue } from "cs2/api";
import { Button, Panel } from "cs2/ui";
import { Component, MouseEvent, ReactNode, useEffect, useState } from "react";
import { useT } from "l10n";
import { PlotFlow, PlotToolDto, plotChangeSize, plotClosePicker, plotPick, plotTool$ } from "plotTool";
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
          onMouseEnter={() => !preparing && setHover([x + 1, z + 1])}
          onMouseDown={(e) => {
            if (e.button !== 0 || preparing) return;
            e.preventDefault();
            e.stopPropagation();
            plotPick(x + 1, z + 1);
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
    <div className={styles.host} onContextMenu={onContext} onMouseDown={onDown}>
      <Panel className={styles.panel} header={<div className={styles.title}>{t("Plot.PickerTitle")}</div>} onClose={plotClosePicker}>
        <div className={styles.body}>
          <div className={styles.intro}>{t("Plot.PickerIntro")}</div>
          {s.ServiceType ? <div className={styles.intro}>{t("Plot.ForService", t(`Service.${s.ServiceType}`))}</div> : null}
          <div className={styles.edgeLabel}>{t("Plot.Back")}</div>
          <div className={styles.grid} onMouseLeave={() => setHover(null)}>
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
          <div className={hot ? styles.size : styles.sizeDim}>{t("Plot.SizeLabel", w, d, w * 8, d * 8)}</div>
          {showLast ? <div className={styles.lastLine}>{t("Plot.LastSizeLabel", lastW, lastD)}</div> : null}
          <div className={styles.hint}>{preparing ? t("Plot.Preparing") : hover ? t("Plot.ClickToPick") : t("Plot.LastSize")}</div>
          {message && <div className={styles.error}>{t(message, s.MessageDetail)}</div>}
        </div>
      </Panel>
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
          <div className={styles.keys}>
            <KeyRow k={t("Build.Key.Click")} text={t(design ? "Place.How.Click" : "Plot.How.Place")} />
            <KeyRow k={t("Build.Key.Right")} text={t("Plot.How.Rotate")} />
            <KeyRow k={t("Plot.Key.Esc")} text={t(design ? "Place.How.Stop" : "Plot.How.Back")} />
          </div>
          <div className={styles.placingLine}>{t(design ? "Place.How.Built" : "Plot.How.Design")}</div>
          {design && s.MessageKey === "Plot.Msg.BuildFailed" ? <div className={styles.error}>{t(s.MessageKey, s.MessageDetail)}</div> : null}
          <div className={styles.buttons}>
            {!design && (
              <Button variant="flat" className={styles.button} onSelect={plotChangeSize}>
                {t("Plot.ChangeSize")}
              </Button>
            )}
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
