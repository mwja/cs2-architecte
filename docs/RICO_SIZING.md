# Custom / large lot sizes for zoned growables (RICO): feasibility

Status: **study only, nothing implemented.** Read from the game decompile; file references (`Game.Buildings/ZoneCheckSystem.cs`
etc.) point into it. Today a design is capped at 8 × 6 cells (`Core/Layout/LotLayout.cs` MaxWidth/MaxDepth,
`Core/Placement/LotPicker.cs` MaxLotDepth) and is a normal growable: it lives on zone cells and the game checks it
like any other.

## Verdict

Doable without Harmony. Vanilla already has a "plopped growable": the zoned building you place with the object tool
(`PlaceableZonedBuilding`; signature buildings use it). Its marker is the prefab-level **`PlaceableZonedBuildingData`**,
an empty tag, and the systems that condemn and abandon growables skip prefabs that carry it. We can add **only that
tag** to the prefabs of a "custom size" design, through our own `ComponentBase` in `GetPrefabComponents`. We should not
use the vanilla `PlaceableZonedBuilding` ComponentBase: it forces level 5 and adds the instance component
`PlaceableZoned`, which brings signature bonuses (attraction, city modifiers, local effects, auto-spawned companies,
its own market rules). With the tag alone, our L1–L5 variants and our level-up steering keep working, as long as we
also write the spawn group zone ourselves (see risks).

Estimate: **about 1.5 to 3 weeks** for the full feature, lots wider and deeper than a block included. Most of it is
lot picking and core limits, not the protection. Protection alone, for lots up to 8 × 6, takes about 1 to 2 days.

## 1. Zone blocks: how big, how they are cut

- `ZoneUtils`: `CELL_SIZE = 8` m, `MAX_ZONE_WIDTH = 10`, `MAX_ZONE_DEPTH = 6`.
- `Game.Zones/BlockSystem.cs` (around line 410–500): each side of each road edge is cut into straight pieces of
  `baseWidth` cells (curved roads give several pieces, and a middle piece may have another width). Each run of `n`
  cells becomes `ceil(n / 10)` blocks of nearly equal width (`num13 = k·n/num12`, `num14 = (k+1)·n/num12`): for example
  11 cells → 6 + 5 and 21 cells → 7 + 7 + 7. **Depth is always 6** (`block.m_Size.y = 6`). Blocks are never merged across
  edges or nodes. `CellOverlapJobs` / `CellBlockJobs` clear `Visible` on cells covered by roads, other blocks or
  objects (with `Shared` where two blocks overlap).
- The vanilla zone spawner's vacant lots (`LotSizeJobs`, line 246) are split at more than 8 cells wide. Vanilla
  growables are therefore at most 8 × 6, which matches our current cap.

## 2. What condemns, abandons or rebuilds a growable

| System | Trigger | Effect | Skips `PlaceableZonedBuildingData`? |
|---|---|---|---|
| `Game.Buildings/ZoneCheckSystem` (ModificationEnd) | zone cells changed inside updated bounds (`Zones.UpdateCollectSystem`): painting, roads, and the building's own creation through CellOccupy | adds `Condemned` (+ icon) through `ModificationEndBarrier` when the check fails, removes it when the check passes again | **yes**: `FindSpawnableBuildingsJob` only collects prefabs with `SpawnableBuildingData` and **without** `PlaceableZonedBuildingData` |
| `Game.Simulation/CondemnedBuildingSystem` (GameSimulation, interval 64, 16 update frames) | `Condemned` | `Deleted` with probability 1/4 per visit; each building is visited every 1024 frames, so it is gone after about 4096 frames on average (~22 in-game min) | n/a (no `Condemned` is ever added) |
| `Game.Simulation/BuildingUpkeepSystem` | `BuildingCondition.m_Condition ≤ −abandonCost` (economy, not zoning) | level-down queue → `Abandoned` | **yes** (line 278) |
| `Game.Simulation/DestroyAbandonedSystem` | `Abandoned` | collapse/removal | n/a |
| `BuildingUpkeepSystem.LevelupJob` | condition ≥ levelingCost | `UnderConstruction.m_NewPrefab` = random prefab with the same zone type, level + 1, **identical lot size**, access flags, resources and ≥ households, from chunks whose shared `BuildingSpawnGroupData.m_ZoneType` is the zone | no (no check: level-up works on tagged prefabs if the spawn group is set) |
| `ZoneSpawnSystem` | vacant lots | spawns L1 prefabs from the zone's spawn group | n/a (our place-only L1 has spawn group None, `ArchitecteSpawnGateSystem`) |

