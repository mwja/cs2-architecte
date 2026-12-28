import classNames from "classnames";
import { useValue } from "cs2/api";
import { useEffect, useState } from "react";
import { status$ } from "bindings";
import { useT } from "l10n";
import styles from "../Architecte.module.scss";

/** Last status message from C#; info messages fade after a few seconds, errors stay until the next one. */
export const StatusLine = () => {
  const t = useT();
  const status = useValue(status$);
  const [hiddenSeq, setHiddenSeq] = useState(-1);
  useEffect(() => {
    if (!status || status.IsError) return;
    const id = window.setTimeout(() => setHiddenSeq(status.Seq), 4000);
    return () => window.clearTimeout(id);
  }, [status?.Seq]);
  if (!status || status.Seq === hiddenSeq || !status.Key) return null;
  const text = t(status.Key) + (status.Detail ? `: ${status.Detail}` : "");
  return <div className={classNames(styles.status, status.IsError && styles.statusError)}>{text}</div>;
};
