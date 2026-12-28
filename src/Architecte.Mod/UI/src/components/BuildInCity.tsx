import classNames from "classnames";
import { Button, Scrollable, Tooltip } from "cs2/ui";
import { BuildCandidateDto, BuildPhase, BuildToolDto, LotFit, LotStatus, buildBack, buildDesign, newDesignForLot, startBuildTool, stopBuildTool } from "buildTool";
import { useT } from "l10n";
import { Section } from "./Section";
import base from "../Architecte.module.scss";
import styles from "./BuildInCity.module.scss";

/** "Build in city" entry point shown at the top of the editor. */
export const BuildInCityLauncher = () => {
  const t = useT();
  return (
    <div className={styles.launcher}>
      <Tooltip tooltip={t("Build.LaunchTooltip")}>
        <Button variant="primary" className={styles.launchButton} onSelect={startBuildTool}>
          {t("Build.Launch")}
        </Button>
      </Tooltip>
      <div className={classNames(base.hint, styles.launchHint)}>{t("Build.LaunchHint")}</div>
    </div>
  );
};

const statusClass = (s: number) =>
  s === LotStatus.Ok ? styles.ok : s === LotStatus.Replace ? styles.replace : s === LotStatus.None ? styles.none : styles.bad;

/** Replaces the editor while the tool is active. */
export const BuildInCityView = ({ state }: { state: BuildToolDto }) => {
  const t = useT();
  const choosing = state.Phase === BuildPhase.Choosing;
  const fitting = state.Candidates.filter((c) => c.Fit === LotFit.Fits);
  const others = state.Candidates.filter((c) => c.Fit !== LotFit.Fits);
  return (
    <Scrollable className={base.scroll} vertical>
      <div className={styles.header}>
        <div className={styles.title}>{t("Build.Title")}</div>
        <Button variant="flat" className={base.smallButton} onSelect={stopBuildTool}>
          {t("Build.Done")}
        </Button>
      </div>

      <div className={styles.steps}>
        <div className={classNames(styles.step, !choosing && styles.stepActive)}>1 · {t("Build.Step.Pick")}</div>
        <div className={classNames(styles.step, choosing && styles.stepActive)}>2 · {t("Build.Step.Choose")}</div>
      </div>

      <Section title={t("Build.Lot")}>
        {state.HasLot ? (
          <div className={styles.lotRow}>
            <div className={classNames(styles.swatch, statusClass(state.Status))} />
            <div className={styles.lotMain}>
              <div className={styles.lotSize}>
                {t("Build.LotSize", state.Width, state.Depth)}
                {state.Zone >= 0 && (
                  <span className={base.dim}>
                    {" · "}
                    {t(`Zone.${state.Zone}`)} · {t(`Density.${state.Density}`)}
                  </span>
                )}
              </div>
              <div className={classNames(styles.lotStatus, statusClass(state.Status))}>{t(`Build.Status.${state.Status}`, state.Replace)}</div>
            </div>
          </div>
        ) : (
          <div className={base.dim}>{t("Build.NoLot")}</div>
        )}
        {!choosing && <div className={base.hint}>{t("Build.PickHint")}</div>}
      </Section>

      {choosing && (
        <Section
          title={t("Build.Designs")}
          right={
            <Button variant="flat" className={base.smallButton} onSelect={buildBack}>
              {t("Build.OtherLot")}
            </Button>
          }
        >
          <div className={styles.cards}>
            {fitting.map((c) => (
              <DesignCard key={c.Id} c={c} />
            ))}
            <div className={classNames(styles.card, styles.newCard)} onClick={newDesignForLot}>
              <div className={styles.newPlus}>+</div>
              <div className={styles.cardName}>{t("Build.NewForLot")}</div>
              <div className={base.dim}>{t("Build.LotSize", state.Width, state.Depth)}</div>
            </div>
          </div>
          {fitting.length === 0 && <div className={base.hint}>{t("Build.NoneFit", state.Width, state.Depth)}</div>}
          {others.length > 0 && (
            <>
              <div className={styles.subTitle}>{t("Build.DontFit")}</div>
              <div className={styles.cards}>
                {others.map((c) => (
                  <DesignCard key={c.Id} c={c} />
                ))}
              </div>
            </>
          )}
        </Section>
      )}

      {state.MessageKey && (
        <div className={classNames(styles.message, state.MessageKey === "Build.Msg.Built" ? styles.messageOk : styles.messageBad)}>
          {t(state.MessageKey, state.MessageDetail)}
        </div>
      )}
    </Scrollable>
  );
};

const DesignCard = ({ c }: { c: BuildCandidateDto }) => {
  const t = useT();
  const fits = c.Fit === LotFit.Fits;
  return (
    <Tooltip tooltip={fits ? t("Build.CardTooltip") : t(`Build.Fit.${c.Fit}`)}>
      <div className={classNames(styles.card, !fits && styles.cardDisabled)} onClick={() => fits && buildDesign(c.Id)}>
        <div className={styles.thumb}>{c.Thumb ? <img src={c.Thumb} /> : <div className={styles.thumbEmpty} />}</div>
        <div className={styles.cardName}>{c.Name || t("NamePlaceholder")}</div>
        <div className={base.dim}>
          {c.Width}×{c.Depth} · L1 {Math.round(c.Height)} m
        </div>
        {!fits && <div className={styles.fitBad}>{t(`Build.Fit.${c.Fit}`)}</div>}
        {fits && c.GrowsNaturally && <div className={base.dim}>{t("Build.AlsoGrows")}</div>}
      </div>
    </Tooltip>
  );
};
