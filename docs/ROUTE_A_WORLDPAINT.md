# Route A: drag depth + paint cells on the lot in the world (Citystate-style), inside vanilla zone blocks

Status: **dropped (2026-12-29).** Jacob decided to keep only the Platter-style plot flow (docs/PLATTER_PLAN.md). The
zone-block route (the "Build in city" tool with its lot drag, stepper, tool-options arrows, "Change lot" and zone writing
on the lot cells) was removed from the mod: New building opens the plot size picker and Place existing places plots
built as the saved design. The depth drag described in §1 had been implemented and is gone with it; world painting (§2)
was never built. The text below is kept as the study it was.

Original status: study only. No code was written. No branch or worktree was created, and main is untouched (HEAD 0bb3e4f).
Sources: `src/Architecte.Mod/Systems/Placement/BuildInCityToolSystem.cs`, `LotSpawner.cs`, `Core/Placement/LotPicker.cs`,
`UI/src/components/{GridPainter,BuildInCity,useDraft}.tsx/ts`, `docs/RICO_SIZING.md`, and the decompiled
`Game.Tools.ToolBaseSystem`, `Game.Tools.ZoneToolSystem` and `Game.Rendering.OverlayRenderSystem`.

## Verdict

Feasible and safe, with no Harmony patches. Everything uses what our tool already uses: `ToolBaseSystem` input actions,
the tool raycast (Terrain | Zones), and `OverlayRenderSystem.GetBuffer().DrawLine(...)`, which we already call to draw the lot and its 8 m
grid. Nothing touches the world before Build. The lot stays a normal growable of at most 8 × 6 in one block, so vanilla
zoning, condemnation, level-up and the level panel behave exactly as they do today.
**Estimate: about 3–4 days**, autotest included (depth drag about 0.5–1 day, world painting about 2–3 days).

## 1. Depth drag

**Done (depth drag only; painting below is still a study).** `LotPicker.DragDepth` / `DragRect` (core, tested) and
`BuildInCityToolSystem.DragLot` / `CellAt`: the cursor's ray hit is turned into an unclamped cell of the anchor block
with vanilla `ZoneUtils.GetCellIndex` (what the zone raycast itself uses on the terrain hit), width along the road as before, depth = row + 1 once the
cursor has left the press row, clamped to 1..min(block depth, 6). Past the usable cells the lot turns red
(TooShallow) as with the stepper. The stepper / tool-options arrows follow the drag live; right-click during the
drag restores the depth from before it. AutoTest `buildNew` checks the projection on the real block
(`buildNew.dragProjection`).

- **How:** while dragging, the anchor block stays fixed, as it does today. The cursor's terrain hit is projected into the lot
  frame (`LotSpawner.LotFrame`: centre, `block.m_Direction`, right). The coordinate along the road gives the width
  (`LotPicker.DragSpan`, unchanged). The distance from the road edge gives `row = floor(dist / 8)`, so `depth = row + 1`, clamped to
  `1 .. min(UsableDepthAt(x) over the span)`, at most 6. I would use the terrain position, not `hit.m_CellIndex.y`. The zone
  raycast stops hitting when the cursor leaves the block's 6 rows or crosses into a block behind. Projection keeps working
  there and simply clamps.
- **Core (pure, testable):** `LotPicker.DepthFromCursor(localDist, maxUsable)` and `DragRect(anchor, current, grid)` → (x0, w, d).
- **Invalid states:** the depth clamps to what the block allows, as the stepper does. The lot only turns red for the existing
  reasons (Blocked, NotZoned, Occupied…). Stepper and arrows stay. The last dragged depth becomes `LotDepth` for the next hover.
- **UX decision (Jacob):** if depth always followed the cursor, a drag straight along the road would give depth 1, which
  surprises. Proposal: depth follows the cursor only once it has moved off the road row during the drag. Otherwise the stepper
  depth is kept.
- **Spanning blocks:** *depth > 6* is impossible inside the vanilla rules. Blocks are always 6 deep, and `ZoneCheckSystem`
  condemns a growable whose cells aren't visible and zoned. It would need the `PlaceableZonedBuildingData` tag plus an
  area-based free test (RICO_SIZING §4–6, 2–4 days). At that point it is essentially Route B. *Width > one block* along the
  same road side passes ZoneCheck, but it needs multi-block picking, zoning and demolition (2–3 days). Route A should stay one
  block, 8 × 6.

## 2. Painting on the lot in the world

