import { useLocalization } from "cs2/l10n";
import { useCallback } from "react";
import en from "lang/en-US.json";

export const LOC_PREFIX = "Architecte.UI.";
const EN: Record<string, string> = en;

/** Returns t(key, ...args). Looks up "Architecte.UI.<key>" in the game's localization (so a C# locale
 * source can override or translate it later) and falls back to the bundled en-US dictionary.
 * "{0}", "{1}"... are replaced by args. */
export function useT() {
  const { translate } = useLocalization();
  return useCallback(
    (key: string, ...args: (string | number)[]) => {
      let s = translate(LOC_PREFIX + key, EN[key] ?? key) ?? EN[key] ?? key;
      args.forEach((a, i) => (s = s.split(`{${i}}`).join(String(a))));
      return s;
    },
    [translate]
  );
}

export function hasEnglish(key: string) {
  return key in EN;
}
