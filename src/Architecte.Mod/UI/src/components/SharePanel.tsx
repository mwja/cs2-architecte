import { useValue } from "cs2/api";
import { Button, Tooltip } from "cs2/ui";
import { useRef, useState } from "react";
import { exportCode, importCode, shareCode$ } from "bindings";
import { useT } from "l10n";
import { TextField } from "./TextField";
import styles from "../Architecte.module.scss";

/** Export shows the code in a read-only field the player can select (Gameface clipboard support is uncertain;
 * we still try execCommand("copy")). Import takes a pasted code. */
export const SharePanel = ({ designId }: { designId: string }) => {
  const t = useT();
  const code = useValue(shareCode$);
  const [input, setInput] = useState("");
  const codeField = useRef<HTMLInputElement | null>(null);

  const selectCode = () => {
    const el = codeField.current;
    if (!el) return;
    el.focus();
    el.select();
    try {
      document.execCommand("copy");
    } catch {
      /* not supported: the user copies the selection manually */
    }
  };

  const doImport = () => {
    const c = input.trim();
    if (c) {
      importCode(c);
      setInput("");
    }
  };

  return (
    <div className={styles.share}>
      <div className={styles.shareRow}>
        <Tooltip tooltip={t("ExportTooltip")}>
          <Button variant="flat" className={styles.actionButton} disabled={!designId} onSelect={() => exportCode(designId)}>
            {t("Export")}
          </Button>
        </Tooltip>
        <TextField value={code} readOnly className={styles.grow} inputRef={(el) => (codeField.current = el)} />
        <Button variant="flat" className={styles.smallButton} disabled={!code} onSelect={selectCode}>
          {t("SelectAll")}
        </Button>
      </div>
      {code && <div className={styles.hint}>{t("CopyHint")}</div>}
      <div className={styles.shareRow}>
        <TextField value={input} placeholder={t("ImportPlaceholder")} className={styles.grow} onChange={setInput} onSubmit={doImport} />
        <Button variant="flat" className={styles.actionButton} disabled={!input.trim()} onSelect={doImport}>
          {t("Import")}
        </Button>
      </div>
    </div>
  );
};
