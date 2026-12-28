import { Button } from "cs2/ui";
import styles from "../Architecte.module.scss";

export interface StepperProps {
  label: string;
  value: number;
  min: number;
  max: number;
  suffix?: string;
  onChange: (value: number) => void;
}

export const Stepper = ({ label, value, min, max, suffix, onChange }: StepperProps) => (
  <div className={styles.stepper}>
    <div className={styles.stepperLabel}>{label}</div>
    <Button variant="flat" className={styles.stepperButton} disabled={value <= min} onSelect={() => onChange(Math.max(min, value - 1))}>
      −
    </Button>
    <div className={styles.stepperValue}>
      {value}
      {suffix && <span className={styles.dim}> {suffix}</span>}
    </div>
    <Button variant="flat" className={styles.stepperButton} disabled={value >= max} onSelect={() => onChange(Math.min(max, value + 1))}>
      +
    </Button>
  </div>
);
