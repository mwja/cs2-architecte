import { Dropdown, DropdownItem, DropdownToggle } from "cs2/ui";
import { Vanilla } from "vanilla";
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

/**
 * Labelled vanilla dropdown, themed like the in-game panels (game-dropdown.module.scss). The theme is passed to
 * Dropdown only: DropdownToggle and DropdownItem read it from the dropdown context, as in vanilla. If the module
 * is missing (game update), theme is undefined and cs2/ui uses its default theme.
 */
export function Select<T>({ label, value, options, onChange }: SelectProps<T>) {
  const current = options.find((o) => o.value === value);
  return (
    <div className={styles.field}>
      <div className={styles.fieldLabel}>{label}</div>
      <div className={styles.fieldControl}>
        <Dropdown
          theme={Vanilla.gameDropdownTheme}
          content={options.map((o) => (
            <DropdownItem<T> key={String(o.value)} value={o.value} selected={o.value === value} closeOnSelect onChange={onChange}>
              {o.label}
            </DropdownItem>
          ))}
        >
          <DropdownToggle className={styles.dropdownToggle}>{current?.label ?? String(value)}</DropdownToggle>
        </Dropdown>
      </div>
    </div>
  );
}
