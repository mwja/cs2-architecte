import classNames from "classnames";
import { ChangeEvent, KeyboardEvent } from "react";
import { Vanilla } from "vanilla";
import styles from "../Architecte.module.scss";

export interface TextFieldProps {
  value: string;
  placeholder?: string;
  className?: string;
  readOnly?: boolean;
  onChange?: (value: string) => void;
  onSubmit?: () => void;
  inputRef?: (el: HTMLInputElement | null) => void;
}

/** Vanilla TextInput when available (it handles game input focus / virtual keyboard), else a plain input.
 * Read-only fields always use a plain input so the user can select the text. */
export const TextField = ({ value, placeholder, className, readOnly, onChange, onSubmit, inputRef }: TextFieldProps) => {
  const VanillaInput = Vanilla.TextInput;
  const theme = Vanilla.textInputTheme;
  const handleChange = (e: ChangeEvent<HTMLInputElement>) => onChange?.(e.target.value);
  const handleKey = (e: KeyboardEvent<HTMLInputElement>) => {
    if (e.key === "Enter") onSubmit?.();
  };
  if (VanillaInput && !readOnly && !inputRef) {
    return (
      <VanillaInput
        type="text"
        value={value}
        placeholder={placeholder}
        multiline={1}
        className={classNames(theme?.input, styles.textInput, className)}
        onChange={handleChange}
        onKeyDown={handleKey}
      />
    );
  }
  return (
    <input
      type="text"
      ref={inputRef}
      value={value}
      readOnly={readOnly}
      placeholder={placeholder}
      className={classNames(theme?.input, styles.textInput, className)}
      onChange={handleChange}
      onKeyDown={handleKey}
    />
  );
};
