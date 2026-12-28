// Plain-HTML stand-ins for the vanilla cs2/ui components (dev harness only).
import type * as UI from "cs2/ui";
import { PropsWithChildren, useState } from "react";

export const Button: typeof UI.Button = ({ onSelect, children, className, disabled, variant, selected, ...rest }: any) => (
  <button className={className} disabled={disabled} data-variant={variant} onClick={() => onSelect?.()} onMouseLeave={rest.onMouseLeave}>
    {children}
  </button>
);
export const Tooltip: typeof UI.Tooltip = ({ tooltip, children }) => (
  <span title={typeof tooltip === "string" ? tooltip : undefined} style={{ display: "contents" }}>
    {children}
  </span>
);
export const Panel: typeof UI.Panel = ({ header, children, className, contentClassName, onClose }: any) => (
  <div className={className} style={{ background: "rgba(24,38,58,0.95)", color: "white" }}>
    <div style={{ display: "flex", padding: 6 }}>
      {header}
      <button onClick={onClose}>×</button>
    </div>
    <div className={contentClassName}>{children}</div>
  </div>
);
export const Scrollable: typeof UI.Scrollable = ({ className, children }) => (
  <div className={className} style={{ overflowY: "auto" }}>
    {children}
  </div>
);
export const Dropdown: typeof UI.Dropdown = ({ content, children }: PropsWithChildren<UI.DropdownProps>) => {
  const [open, setOpen] = useState(false);
  return (
    <div style={{ position: "relative" }} onClick={() => setOpen(!open)}>
      {children}
      {open && <div style={{ position: "absolute", zIndex: 10, background: "#223", border: "1px solid #556" }}>{content}</div>}
    </div>
  );
};
export const DropdownToggle: typeof UI.DropdownToggle = ({ children, className }) => <button className={className}>{children} ▾</button>;
export function DropdownItem<T>({ value, selected, onChange, children }: PropsWithChildren<UI.DropdownItemProps<T>>) {
  return (
    <div style={{ fontWeight: selected ? "bold" : undefined, cursor: "pointer" }} onClick={() => !selected && onChange?.(value)}>
      {children}
    </div>
  );
}
