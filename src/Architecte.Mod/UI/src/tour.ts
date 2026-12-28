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

/** Scrolls the nearest scrolling ancestor so `el` is visible: its bottom if it fits, else its top. Sets scrollTop
 * directly (Element.scrollIntoView is not reliable in Gameface). Retries a few times because opening a section
 * and the data it shows (e.g. the share code) arrive over several frames. */
export const revealInScroll = (el: HTMLElement | null) => {
  if (!el) return;
  const attempt = () => {
    try {
      let box = el.parentElement;
      while (box && !(box.scrollHeight > box.clientHeight + 1)) box = box.parentElement;
      if (!box) return;
      const c = box.getBoundingClientRect();
      const r = el.getBoundingClientRect();
      const pad = 8;
      let delta = 0;
      if (r.bottom > c.bottom - pad) delta = Math.min(r.top - c.top - pad, r.bottom - c.bottom + pad);
      else if (r.top < c.top + pad) delta = r.top - c.top - pad;
      if (Math.abs(delta) >= 1) box.scrollTop = Math.max(0, box.scrollTop + delta);
    } catch {
      /* layout API missing: leave the scroll position alone */
    }
  };
  for (const ms of [60, 300, 900]) window.setTimeout(attempt, ms);
};
