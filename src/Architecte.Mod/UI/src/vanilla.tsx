// Access to vanilla game components that cs2/ui does not export, through the module registry.
// Pattern adapted from Road Builder's vanillacomponentresolver.tsx (MIT, (c) 2024 JadHajjar; originally by
// Klyte), see THIRD_PARTY_NOTICES.md. Every lookup is guarded: if a module path changes in a game update the
// UI falls back to plain HTML elements instead of crashing.
import { ModuleRegistry } from "cs2/modding";
import { FocusKey } from "cs2/ui";
import { ChangeEvent, KeyboardEvent, ReactNode } from "react";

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

/** game-ui/game/components/tool-options/tool-button/tool-button.tsx (the square buttons of the tool options). */
export interface VanillaToolButtonProps {
  focusKey?: unknown;
  src?: string;
  selected?: boolean;
  multiSelect?: boolean;
  disabled?: boolean;
  tooltip?: ReactNode;
  className?: string;
  children?: ReactNode;
  onSelect?: () => void;
}

/** The titled row of the vanilla tool options (mouse-tool-options.tsx exports it as Section). */
export interface VanillaToolSectionProps {
  focusKey?: unknown;
  title?: ReactNode;
  uiTag?: string;
  children?: ReactNode;
}

const registryIndex = {
  TextInput: ["game-ui/common/input/text/text-input.tsx", "TextInput"],
  textInputTheme: ["game-ui/editor/widgets/item/editor-item.module.scss", "classes"],
  ToolButton: ["game-ui/game/components/tool-options/tool-button/tool-button.tsx", "ToolButton"],
  toolButtonTheme: ["game-ui/game/components/tool-options/tool-button/tool-button.module.scss", "classes"],
  ToolSection: ["game-ui/game/components/tool-options/mouse-tool-options/mouse-tool-options.tsx", "Section"],
  mouseToolOptionsTheme: ["game-ui/game/components/tool-options/mouse-tool-options/mouse-tool-options.module.scss", "classes"],
  toolOptionsPanelTheme: ["game-ui/game/components/tool-options/tool-options-panel.module.scss", "classes"],
  FOCUS_DISABLED: ["game-ui/common/focus/focus-key.ts", "FOCUS_DISABLED"],
  // The dropdown theme of the in-game panels (selected-info-panel vehicle selector uses it). Without a theme the
  // cs2/ui Dropdown falls back to common/input/dropdown/themes/default.module.scss, which looks out of place.
  gameDropdownTheme: ["game-ui/game/themes/game-dropdown.module.scss", "classes"],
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
  get ToolButton(): ((props: VanillaToolButtonProps) => JSX.Element) | undefined {
    return resolve("ToolButton");
  },
  get toolButtonTheme(): Record<string, string> | undefined {
    return resolve("toolButtonTheme");
  },
  get ToolSection(): ((props: VanillaToolSectionProps) => JSX.Element) | undefined {
    return resolve("ToolSection");
  },
  get mouseToolOptionsTheme(): Record<string, string> | undefined {
    return resolve("mouseToolOptionsTheme");
  },
  get toolOptionsPanelTheme(): Record<string, string> | undefined {
    return resolve("toolOptionsPanelTheme");
  },
  get gameDropdownTheme(): Record<string, string> | undefined {
    return resolve("gameDropdownTheme");
  },
  get FOCUS_DISABLED(): unknown {
    return resolve("FOCUS_DISABLED");
  },
};
