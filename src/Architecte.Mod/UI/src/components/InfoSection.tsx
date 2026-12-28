// "Architecte" section of the game's selected-info panel (the inspector) for our buildings.
// C# side: src/Architecte.Mod/Systems/UI/ArchitecteInfoSection.cs. The game renders a section through the
// component registered under the C# section's type full name (the "__Type" of the JSON it writes).
import { Button, InfoRow, InfoSection, Tooltip } from "cs2/ui";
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
}

export const ArchitecteInfoSectionView = (p: ArchitecteInfoSectionProps) => {
  const t = useT();
  const meta = [t("Build.LotSize", p.width, p.depth), p.zone >= 0 ? t(`Zone.${p.zone}`) : "", p.density >= 0 ? t(`Density.${p.density}`) : ""]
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
export const addArchitecteInfoSection = (components: any) => {
  components[ARCHITECTE_INFO_SECTION] = ArchitecteInfoSectionView;
  return components;
};
