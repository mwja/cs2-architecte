// "Architecte" section of the game's selected-info panel (the inspector) for our buildings.
// C# side: src/Architecte.Mod/Systems/UI/ArchitecteInfoSection.cs. The game renders a section through the
// component registered under the C# section's type full name (the "__Type" of the JSON it writes).
// cs2/ui exports these as PanelSection / PanelSectionRow at runtime; the bare InfoSection/InfoRow names in
// ui.d.ts type-check but are undefined in the game (React error #130 took the whole game UI down).
import { Button, PanelSection as InfoSection, PanelSectionRow as InfoRow, Tooltip } from "cs2/ui";
import { Component, ReactNode } from "react";
import { editDesignFromInfo } from "bindings";
import { useT } from "l10n";
import styles from "./InfoSection.module.scss";

export const SELECTED_INFO_SECTIONS = "game-ui/game/components/selected-info-panel/selected-info-sections/selected-info-sections.tsx";
export const ARCHITECTE_INFO_SECTION = "Architecte.Mod.Systems.UI.ArchitecteInfoSection";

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
}

export const ArchitecteInfoSectionView = (p: ArchitecteInfoSectionProps) => {
  const t = useT();
  const meta = (p.service
    ? [t("Build.LotSize", p.width, p.depth), t("Info.Service", t(`Service.${p.service}`))]
    : [t("Build.LotSize", p.width, p.depth), p.zone >= 0 ? t(`Zone.${p.zone}`) : "", p.density >= 0 ? t(`Density.${p.density}`) : ""])
    .filter((s) => s)
    .join(" · ");
  const lotChanged = p.inLibrary && (p.width !== p.lotWidth || p.depth !== p.lotDepth);
  return (
    <InfoSection disableFocus>
      <InfoRow left={t("Info.Title")} right={p.name} uppercase disableFocus />
      <InfoRow left={meta} subRow disableFocus />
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
  components[ARCHITECTE_INFO_SECTION] = GuardedArchitecteInfoSection;
  return components;
};
