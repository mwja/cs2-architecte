// "Architecte plot" section of the selected-info panel for a placed plot (lot-first Platter route).
// C# side: src/Architecte.Mod/Systems/Plots/ArchitectePlotInfoSection.cs. Kept apart from InfoSection.tsx (designs).
import { Button, PanelSection as InfoSection, PanelSectionRow as InfoRow } from "cs2/ui";
import { trigger } from "cs2/api";
import { Component, ReactNode } from "react";
import { useT } from "l10n";
import styles from "./InfoSection.module.scss";

export const PLOT_INFO_SECTION = "Architecte.Mod.Systems.Plots.ArchitectePlotInfoSection";

export interface PlotInfoSectionProps {
  width: number;
  depth: number;
  draftName: string;
}

const PlotInfoSectionView = (p: PlotInfoSectionProps) => {
  const t = useT();
  return (
    <InfoSection disableFocus>
      <InfoRow left={t("Plot.Title")} right={t("Build.LotSize", p.width, p.depth)} uppercase disableFocus />
      {p.draftName && <InfoRow left={p.draftName} subRow disableFocus />}
      <div className={styles.actions}>
        <Button variant="flat" className={styles.editButton} onSelect={() => trigger("ArchitectePlot", "EditSelected")}>
          {t("Plot.Edit")}
        </Button>
      </div>
    </InfoSection>
  );
};

class Guard extends Component<{ children?: ReactNode }, { failed: boolean }> {
  state = { failed: false };
  static getDerivedStateFromError() { return { failed: true }; }
  componentDidCatch(e: unknown) { console.error("[Architecte] plot section failed", e); }
  render() { return this.state.failed ? null : this.props.children; }
}

const GuardedPlotInfoSection = (p: PlotInfoSectionProps) => <Guard><PlotInfoSectionView {...p} /></Guard>;

export const addPlotInfoSection = (components: any) => {
  components[PLOT_INFO_SECTION] = GuardedPlotInfoSection;
  return components;
};
