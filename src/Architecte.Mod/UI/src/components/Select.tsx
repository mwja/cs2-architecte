import { Dropdown, DropdownItem, DropdownToggle } from "cs2/ui";
import styles from "../Architecte.module.scss";

export interface SelectOption<T> {
  value: T;
  label: string;
}

export interface SelectProps<T> {
  label: string;
  value: T;
  options: SelectOption<T>[];
  onChange: (value: T) => void;
}

/** Labelled vanilla dropdown. */
export function Select<T>({ label, value, options, onChange }: SelectProps<T>) {
  const current = options.find((o) => o.value === value);
  return (
    <div className={styles.field}>
      <div className={styles.fieldLabel}>{label}</div>
      <div className={styles.fieldControl}>
        <Dropdown
          content={options.map((o) => (
            <DropdownItem<T> key={String(o.value)} value={o.value} selected={o.value === value} closeOnSelect onChange={onChange}>
              <div className={styles.dropdownItem}>{o.label}</div>
            </DropdownItem>
          ))}
        >
          <DropdownToggle className={styles.dropdownToggle}>{current?.label ?? String(value)}</DropdownToggle>
        </Dropdown>
      </div>
    </div>
  );
}
