// "Architecte" section of the game's selected-info panel (the inspector) for our buildings.
// C# side: src/Architecte.Mod/Systems/UI/ArchitecteInfoSection.cs. The game renders a section through the
// component registered under the C# section's type full name (the "__Type" of the JSON it writes).
// cs2/ui exports these as PanelSection / PanelSectionRow at runtime; the bare InfoSection/InfoRow names in
// ui.d.ts type-check but are undefined in the game (React error #130 took the whole game UI down).
import { Button, PanelSection as InfoSection, PanelSectionRow as InfoRow, Tooltip } from "cs2/ui";
import { Component, ComponentType, ReactNode } from "react";
import { editDesignFromInfo } from "bindings";
import { useT } from "l10n";
import styles from "./InfoSection.module.scss";

export const SELECTED_INFO_SECTIONS = "game-ui/game/components/selected-info-panel/selected-info-sections/selected-info-sections.tsx";
export const ARCHITECTE_INFO_SECTION = "Architecte.Mod.Systems.UI.ArchitecteInfoSection";
/** Key of the vanilla level section in "selectedInfoSectionComponents" (its C# type's full name). */
export const VANILLA_LEVEL_SECTION = "Game.UI.InGame.LevelSection";

/** Protected designs (every zoned design): what vanilla's LevelSection would show (it hides itself for prefabs
 * with PlaceableZonedBuildingData), plus economy figures. C#: ArchitecteInfoSection.LevellingInfo. */
export interface Levelling {
  zone: string;
  level: number;
  maxLevel: number;
  isUnderConstruction: boolean;
  progress: number;
  tooltipKeys: string[];
  condition: number;
  levelingCost: number;
  abandonCost: number;
  /** core LevelTrend: 0 max level, 1 improving, 2 declining, 3 struggling, 4 empty (no renters). */
  trend: number;
  upkeep: number;
  rentPerRenter: number;
  renters: number;
  properties: number;
  freeProperties: number;
  households: number;
  residents: number;
  workers: number;
  maxWorkers: number;
}

/** Props of the game's level section component (index.js: ({group, tooltipKeys, tooltipTags, zone, level,
 * maxLevel, isUnderConstruction, progress})). */
interface VanillaLevelProps {
  group: string;
  tooltipKeys: string[];
  tooltipTags: string[];
  zone: string;
  level: number;
  maxLevel: number;
  isUnderConstruction: boolean;
  progress: number;
}

/** Captured from the components map in addArchitecteInfoSection; undefined if the key moved. */
let vanillaLevelSection: ComponentType<VanillaLevelProps> | undefined;

export interface ArchitecteInfoSectionProps {
  group: string;
  tooltipKeys: string[];
  tooltipTags: string[];
  designId: string;
  name: string;
  inLibrary: boolean;
  level: number;
  width: number;
  depth: number;
  lotWidth: number;
  lotDepth: number;
  zone: number;
  density: number;
  /** Service designs: core ServiceType id ("" for growables) and the vanilla template. */
  service?: string;
  template?: string;
  levelling?: Levelling | null;
}

/** Error boundary with a fallback (the vanilla component is internal and may change shape). */
class FallbackGuard extends Component<{ children?: ReactNode; fallback: ReactNode }, { failed: boolean }> {
  state = { failed: false };
  static getDerivedStateFromError() { return { failed: true }; }
  componentDidCatch(e: unknown) { console.error("[Architecte] vanilla level section failed; plain rows instead", e); }
  render() { return this.state.failed ? this.props.fallback : this.props.children; }
}

/** Plain rows when the vanilla level component is unavailable or throws. */
const PlainLevel = ({ lv }: { lv: Levelling }) => {
  const t = useT();
  return (
    <InfoSection disableFocus>
      <InfoRow left={t("Level.Zone")} right={lv.zone} uppercase disableFocus />
      <InfoRow
        left={lv.isUnderConstruction ? t("Level.UnderConstruction") : t("Level.Level")}
        right={lv.isUnderConstruction ? `${Math.round(lv.progress)}%` : `${lv.level} / ${lv.maxLevel} · ${Math.round(lv.progress)}%`}
        uppercase
        disableFocus
      />
    </InfoSection>
  );
};