- **Input:** in the Editing phase, `applyAction` press or hold over the lot paints the panel's current brush. The cell comes from
  the terrain hit projected into the lot frame. Core: `LotHit.CellAt(localX, localY, w, d)` → index or −1. Off-lot clicks
  are ignored. The tool raycast already stops when the cursor is over the panel (Coherent UI), so panel clicks never paint.
- **Erase:** this needs a decision. Today **right-click = `cancelAction` = Editing → Picking** (unlocks the lot; the draft is kept).
  `ZoneToolSystem` shows the vanilla pattern: in some modes it sets `secondaryApplyActionOverride` and disables cancel, so
  right-drag removes. Options: (a) right-drag erases inside the lot and right-click outside keeps stepping back. That means
  enabling both actions and checking the hit, so bindings that map both to the same button need care. (b) Alt + left erases,
  and right-click is unchanged (safest). (c) Painting with the Empty brush. I recommend (b) for the prototype.
- **Single source of truth, without races:** the draft lives in C# (`ArchitecteUISystem._working`). The panel keeps a local
  optimistic copy and sends it 150 ms after the last edit (`useDraft`). If C# wrote cells and bumped `Revision`, the panel's
  unsent edits would be dropped. **Safe design:** the tool does not write the draft. It publishes a stroke queue
  (`WorldPaint` binding: serial + [index, fn] list), and the panel applies it through the same `paint()` / `update()` path the
  GridPainter uses. Panel and world then edit the same local copy, and C# receives it through the existing `SetDraft`. The
  brush lives in TS today, so it is pushed to C# with a new trigger, used for the hover colour. The paint rules
  (hideParking: Parking → Building in underground mode; front-row/road rules at generation) stay where they are. The
  GridPainter's substitution moves into core (`CellPaintRules.Apply(brush, parkingMode)`) and is mirrored in TS. That rule is one line today.
- **Overlay:** for each cell, a filled projected quad in the function's colour (same palette as the GridPainter, using the
  resolved auto-layout cells when the preview matches), plus the existing grid lines, the road-edge marker, and a hover
  highlight on the cell under the cursor. That is at most 48 quads + about 14 lines per frame on the main thread, the same
  cost class as today's 1 quad + 12 lines. It is negligible.
- **Safety:** the overlay is immediate mode (redrawn each frame, gone when the tool stops). It runs only while our tool is
  active, so other tools are unaffected. The risk is UI desync, which the stroke-queue design avoids.
- **Correctness risk:** the draft's x axis has to map to the same world side as the built building (left/right mirroring). The
  autotest must paint an asymmetric pattern (for example one Plaza cell at x=0, z=last) and check where it ends up in the built
  building's sub-objects or lanes.

## 3. Vanilla zoning, condemnation, levelling

Unchanged from today: a growable of at most 8 × 6 on one block's visible cells, zoned by `LotSpawnSystem`. ZoneCheck
passes. Rezoning under it later condemns it as for any growable, unless we also ship the RICO tag (an independent
1–2 day item). The vanilla level panel and level-up keep working, with `ArchitecteLevelupRemapSystem` and `VanillaLevelupGuard`.
Painting changes only the draft until Build, so there is nothing to undo.

## 4. Limits and risks

- Lots stay ≤ 8 × 6, one block, and can't cross intersections or curves. This is the main limit compared with Route B.
- Right-click semantics (see §2) and bindings remapped by players.
- Small lots near the camera are fine. On a zoomed-out view 8 m cells are small: painting needs zoom, and the panel
  GridPainter remains the fallback.
- The panel can cover the lot on screen. The camera isn't moved automatically (possible later: focus the lot on lock).
- Unverified until prototyped: how drag and paint actually feel with the real mouse.

## 5. Estimate

| Part | Effort |
|---|---|
| Core: depth-from-cursor, drag rect, cell hit-test, paint rule + tests | 0.5 day |
| Tool: depth drag + lot-frame projection | 0.5 day |
| Tool: Editing-phase paint input, erase modifier, hover, coloured overlay | 1 day |
| UI: WorldPaint queue → `paint()`, brush trigger, error boundary | 0.5 day |
| Autotest step (synthetic cursor → same code path, check draft + built building + mirroring) + screenshots | 0.5–1 day |
| **Total** | **~3–4 days** |

## 6. What a quick prototype (about 1 day) would show

Depth drag plus a coloured cell overlay with left-click paint (no erase, no autotest). It would answer: does dragging depth
feel natural or surprising; is painting 8 m cells in the world precise enough at normal zoom; is the left/right mapping
right; does the panel stay in sync without flicker.
