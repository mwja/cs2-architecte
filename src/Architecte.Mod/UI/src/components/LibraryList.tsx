import classNames from "classnames";
import { Button } from "cs2/ui";
import { useState } from "react";
import { deleteDesign, duplicateDesign } from "bindings";
import { DesignSummaryDto } from "domain";
import { useT } from "l10n";
import styles from "../Architecte.module.scss";

export const LibraryList = ({
  designs,
  currentId,
  styleName,
  onEdit,
}: {
  designs: DesignSummaryDto[];
  currentId: string;
  styleName: (id: string) => string;
  onEdit: (id: string) => void;
}) => {
  const t = useT();
  const [confirmId, setConfirmId] = useState<string | null>(null);
  if (designs.length === 0) return <div className={styles.dim}>{t("LibraryEmpty")}</div>;
  return (
    <div className={styles.library}>
      {designs.map((d) => (
        <div key={d.Id} className={classNames(styles.libraryRow, d.Id === currentId && styles.libraryRowSelected)}>
          <div className={styles.libraryThumb} onClick={() => onEdit(d.Id)}>
            {d.Thumb ? <img src={d.Thumb} /> : <div className={styles.libraryThumbEmpty} />}
          </div>
          <div className={styles.libraryMain} onClick={() => onEdit(d.Id)}>
            <div className={styles.libraryName}>{d.Name || t("NamePlaceholder")}</div>
            <div className={styles.dim}>{`${d.Width} × ${d.Depth} · ${d.ServiceType ? `${t("Zone.Service")} · ${t(`Service.${d.ServiceType}`)}` : `${t(`Zone.${d.Zone}`)} · ${t(`Density.${d.Density}`)}`} · ${styleName(d.StyleId)}`}</div>
          </div>
          <Button variant="flat" className={styles.smallButton} onSelect={() => onEdit(d.Id)}>
            {t("Edit")}
          </Button>
          <Button variant="flat" className={styles.smallButton} onSelect={() => duplicateDesign(d.Id)}>
            {t("Duplicate")}
          </Button>
          <Button
            variant="flat"
            className={classNames(styles.smallButton, confirmId === d.Id && styles.danger)}
            onSelect={() => {
              if (confirmId === d.Id) {
                setConfirmId(null);
                deleteDesign(d.Id);
              } else setConfirmId(d.Id);
            }}
            onMouseLeave={() => confirmId === d.Id && setConfirmId(null)}
          >
            {confirmId === d.Id ? t("ConfirmDelete") : t("Delete")}
          </Button>
        </div>
      ))}
    </div>
  );
};
