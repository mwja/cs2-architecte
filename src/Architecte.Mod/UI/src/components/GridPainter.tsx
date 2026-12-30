import classNames from "classnames";
import { Tooltip } from "cs2/ui";
import { useValue } from "cs2/api";
import { serviceTypes$ } from "bindings";
import { MouseEvent, useEffect, useRef } from "react";
import { CellFunction, isLargeLot } from "domain";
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
  /** The draft's service type id ("" for growables): the Service bay brush is offered for types with vehicles. */
  serviceType?: string;
}

/** Cell pitch (size + margins, rem) for a lot: the classic 40/36 rem cells up to 8 x 6; larger lots (up to 16 x 12)
 * shrink the cells so the grid fits the full panel width (~580 rem) and stays under ~430 rem tall. */
const NORMAL_PITCH = 44;
const COMPACT_PITCH = 36;
const LARGE_MAX_W = 576;
const LARGE_MAX_H = 432;
const MIN_PITCH = 18;
export const cellPitch = (width: number, depth: number, compact?: boolean) => {
  const base = compact ? COMPACT_PITCH : NORMAL_PITCH;
  if (!isLargeLot(width, depth)) return base;
  return Math.max(MIN_PITCH, Math.min(base, Math.floor(LARGE_MAX_W / width), Math.floor(LARGE_MAX_H / depth)));
};

/** W x D clickable grid. Row z = 0 (the road side) is drawn at the bottom. Left click/drag paints the brush,
 * right click/drag clears to auto. */
export const GridPainter = ({ width, depth, cells, resolved, brush, onBrushChange, onPaint, compact, hideParking, serviceType }: GridPainterProps) => {
  const t = useT();
  const painting = useRef<CellFunction | null>(null);
  const serviceTypes = useValue(serviceTypes$);
  const bays = !!serviceType && !!serviceTypes.find((s) => s.Id === serviceType)?.Vehicles;
  const palette = CELL_STYLES.filter((s) => !(hideParking && s.fn === CellFunction.Parking) && (bays || s.fn !== CellFunction.ServiceBay));

  useEffect(() => {
    if (!bays && brush === CellFunction.ServiceBay) onBrushChange(CellFunction.Building);
  }, [bays, brush]);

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

  const large = isLargeLot(width, depth);
  const pitch = cellPitch(width, depth, compact);
  // Large lots: explicit sizes (margin 1 rem, thinner border below 28 rem); vanilla sizes keep the stylesheet's.
  const cellSize = large ? { width: `${pitch - 2}rem`, height: `${pitch - 2}rem`, margin: "1rem", borderWidth: pitch < 28 ? "1rem" : "2rem" } : undefined;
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
          style={{ ...cellSize, backgroundColor: st.color }}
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
        <div className={styles.road} style={{ width: `${large ? width * pitch - 2 : width * (compact ? 36 : 40)}rem`, margin: large ? "1rem" : undefined }}>
          {t("Road")}
        </div>
      </div>
      {!compact && <div className={styles.hint}>{t("PaintHint")}</div>}
    </div>
  );
};
