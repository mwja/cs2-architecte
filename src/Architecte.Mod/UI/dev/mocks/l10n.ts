import type * as L10n from "cs2/l10n";
const loc: L10n.Localization = { translate: (_id, fallback) => fallback ?? null, unitSettings: {} as any };
export const useLocalization: typeof L10n.useLocalization = () => loc;
