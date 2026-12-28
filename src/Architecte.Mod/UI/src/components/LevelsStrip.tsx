import classNames from "classnames";
import { Tooltip } from "cs2/ui";
import { LEVELS, LevelPreviewDto } from "domain";
import { useT } from "l10n";
import styles from "../Architecte.module.scss";

export interface LevelsStripProps {
  levels: LevelPreviewDto[];
  geometryLevels: number[];
  onToggleGeometry: (level: number) => void;
}

const fmt = (n: number) => (n >= 10000 ? `${(n / 1000).toFixed(1)}k` : String(n));

export const LevelsStrip = ({ levels, geometryLevels, onToggleGeometry }: LevelsStripProps) => {
  const t = useT();
  return (
    <div className={styles.levels}>
      {LEVELS.map((level) => {
        const lp = levels.find((l) => l.Level === level);
        const geo = level === 1 || geometryLevels.includes(level);
        return (
          <div key={level} className={classNames(styles.levelCard, geo && styles.levelGeo)}>
            <div className={styles.levelTitle}>{t("Level", level)}</div>
            <Row label={t("Height")} value={lp ? `${lp.HeightMeters.toFixed(1)} m` : "–"} />
            <Row label={t("Floors")} value={lp ? String(lp.Floors) : "–"} />
            <Row label={t("Households")} value={lp ? fmt(lp.Households) : "–"} />
            <Row label={t("Jobs")} value={lp ? fmt(lp.Jobs) : "–"} />
            <Row label={t("Triangles")} value={lp ? fmt(lp.Triangles) : "–"} />
            <Tooltip tooltip={t("GeometryTooltip")}>
              <div
                className={classNames(styles.checkRow, level === 1 && styles.disabled)}
                onClick={() => level !== 1 && onToggleGeometry(level)}
              >
                <div className={classNames(styles.checkbox, geo && styles.checked)} />
                <span>{t("Geometry")}</span>
              </div>
            </Tooltip>
          </div>
        );
      })}
    </div>
  );
};

const Row = ({ label, value }: { label: string; value: string }) => (
  <div className={styles.levelRow}>
    <span className={styles.dim}>{label}</span>
    <span>{value}</span>
  </div>
);