/** The game's own level bar, fed with our values (group "LevelSection" so its tooltips resolve as vanilla). */
const LevelBlock = ({ lv }: { lv: Levelling }) => {
  const Vanilla = vanillaLevelSection;
  const plain = <PlainLevel lv={lv} />;
  if (!Vanilla) return plain;
  return (
    <FallbackGuard fallback={plain}>
      <Vanilla
        group="LevelSection"
        tooltipKeys={lv.tooltipKeys}
        tooltipTags={[]}
        zone={lv.zone}
        level={lv.level}
        maxLevel={lv.maxLevel}
        isUnderConstruction={lv.isUnderConstruction}
        progress={lv.progress}
      />
    </FallbackGuard>
  );
};

/** One line per figure: condition vs the next level, upkeep, rent, occupancy. */
const economyLines = (t: ReturnType<typeof useT>, lv: Levelling) => {
  const lines: string[] = [];
  if (!lv.isUnderConstruction) {
    lines.push(lv.level < lv.maxLevel
      ? t("Info.Condition", lv.condition, lv.levelingCost)
      : t("Info.ConditionTop", lv.condition));
  }
  lines.push(t("Info.Upkeep", lv.upkeep));
  if (lv.renters > 0) lines.push(t("Info.Rent", lv.rentPerRenter));
  if (lv.properties > 0) lines.push(t("Info.Occupancy", lv.renters, lv.properties, lv.freeProperties));
  if (lv.households > 0) lines.push(t("Info.Residents", lv.residents, lv.households));
  if (lv.maxWorkers > 0) lines.push(t("Info.Workers", lv.workers, lv.maxWorkers));
  return lines;
};

export const ArchitecteInfoSectionView = (p: ArchitecteInfoSectionProps) => {
  const t = useT();
  const meta = (p.service
    ? [t("Build.LotSize", p.width, p.depth), t("Info.Service", t(`Service.${p.service}`))]
    : [t("Build.LotSize", p.width, p.depth), p.zone >= 0 ? t(`Zone.${p.zone}`) : "", p.density >= 0 ? t(`Density.${p.density}`) : ""])
    .filter((s) => s)
    .join(" · ");
  const lotChanged = p.inLibrary && (p.width !== p.lotWidth || p.depth !== p.lotDepth);
  const lv = p.levelling ?? null;
  return (
    <>
      {lv && <LevelBlock lv={lv} />}
      <InfoSection disableFocus>
        <InfoRow left={t("Info.Title")} right={p.name} uppercase disableFocus />
        <InfoRow left={meta} subRow disableFocus />
        {lv && (
          <Tooltip tooltip={t("Info.ProtectedTooltip")}>
            <div>
              <InfoRow left={t("Info.Protected")} right={t(`Info.Trend.${lv.trend}`)} disableFocus />
            </div>
          </Tooltip>
        )}
        {lv && economyLines(t, lv).map((line, i) => <InfoRow key={i} left={line} subRow disableFocus />)}
        {lotChanged && <div className={styles.note}>{t("Info.LotPending", p.width, p.depth, p.lotWidth, p.lotDepth)}</div>}
        {!p.inLibrary && <div className={styles.note}>{t("Info.NotInLibrary")}</div>}
        {p.inLibrary && (
          <div className={styles.actions}>
            <Tooltip tooltip={t("Info.EditTooltip")}>
              <Button variant="flat" className={styles.editButton} onSelect={() => editDesignFromInfo(p.designId)}>
                {t("Info.Edit")}
              </Button>
            </Tooltip>
          </div>
        )}
      </InfoSection>
    </>
  );
};

/** moduleRegistry.extend callback for SELECTED_INFO_SECTIONS' "selectedInfoSectionComponents" (a type-name →
 * component map, not a component). */
class SectionGuard extends Component<{ children?: ReactNode }, { failed: boolean }> {
  state = { failed: false };
  static getDerivedStateFromError() { return { failed: true }; }
  componentDidCatch(e: unknown) { console.error("[Architecte] info section failed", e); }
  render() { return this.state.failed ? null : this.props.children; }
}

/** Never let our section take down the game's whole UI: render it inside an error boundary. */
const GuardedArchitecteInfoSection = (p: ArchitecteInfoSectionProps) => (
  <SectionGuard><ArchitecteInfoSectionView {...p} /></SectionGuard>
);

export const addArchitecteInfoSection = (components: any) => {
  vanillaLevelSection = components[VANILLA_LEVEL_SECTION];
  if (!vanillaLevelSection) console.warn(`[Architecte] '${VANILLA_LEVEL_SECTION}' not in the section map; plain level rows`);
  components[ARCHITECTE_INFO_SECTION] = GuardedArchitecteInfoSection;
  return components;
};