How `ZoneCheckSystem.ValidateZoneBlocks` checks (lines 330–370): it walks every lot cell (`m_LotSize.x × y`, from the
building's transform) and looks it up in **every block whose bounds intersect** the lot (quad tree). A cell passes when
some block has a `Visible` cell there with the building's `ZoneType`. At least one front cell must carry a road flag
(`Roadside`). It also fails when the zone prefab is disabled (theme or DLC gone). Consequences:

- **Width > one block along the same road side: allowed by the check.** The cells can come from several adjacent
  blocks as long as all of them are visible and zoned alike. A lot cannot cross an intersection or a gap between
  edges, because there are no cells there. Lots wider than 10 cells always span blocks.
- **Depth > 6: always fails** unless a block of a road behind happens to provide visible, same-zoned cells there
  (back-to-back blocks; unreliable, overlaps usually clear `Visible`). A plain growable deeper than 6 cells gets
  condemned at the first zone update around it and is demolished within minutes.

## 3. Level-up and spawn replacement

- For a normal-size lot (≤ 8 × 6), the random level-up pick can be a vanilla prefab of the same lot size: this is
  why `ArchitecteLevelupRemapSystem` rewrites `m_NewPrefab` to the same design's next level, and why
  `VanillaLevelupGuard` re-rolls when vanilla picks one of our place-only prefabs.
- For a **custom lot size** that no vanilla prefab has (e.g. 12 × 6, 8 × 9), `SelectSpawnableBuilding` can only find our
  own prefabs of that exact size. If the design's L(n+1) exists and its spawn group carries the zone, the building
  levels up into it (and the remap keeps it the same design). If not, no candidate: the level-up silently doesn't
  happen, as in vanilla. The building is never rebuilt into a vanilla prefab.
- Spawn replacement only happens after demolition (condemned or abandoned → deleted → the zone spawner fills the
  freed cells with vanilla L1s). With the tag, neither condemnation nor abandonment happens.

## 4. The plopped-growable approach for us

**Marker:** `PlaceableZonedBuildingData` on the prefab entity, added by a tiny `ArchitectePloppedGrowable :
ComponentBase` (`GetPrefabComponents → components.Add(ComponentType.ReadWrite<PlaceableZonedBuildingData>())`) attached
to every level prefab of a design with a custom size (or of every place-only design, if we want protection
everywhere). Being a prefab component, it must be present when `BuildingInitializeSystem` first initialises the
prefab, which our registrar does anyway. It adds no instance component, so saves don't change and nothing extra is
left behind if the mod is removed.

What the tag does in vanilla (every reference in the decompile):

- `ZoneCheckSystem`: never checked, so never condemned (the point).
- `BuildingUpkeepSystem`: never abandoned for bad condition. Level-up is unaffected.
- `CellOccupyJobs` line 101: the cells under the building get its zone as an override (`Overridden`). The lot needs no
  zoning step (we could drop `ZoneLot` for these designs), and the zone spawner won't use those cells.
- `BuildingInitializeSystem` lines 843–866: **`OverrideZone`** and not `Overridable`, instead of `DeleteOverridden`.
  Roads or buildings drawn over it no longer auto-delete it (it behaves like a service building: an obstacle).
  BuildingInitializeSystem also **skips setting the shared `BuildingSpawnGroupData`** for these prefabs (they keep
  zone None).
- UI: `LevelSection` hidden (no level/progress panel), `LevelInfoviewUISystem` excludes it, `ActionsSection` allows
  Relocate, `DescriptionSection` shows the prefab description, `NameSystem` names it after the prefab (our design name),
  `VisualCustomizeSection` hidden, `PrefabUISystem` signature commercial bits, `BulldozeToolSystem` asks for confirmation
  like for a service building.
- Our own code: `LotSpawner.IsReplaceableGrowable` already refuses buildings with the tag, so the tool will never
  replace a plopped design by accident. Replacing our own plopped buildings would need a separate path.

Fallback without the tag (if the UI side effects turn out unacceptable): a system that removes `Condemned` (and the
condemned icon through `IconCommandSystem`) from buildings whose prefab is in `PrefabRegistry`. It must run after
`ModificationEndBarrier` and before `CondemnedBuildingSystem`: `UpdateAt(PreSimulation)` covers the running game,
plus a second pass early in the next frame (Modification1) for a paused game. This keeps the growable UI and
DeleteOverridden, but the icon flickers for a frame, the ordering is fragile, and abandonment protection would need the
same trick. Not recommended as the first choice.

## 5. Risks

1. **Spawn group for L2–L5**: BuildingInitializeSystem won't write `BuildingSpawnGroupData` on tagged prefabs.
   `ArchitecteSpawnGateSystem` must set the real zone type on L2–L5 itself (and keep None on L1), on every prefab
   (re)initialisation, otherwise level-ups find no candidate.
2. **Level panel gone**: the vanilla level/progress section is hidden for tagged prefabs. Show level and condition
   vs. leveling cost in `ArchitecteInfoSection` instead.
3. **No abandonment**: tagged buildings never abandon; a small balance change. Document it as "protected".
4. **Relocation** becomes available in the inspector: test moving a tagged growable with renters.
5. **Not auto-deleted when overridden**: a road dragged through it is blocked instead of bulldozing it. That fits a
   plopped building but differs from growables.
6. **Depth > 6**: the building extends past its block, over the rear area or a back-to-back block. Its cells get
   overridden and occupied there, but our lot picker only reads one block's cells. Picking must switch to an area
   test (object quad tree for buildings and props, roads, water, slope), and growables behind must be demolished
   through an object search instead of block cells.
7. **Width > 8 along a road side**: the lot must span adjacent blocks (same road edge, same side, no gap). The picker,
   `LotSpawner.ZoneCells` (now one block) and the replace list must handle several blocks. Lots can't cross nodes:
   the UI must say so.
8. **Core limits**: `LotLayout.MaxWidth/MaxDepth`, `LotPicker.MaxLotWidth/MaxLotDepth`, the share-code validation,
   the generators (massing, parking, setbacks, props), the preview and thumbnail framing, and the painter grid all
   assume ≤ 8 × 6. Large lots also raise mesh and vertex budgets.
9. **Mod removal**: as today, buildings whose prefab is missing. The tag adds no new risk.

## 6. Work estimate

| Part | Effort |
|---|---|
| `ArchitectePloppedGrowable` tag on custom-size prefabs + spawn group for L2–L5 + inspector level/condition + autotest (zone change next to it, sim window: not condemned; level-up L1→L3 on a custom lot) | 1–2 days |
| Lots wider than a block: multi-block picking along one road side, zoning/demolition across blocks, core LotPicker + tests | 2–3 days |
| Lots deeper than 6: area-based free test (quad tree, roads, water, slope), demolition behind, UI depth stepper > 6 | 2–4 days |
| Core limits, generators, share code v-bump, preview/thumbnails, painter grid scaling | 2–4 days |
| Save/load + level-up + relocation testing | 1–2 days |
| **Total** | **~8–15 days** |

Recommended order: (1) tag + spawn-group + tests on today's 8 × 6 lots (it also protects normal designs against
zoning accidents), (2) wider-than-a-block along one side, (3) deeper lots, (4) the same lot work for service buildings
(phase C), which are never zone-checked anyway.
