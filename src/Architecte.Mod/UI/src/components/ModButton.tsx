import classNames from "classnames";
import { useValue } from "cs2/api";
import { Button, Tooltip } from "cs2/ui";
import { active$, panelOpen$, togglePanel } from "bindings";
import { useT } from "l10n";
import icon from "images/ModIcon.svg";
import styles from "../Architecte.module.scss";

/** Floating button in the top-left button row (same pattern as Road Builder's ModIconButton). */
export const ModButton = () => {
  const t = useT();
  const open = useValue(panelOpen$);
  const active = useValue(active$);
  if (!active) return null;
  return (
    <Tooltip tooltip={t("ToolTip")}>
      <Button variant="floating" className={classNames(styles.modButton, open && styles.modButtonSelected)} onSelect={togglePanel}>
        <img style={{ maskImage: `url(${icon})` }} />
      </Button>
    </Tooltip>
  );
};
