import { PropsWithChildren, ReactNode } from "react";
import styles from "../Architecte.module.scss";

export const Section = ({ title, right, children }: PropsWithChildren<{ title: string; right?: ReactNode }>) => (
  <div className={styles.section}>
    <div className={styles.sectionHeader}>
      <div className={styles.sectionTitle}>{title}</div>
      {right && <div className={styles.sectionRight}>{right}</div>}
    </div>
    <div className={styles.sectionBody}>{children}</div>
  </div>
);
