// Access to vanilla game components that cs2/ui does not export, through the module registry.
// Pattern adapted from Road Builder's vanillacomponentresolver.tsx (MIT, (c) 2024 JadHajjar; originally by
// Klyte), see THIRD_PARTY_NOTICES.md. Every lookup is guarded: if a module path changes in a game update the
// UI falls back to plain HTML elements instead of crashing.
import { ModuleRegistry } from "cs2/modding";
import { FocusKey } from "cs2/ui";
import { ChangeEvent, KeyboardEvent } from "react";

export interface VanillaTextInputProps {
  focusKey?: FocusKey;
  debugName?: string;
  type?: "text" | "password";
  value?: string;
  selectAllOnFocus?: boolean;
  placeholder?: string;
  vkTitle?: string;
  disabled?: boolean;
  className?: string;
  multiline?: number;
  onFocus?: () => void;
  onBlur?: () => void;
  onKeyDown?: (e: KeyboardEvent<HTMLInputElement>) => void;
  onChange?: (e: ChangeEvent<HTMLInputElement>) => void;
}

const registryIndex = {
  TextInput: ["game-ui/common/input/text/text-input.tsx", "TextInput"],
  textInputTheme: ["game-ui/editor/widgets/item/editor-item.module.scss", "classes"],
} as const;

type Key = keyof typeof registryIndex;

let registry: ModuleRegistry | undefined;
const cache: Partial<Record<Key, any>> = {};

export function setRegistry(r: ModuleRegistry) {
  registry = r;
}

function resolve(key: Key): any {
  if (key in cache) return cache[key];
  let value: any = undefined;
  try {
    const [path, name] = registryIndex[key];
    value = registry?.registry.get(path)?.[name];
  } catch {
    value = undefined;
  }
  if (value === undefined) console.warn(`Architecte: vanilla module '${key}' not found, using fallback.`);
  return (cache[key] = value);
}

export const Vanilla = {
  get TextInput(): ((props: VanillaTextInputProps) => JSX.Element) | undefined {
    return resolve("TextInput");
  },
  get textInputTheme(): Record<string, string> | undefined {
    return resolve("textInputTheme");
  },
};
