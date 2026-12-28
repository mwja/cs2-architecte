import classNames from "classnames";
import { Tooltip } from "cs2/ui";
import { MouseEvent, useEffect, useRef } from "react";
import { CellFunction } from "domain";
import { CELL_STYLES, cellStyle } from "cells";
import { useT } from "l10n";
import styles from "../Architecte.module.scss";

export interface GridPainterProps {
  width: number;
  depth: number;
  /** Painted cells (0 = auto). */
  cells: number[];
  /** Resolved cells from the preview (same size), shown faded for auto cells. */
  resolved?: number[];
  brush: CellFunction;
  onBrushChange: (fn: CellFunction) => void;
  onPaint: (index: number, fn: CellFunction) => void;
  /** Smaller cells, the paint hint as a tooltip on the palette instead of a line of text. */
  compact?: boolean;
  /** Underground parking: no Parking brush (surface lots are not allowed). */
  hideParking?: boolean;
}

/** W x D clickable grid. Row z = 0 (the road side) is drawn at the bottom. Left click/drag paints the brush,
 * right click/drag clears to auto. */
export const GridPainter = ({ width, depth, cells, resolved, brush, onBrushChange, onPaint, compact, hideParking }: GridPainterProps) => {
  const t = useT();
  const painting = useRef<CellFunction | null>(null);
  const palette = hideParking ? CELL_STYLES.filter((s) => s.fn !== CellFunction.Parking) : CELL_STYLES;

  useEffect(() => {
    if (hideParking && brush === CellFunction.Parking) onBrushChange(CellFunction.Building);
  }, [hideParking, brush]);

  useEffect(() => {
    const stop = () => (painting.current = null);
    document.addEventListener("mouseup", stop);
    return () => document.removeEventListener("mouseup", stop);
  }, []);

  const paint = (index: number, fn: CellFunction) => {
    if (cells[index] !== fn) onPaint(index, fn);
  };

  const onDown = (index: number) => (e: MouseEvent) => {
    e.preventDefault();
    e.stopPropagation();
    const fn = e.button === 2 ? CellFunction.Empty : hideParking && brush === CellFunction.Parking ? CellFunction.Building : brush;
    painting.current = fn;
    paint(index, fn);
  };

  const onEnter = (index: number) => () => {
    if (painting.current !== null) paint(index, painting.current);
  };

  const rows = [];
  for (let z = depth - 1; z >= 0; z--) {
    const row = [];
    for (let x = 0; x < width; x++) {
      const i = z * width + x;
      const painted = cells[i] ?? CellFunction.Empty;
      const isAuto = painted === CellFunction.Empty;
      const shown = isAuto && resolved && resolved.length === cells.length ? resolved[i] : painted;
      const st = cellStyle(shown);
      row.push(
        <div
          key={i}
          className={classNames(styles.cell, compact && styles.cellCompact, isAuto && styles.cellAuto)}
          style={{ backgroundColor: st.color }}
          onMouseDown={onDown(i)}
          onMouseEnter={onEnter(i)}
          onContextMenu={(e) => e.preventDefault()}
        >
          <img className={styles.cellIcon} style={{ maskImage: `url(${st.icon})` }} />
        </div>
      );
    }
    rows.push(
      <div key={z} className={styles.gridRow}>
        {row}
      </div>
    );
  }

  return (
    <div className={styles.painter}>
      <div className={styles.palette}>
        {palette.map((s) => (
          <Tooltip key={s.fn} tooltip={compact ? `${t(`Cell.${s.fn}`)}. ${t("PaintHint")}` : t(`Cell.${s.fn}`)}>
            <div
              className={classNames(styles.brush, compact && styles.brushCompact, brush === s.fn && styles.brushSelected)}
              style={{ backgroundColor: s.color }}
              onClick={() => onBrushChange(s.fn)}
            >
              <img className={styles.cellIcon} style={{ maskImage: `url(${s.icon})` }} />
            </div>
          </Tooltip>
        ))}
        {!compact && <div className={styles.brushName}>{t(`Cell.${brush}`)}</div>}
      </div>
      <div className={styles.gridWrap} onMouseLeave={() => (painting.current = null)}>
        <div className={styles.grid}>{rows}</div>
        <div className={styles.road} style={{ width: `${width * (compact ? 36 : 40)}rem` }}>
          {t("Road")}
        </div>
      </div>
      {!compact && <div className={styles.hint}>{t("PaintHint")}</div>}
    </div>
  );
};
