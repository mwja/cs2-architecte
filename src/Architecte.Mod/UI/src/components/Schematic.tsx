// Fixed-size schematic of the design (replaces the old 3D render): a front elevation of L1 / L3 / L5 (or L1 for
// service buildings) and a top-down footprint of the top level on the resolved lot cells, road side at the bottom.
// Plain absolutely positioned divs (no SVG, no grid) so Gameface draws it. The box is one fixed width and height
// ($schematicW x $schematicH in Architecte.module.scss) in every editor and lot size; the drawing scales inside it.
import { Component, ReactNode } from "react";
import { MassBoxDto, PreviewDto } from "domain";
import { cellStyle } from "cells";
import { useT } from "l10n";
import styles from "../Architecte.module.scss";

/** Metres per lot cell (core LotLayout.CellSize). */
const CELL_M = 8;
/** Drawing heights (rem). Keep in sync with .schematic* in Architecte.module.scss. */
const ELEV_H = 80;
const FP_SIZE = 80;
const ROAD_H = 10;
/** Below this many rem per storey the floor lines would merge, so they are left out. */
const MIN_FLOOR_REM = 2.5;

const massColor = (rel: number) => `rgba(184, 215, 255, ${(0.3 + 0.45 * Math.max(0, Math.min(1, rel))).toFixed(2)})`;

interface Props {
  preview: PreviewDto | null;
  service?: boolean;
}

export const Schematic = (p: Props) => (
  <SchematicGuard resetKey={p.preview}>
    <SchematicView {...p} />
  </SchematicGuard>
);

const SchematicView = ({ preview, service }: Props) => {
  const t = useT();
  const levels = (preview?.Levels ?? []).filter((l) => (service ? l.Level === 1 : l.Level === 1 || l.Level === 3 || l.Level === 5));
  if (!preview || levels.length === 0 || preview.Width <= 0 || preview.Depth <= 0)
    return (
      <div className={styles.schematic}>
        <div className={styles.schematicEmpty}>{t("PreviewNone")}</div>
      </div>
    );

  const lotW = preview.Width * CELL_M;
  const maxTop = Math.max(1, ...levels.map((l) => Math.max(l.HeightMeters, ...(l.Boxes ?? []).map((b) => b.Top))));
  const top = levels[levels.length - 1];

  return (
    <div className={styles.schematic}>
      <div className={styles.schematicElevation}>
        {levels.map((l) => (
          <div key={l.Level} className={styles.schematicColumn}>
            <div className={styles.schematicElevDraw} style={{ height: `${ELEV_H}rem` }}>
              {elevationBoxes(l.Boxes ?? [], lotW, maxTop, l.HeightMeters)}
            </div>
            <div className={styles.schematicLevel}>{t("Level", l.Level)}</div>
            <div className={styles.schematicLabel}>{t("Stats.Floors", l.Floors)}</div>
            <div className={styles.schematicLabelDim}>{`${l.HeightMeters.toFixed(0)} m`}</div>
          </div>
        ))}
      </div>
      <div className={styles.schematicFootprint}>
        <Footprint preview={preview} boxes={top.Boxes ?? []} maxTop={maxTop} roadLabel={t("Road")} />
        <div className={styles.schematicLabel}>{`${preview.Width} × ${preview.Depth}`}</div>
        <div className={styles.schematicLabelDim}>{`${lotW} × ${preview.Depth * CELL_M} m`}</div>
      </div>
    </div>
  );
};

