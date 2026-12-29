// Lot tool options in the game's own tool-options box (bottom centre, above the toolbar), like the zoning and
// road tools show theirs. Built from the vanilla Section + ToolButton (looked up in the module registry);
// when they can't be found nothing extra is drawn: the panel has the same controls.
import classNames from "classnames";
import { useValue } from "cs2/api";
import { ModuleRegistryExtend } from "cs2/modding";
import { BuildMode, BuildPhase, MAX_LOT_DEPTH, MIN_LOT_DEPTH, buildBack, buildTool$, setLotDepth } from "buildTool";
import { useT } from "l10n";
import { Vanilla } from "vanilla";
import styles from "./ToolOptions.module.scss";

export const TOOL_OPTIONS_PANEL = "game-ui/game/components/tool-options/tool-options-panel.tsx";

export const ArchitecteToolOptions: ModuleRegistryExtend = (Component: any) => {
  const Wrapped = (props: any) => {
    const state = useValue(buildTool$);
    const active = state && state.Phase !== BuildPhase.Off;
    return (
      <>
        {active && <LotToolOptions />}
        <Component {...props} />
      </>
    );
  };
  return Wrapped;
};

const LotToolOptions = () => {
  const t = useT();
  const state = useValue(buildTool$);
  const Section = Vanilla.ToolSection;
  const ToolButton = Vanilla.ToolButton;
  if (!Section || !ToolButton) return null;
  const focus = Vanilla.FOCUS_DISABLED;
  const tb = Vanilla.toolButtonTheme ?? {};
  const mto = Vanilla.mouseToolOptionsTheme ?? {};
  const panel = Vanilla.toolOptionsPanelTheme ?? {};
  const picking = state.Phase === BuildPhase.Picking;
  const locked = state.Phase === BuildPhase.Editing || state.Phase === BuildPhase.Building;

  return (
    <div className={styles.wrapper}>
      <div className={classNames(panel.toolOptionsPanel, styles.box)}>
        {state.Mode === BuildMode.New && picking && (
          <Section focusKey={focus} title={t("Build.LotDepth")}>
            <ToolButton
              focusKey={focus}
              src="Media/Glyphs/ThickStrokeArrowLeft.svg"
              disabled={state.LotDepth <= MIN_LOT_DEPTH}
              tooltip={t("Build.LotDepthLess")}
              className={classNames(tb.button, mto.startButton)}
              onSelect={() => setLotDepth(state.LotDepth - 1)}
            />
            <div className={classNames(mto.numberField, styles.number)}>{t("Build.CellsN", state.LotDepth)}</div>
            <ToolButton
              focusKey={focus}
              src="Media/Glyphs/ThickStrokeArrowRight.svg"
              disabled={state.LotDepth >= MAX_LOT_DEPTH}
              tooltip={t("Build.LotDepthMore")}
              className={classNames(tb.button, mto.endButton)}
              onSelect={() => setLotDepth(state.LotDepth + 1)}
            />
          </Section>
        )}
        {state.Mode === BuildMode.New && picking && state.HasLot && (
          <Section focusKey={focus} title={t("Build.Lot")}>
            <div className={classNames(mto.numberField, styles.label)}>{t("Build.LotSize", state.Width, state.Depth)}</div>
          </Section>
        )}
        {state.Mode === BuildMode.Place && (
          <Section focusKey={focus} title={t("Place.Placing")}>
            <div className={classNames(mto.numberField, styles.label)}>{`${state.PlaceName} · ${state.PlaceWidth} × ${state.PlaceDepth}`}</div>
          </Section>
        )}
        {state.Mode === BuildMode.New && locked && (
          <Section focusKey={focus} title={t("Build.Lot")}>
            <div className={classNames(mto.numberField, styles.label)}>{t("Build.LotSize", state.Width, state.Depth)}</div>
            <ToolButton
              focusKey={focus}
              src="Media/Glyphs/ArrowCircular.svg"
              disabled={state.Phase === BuildPhase.Building}
              tooltip={t("Build.ChangeLot")}
              className={classNames(tb.button, mto.endButton)}
              onSelect={buildBack}
            />
          </Section>
        )}
      </div>
    </div>
  );
};
