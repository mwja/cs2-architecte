// AutoTest "uiTour" (C#: Systems/AutoTest/AutoTestSystem.UiTour.cs): the harness photographs the panel step by
// step and drives the parts of the UI state that live only here (the active tab, which collapsibles are open).
// The binding stays "" in normal play, and "" means: change nothing.
import { bindValue } from "cs2/api";
import mod from "mod.json";

/** "tab=new;open=more,share" (keys optional). */
export const uiTour$ = bindValue<string>(mod.id, "UiTour", "");

export interface TourState {
  active: boolean;
  tab?: string;
  open: string[];
}

export const parseTour = (s: string | null | undefined): TourState => {
  const out: TourState = { active: !!s, open: [] };
  if (!s) return out;
  for (const part of s.split(";")) {
    const i = part.indexOf("=");
    if (i < 0) continue;
    const k = part.slice(0, i).trim();
    const v = part.slice(i + 1).trim();
    if (k === "tab" && v) out.tab = v;
    else if (k === "open") out.open = v.split(",").map((x) => x.trim()).filter((x) => x);
  }
  return out;
};