/** Front view from the road: x across the lot, height up. Back volumes first so the front ones cover them. */
function elevationBoxes(boxes: MassBoxDto[], lotW: number, maxTop: number, height: number) {
  // Older previews without volumes: one bar the width of the lot.
  const list = boxes.length > 0 ? boxes.slice().sort((a, b) => b.Z0 - a.Z0) : [{ X0: 0, Z0: 0, X1: lotW, Z1: 0, Base: 0, Top: height, Floors: 0 }];
  return list.map((b, i) => {
    const h = b.Top - b.Base;
    const heightRem = (h / maxTop) * ELEV_H;
    const pitch = b.Floors > 0 ? heightRem / b.Floors : 0;
    const lines = [];
    if (b.Floors > 1 && pitch >= MIN_FLOOR_REM)
      for (let f = 1; f < b.Floors; f++) lines.push(<div key={f} className={styles.schematicFloorLine} style={{ bottom: `${(f / b.Floors) * 100}%` }} />);
    return (
      <div
        key={i}
        className={b.Floors > 0 ? styles.schematicMass : styles.schematicCrown}
        style={{
          left: `${(b.X0 / lotW) * 100}%`,
          width: `${((b.X1 - b.X0) / lotW) * 100}%`,
          bottom: `${(b.Base / maxTop) * 100}%`,
          height: `${heightRem}rem`,
        }}
      >
        {lines}
      </div>
    );
  });
}

/** Top-down view: resolved cells (muted) with the top level's volumes over them, shaded by height. Row z = 0 (the
 * road side) at the bottom, on a road strip, like the grid. */
const Footprint = ({ preview, boxes, maxTop, roadLabel }: { preview: PreviewDto; boxes: MassBoxDto[]; maxTop: number; roadLabel: string }) => {
  const w = preview.Width;
  const d = preview.Depth;
  const cell = Math.min(FP_SIZE / w, (FP_SIZE - ROAD_H - 1) / d);
  const lotWRem = w * cell;
  const lotDRem = d * cell;
  const left = (FP_SIZE - lotWRem) / 2;
  const bottom = ROAD_H + 1;
  const m = cell / CELL_M;
  const cells = [];
  for (let z = 0; z < d; z++)
    for (let x = 0; x < w; x++) {
      const c = preview.Cells[z * w + x] ?? 0;
      cells.push(
        <div
          key={`c${z * w + x}`}
          className={styles.schematicCell}
          style={{ left: `${left + x * cell}rem`, bottom: `${bottom + z * cell}rem`, width: `${cell}rem`, height: `${cell}rem`, backgroundColor: cellStyle(c).color }}
        />
      );
    }
  const vols = boxes
    .slice()
    .sort((a, b) => a.Top - b.Top)
    .map((b, i) => (
      <div
        key={`b${i}`}
        className={styles.schematicTopMass}
        style={{
          left: `${left + b.X0 * m}rem`,
          bottom: `${bottom + b.Z0 * m}rem`,
          width: `${(b.X1 - b.X0) * m}rem`,
          height: `${(b.Z1 - b.Z0) * m}rem`,
          backgroundColor: massColor(b.Top / maxTop),
        }}
      />
    ));
  return (
    <div className={styles.schematicFpDraw} style={{ width: `${FP_SIZE}rem`, height: `${FP_SIZE}rem` }}>
      <div className={styles.schematicRoad} style={{ height: `${ROAD_H}rem` }}>
        <div className={styles.schematicRoadLabel}>{roadLabel}</div>
      </div>
      {cells}
      {vols}
      <div className={styles.schematicLot} style={{ left: `${left}rem`, bottom: `${bottom}rem`, width: `${lotWRem}rem`, height: `${lotDRem}rem` }} />
    </div>
  );
};

/** Keeps a drawing error from taking the editor down; retries when the preview changes. */
class SchematicGuard extends Component<{ resetKey: unknown; children?: ReactNode }, { failed: boolean; key: unknown }> {
  state = { failed: false, key: this.props.resetKey };
  static getDerivedStateFromError() {
    return { failed: true };
  }
  static getDerivedStateFromProps(p: { resetKey: unknown }, s: { failed: boolean; key: unknown }) {
    return p.resetKey !== s.key ? { failed: false, key: p.resetKey } : null;
  }
  componentDidCatch(e: unknown) {
    console.error("[Architecte] schematic failed", e);
  }
  render() {
    return this.state.failed ? <div className={styles.schematic} /> : this.props.children;
  }
}
