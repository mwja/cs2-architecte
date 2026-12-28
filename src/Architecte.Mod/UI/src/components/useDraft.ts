import { useValue } from "cs2/api";
import { useCallback, useEffect, useRef, useState } from "react";
import { draft$, setDraft } from "bindings";
import { DraftDto } from "domain";

export const PREVIEW_DEBOUNCE_MS = 150;

/**
 * Local, optimistic copy of the C# draft. Edits apply locally at once (painting stays smooth) and are pushed
 * to C# after PREVIEW_DEBOUNCE_MS of quiet; C# then recomputes the preview. When C# replaces the draft
 * (load / new / import / save) it bumps Revision and the local copy is replaced.
 */
export function useDraft() {
  const remote = useValue(draft$);
  const [local, setLocal] = useState<DraftDto | null>(remote);
  const adoptedRevision = useRef<number | undefined>(remote?.Revision);
  const pending = useRef<DraftDto | null>(null);
  const timer = useRef<number | undefined>(undefined);

  const flush = useCallback(() => {
    if (timer.current !== undefined) {
      window.clearTimeout(timer.current);
      timer.current = undefined;
    }
    if (pending.current) {
      setDraft(pending.current);
      pending.current = null;
    }
  }, []);

  useEffect(() => {
    if (!remote) return;
    if (remote.Revision !== adoptedRevision.current) {
      adoptedRevision.current = remote.Revision;
      pending.current = null; // C# replaced the draft: drop our unsent edits to the old one.
      if (timer.current !== undefined) window.clearTimeout(timer.current);
      timer.current = undefined;
      setLocal(remote);
    } else {
      setLocal((cur) => cur ?? remote);
    }
  }, [remote]);

  // Send any pending edit when the panel closes.
  useEffect(() => flush, [flush]);

  const update = useCallback((fn: (d: DraftDto) => DraftDto) => {
    setLocal((cur) => {
      if (!cur) return cur;
      const next = fn(cur);
      if (next === cur) return cur;
      pending.current = next;
      if (timer.current !== undefined) window.clearTimeout(timer.current);
      timer.current = window.setTimeout(flush, PREVIEW_DEBOUNCE_MS);
      return next;
    });
  }, [flush]);

  return { draft: local, update, flush };
}
