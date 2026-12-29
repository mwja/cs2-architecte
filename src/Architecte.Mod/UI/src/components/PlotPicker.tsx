// Plot size picker (Zones menu → Architecte → "Architecte plot"), Platter-like: the W × D rectangle grows from the
// front-left corner (the road is at the bottom) to the cell under the cursor. Press and drag across the grid to size
// width and depth together, release to pick (a plain hover + click works too); the vanilla placement tool then places
// a plot of that size and the editor opens for it. While placing, a small card with the size and how to go back.
// C# side: src/Architecte.Mod/Systems/Plots/PlotUISystem.cs and PlotPickerToolSystem.cs.
import classNames from "classnames";
import { useValue } from "cs2/api";
import { Button, Panel } from "cs2/ui";
import { Component, MouseEvent, ReactNode, useEffect, useRef, useState } from "react";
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
  const [hover, setHoverState] = useState<[number, number] | null>(null);
  const [dragging, setDragging] = useState(false);
  const hoverRef = useRef<[number, number] | null>(null);
  const draggingRef = useRef(false);
  const preparing = s.Flow === PlotFlow.Preparing;
  const message = useRecentMessage(s);
  const maxW = Math.max(1, s.MaxWidth);
  const maxD = Math.max(1, s.MaxDepth);
  const [w, d] = preparing ? [s.Width, s.Depth] : hover ?? [s.LastWidth, s.LastDepth];
  const hot = preparing || hover !== null;

  const setHover = (v: [number, number] | null) => {
    const cur = hoverRef.current;
    if (cur === v || (cur && v && cur[0] === v[0] && cur[1] === v[1])) return;
    hoverRef.current = v;
    setHoverState(v);
  };
  const endDrag = () => {
    draggingRef.current = false;
    setDragging(false);
  };
  const pick = (size: [number, number] | null) => {
    endDrag();
    if (size && !preparing) plotPick(size[0], size[1]);
  };

  // Released outside the grid while dragging: pick the last size the drag reached (clamped to the grid).
  useEffect(() => {
    if (!dragging) return;
    const up = (e: globalThis.MouseEvent) => {
      if (e.button !== 0 || !draggingRef.current) return;
      pick(hoverRef.current);
    };
    window.addEventListener("mouseup", up);
    return () => window.removeEventListener("mouseup", up);
  }, [dragging]);

  // Right-click anywhere on the picker closes it (in the world the tool's cancel does the same).
  const onContext = (e: MouseEvent) => {
    e.preventDefault();
    plotClosePicker();
  };
  const onDown = (e: MouseEvent) => {
    if (e.button === 2) {
      e.preventDefault();
      e.stopPropagation();
      endDrag();
      plotClosePicker();
    }
  };

  const rows = [];
  for (let z = maxD - 1; z >= 0; z--) {
    const cells = [];
    for (let x = 0; x < maxW; x++) {
      const inside = x < w && z < d;
      const size: [number, number] = [x + 1, z + 1];
      cells.push(
        <div
          key={x}
          className={classNames(styles.cell, inside && (hot ? styles.hot : styles.last), x === 0 && z === 0 && styles.anchor)}
          onMouseEnter={() => !preparing && setHover(size)}
          onMouseMove={() => !preparing && setHover(size)}
          onMouseDown={(e) => {
            if (e.button !== 0 || preparing) return;
            e.preventDefault();
            e.stopPropagation();
            setHover(size);
            draggingRef.current = true;
            setDragging(true);
          }}
          onMouseUp={(e) => {
            if (e.button !== 0 || preparing || !draggingRef.current) return;
            e.preventDefault();
            e.stopPropagation();
            pick(size);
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
          <div className={styles.edgeLabel}>{t("Plot.Back")}</div>
          <div className={styles.grid} onMouseLeave={() => !draggingRef.current && setHover(null)}>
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
          <div className={styles.hint}>{preparing ? t("Plot.Preparing") : hover || dragging ? t("Plot.ClickToPick") : t("Plot.LastSize")}</div>
          {message && <div className={styles.error}>{t(message, s.MessageDetail)}</div>}
        </div>
      </Panel>
    </div>
  );
};

const PlacingCard = ({ s }: { s: PlotToolDto }) => {
  const t = useT();
  return (
    <div className={styles.host}>
      <Panel className={styles.panel} header={<div className={styles.title}>{t("Plot.PickerTitle")}</div>} onClose={plotClosePicker}>
        <div className={styles.placing}>
          <div className={styles.placingTitle}>{t("Plot.Placing", s.Width, s.Depth, s.Width * 8, s.Depth * 8)}</div>
          <div className={styles.keys}>
            <KeyRow k={t("Build.Key.Click")} text={t("Plot.How.Place")} />
            <KeyRow k={t("Build.Key.Right")} text={t("Plot.How.Rotate")} />
            <KeyRow k={t("Plot.Key.Esc")} text={t("Plot.How.Back")} />
          </div>
          <div className={styles.placingLine}>{t("Plot.How.Design")}</div>
          <div className={styles.buttons}>
            <Button variant="flat" className={styles.button} onSelect={plotChangeSize}>
              {t("Plot.ChangeSize")}
            </Button>
            <Button variant="primary" className={styles.button} onSelect={plotClosePicker}>
              {t("Plot.Done")}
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
