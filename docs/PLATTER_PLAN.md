# Plopped Architecte lots (Platter-style route) vs in-zone Route A

P0, P1, P3 and the lot-first plot flow (P2/P4 done the vanilla way) are implemented (see the "Status" sections at the end). Decompile refs are relative to the decompiled `Game` assembly. Route A (zone blocks) was dropped: plots are the only way to build (see "Status: plots only" at the end; history in `docs/ROUTE_A_WORLDPAINT.md`).

## Summary
- Plopped lots are feasible without Harmony patches. Every level prefab (L1–L5) of the design gets only the empty `PlaceableZonedBuildingData` tag, added by our own ComponentBase. Not the vanilla `PlaceableZonedBuilding` component: that forces level 5 and gives signature behaviour.
- What the tag does:
  - Never condemned: `Game.Buildings/ZoneCheckSystem` skips tagged buildings.
  - Never abandoned: `BuildingUpkeepSystem.cs:278`.
  - Still levels up: `LevelupJob.SelectSpawnableBuilding` (`BuildingUpkeepSystem.cs:761`) needs the same zone, level+1 and the same lot size. Our `ArchitecteLevelupRemapSystem` keeps the same design.
- Catch: `BuildingInitializeSystem` doesn't write the spawn-group zone on tagged prefabs. `ArchitecteSpawnGateSystem` must set it on L2–L5, or level-ups silently stop.
- The Zones-menu tile uses the same mechanism as our service shortcut tiles.
- A lot must sit on a road. `RoadConnectionSystem` needs the lot front within 8.4 m of a road edge, and rent, level-up deliveries and renter paths all depend on that edge.
- Levelling UI: vanilla `LevelSection` hides itself for tagged prefabs. We recompute zone, level, max level and progress (= condition ÷ `GetLevelingCost`) in `ArchitecteInfoSection` and render them with the vanilla LevelSection component. About 1–2 days. Only tagged buildings need this.
- Proposed size cap: 16×12 cells. Textures are a shared atlas and facade triangles are capped, so VRAM stays flat. Levelling speed doesn't depend on size.

## 1. Zones menu tile + size picker
- **Existing pattern:** `Prefabs/ArchitecteShortcutPrefab.cs`. It's a plain PrefabBase with a UIObject. Vanilla tools reject it, and `BuildInCityToolSystem.TrySetPrefab` accepts it. `GetPrefab() => null` clears the toolbar selection.
- **Option (a), recommended:** a new `UIAssetCategoryPrefab` "ZonesArchitecte" whose `m_Menu` is the Zones `UIAssetMenuPrefab` (found through any ZonePrefab's `UIObject.m_Group` → `UIAssetCategoryData.m_Menu`). It holds one shortcut tile per zone kind (new field `m_ZoneKind`). Opening the tab auto-selects its first tile (`ToolbarUISystem.SelectAssetCategory:798` → `GetFirstUnlockedItem`), which activates our tool.
- **Option (b):** append a tile to each vanilla zone category with a high priority, like the service tiles.
- Extend `ToolbarCleanup.ForgetShortcutSelection` to the new tiles.
- **Size picker:** a new panel state, a W×D grid of squares (hover to highlight, click to pick). It reuses the GridPainter styles. Caps come from new `LotLayout.MaxPlopWidth/MaxPlopDepth`.

## 2. Placement free of zone blocks
- Vanilla buildings get `PlacementFlags.RoadSide` (`BuildingInitializeSystem.cs:~1098–1160`). Because of that flag, `ObjectToolSystem` uses `Snap.NetSide` (`ObjectToolSystem.cs:3834`) and samples height at the lot front (`CalculateHeight:1674`). Our L1 prefab has `PlaceableObjectData` (`BuildingPrefab.cs:35`), so `ObjectToolSystem.TrySetPrefab` (3191) accepts it.
- **Design-first (P2).** After Build, `ActivatePrefabTool(L1)`. Vanilla then gives us:
  - snapping and rotation
  - the overlap error
  - replacing growables under the lot
  - Relocate
- **Lot-first (P4).** New `BuildToolMode.Plop`:
  - Find the nearest road edge with `Net.SearchSystem` and put the lot front under 8.4 m from it, optionally snapped to 8 m.
  - Validity: check the object tree (non-growables red, growables yellow = replace), the net tree for roads crossing the lot, and water and slope.
  - Then lock the lot, go to Editing, then Build. `LotSpawner.CreateDefinition` spawns at the stored transform with `ZoneLot=false`.
  - Generalise LotFrame to a frame (centre, forward, right, W, D), shared with Route A's overlay and painting.
- **Road required.** `RoadConnectionSystem.cs:78–92`. Without a road edge the building gets the no-road notification, no rent base, no deliveries and no renter paths. `BackAccess` (line 529) could come later.
- **Cells under the lot.** `CellOccupyJobs.cs:101` overrides them with the building's zone. Tagged prefabs get `OverrideZone` but not `DeleteOverridden`, so a road dragged through the building is blocked and doesn't bulldoze it.
- **Renters.** `PropertyProcessingSystem` lists any building with `BuildingPropertyData`, and `*FindPropertySystem` doesn't care about zone blocks.
  - Rent = `GetRentPricePerRenter(props, level, lotSize, landValue[roadEdge], areaType)`.
  - Demand sees the free properties.
  - The `PlaceableZoned` instance component isn't added.

## 3. Levelling
- **Vanilla flow.**
  - `BuildingUpkeepJob` (170–295) moves `BuildingCondition`.
  - When condition ≥ `GetLevelingCost` (`BuildingUtils.cs:373`: properties × 4^level × 40 for residential, ×160 for commercial/industrial), the building requests level-up resources by truck, which needs the road edge.
  - `LevelupJob` (700–757) calls `SelectSpawnableBuilding`: same spawn-group ZoneType, level+1, identical `m_LotSize`, access flags, at least as many households, same resources, within `GetMaxHeight` (unlimited with no zone cells under the lot). The result goes to `UnderConstruction.m_NewPrefab`.
- **Fixes for tagged buildings.**
  1. Spawn gate writes the real zone on L2–L5 and keeps None on L1. This is load-bearing.
  2. The remap system already forces the same design's next level.
  3. They never abandon, so condition can sink indefinitely. Show "struggling" in our UI, or add a level-down rule later.
  4. They're never condemned.
- **Save load.** `RequiredComponentSystem.cs:2183` re-syncs instances to the prefab archetype on load, which is harmless.
- **Never remove the tag** from a design with deep or off-zone lots: those buildings would be condemned within about 22 in-game minutes. So `BuildingConfig.Plopped` is set when the design is created and can't be changed. The kill switch hides the tile and tool but never strips tags.

## 4. Levelling UI
- **When vanilla hides its section.** `LevelSection.Visible()` is false when the prefab is tagged, the building is abandoned, it has no Renter, or it isn't SpawnableBuildingData. Tagged buildings also lose the level infoview colour and VisualCustomizeSection.
- **What `ArchitecteInfoSection` writes, for tagged prefabs only:**
  - zone, level, max level
  - under construction, progress
  - condition vs levelling and abandon cost
  - upkeep (`ConsumptionData.m_Upkeep`)
  - rent (`PropertyRenter.m_Rent`)
  - residents and workers
  - free properties
- **Rendering.** `InfoSection.tsx` renders it with `components["Game.UI.InGame.LevelSection"]` captured in `moduleRegistry.extend`, with a plain-row fallback inside SectionGuard.
- Untagged buildings (Route A) keep the vanilla section.

## 5. Size limits
- **Game.** No hard cap on `m_LotSize`; large service buildings already exceed 8×6.
- **Ours.**
  - VRAM is flat; meshes grow with the footprint but stay budgeted.
  - Generation time grows with cell count.
  - Collision and terraform on slopes get ugly on big lots.
- **Cap.** Plopped lots up to 16×12 (128×96 m). Route A depth stays ≤ 6.
- **Status (P3 done).** One 16×12 limit for every design (`LotLayout.MaxWidth/MaxDepth`; `IsLarge` = beyond 8×6).
  Lots up to 8×6 generate byte-identically to before (checked over all 2160 style × zone × density × size combos).
  Large lots: residential / mixed / office auto plans are hollowed into perimeter blocks (wings ≤ 2 cells, 3 for
  offices; courtyards ≤ 7 cells, split by cross wings); podiums wider than 70 m get up to three towers; LOD2 may use
  20 boxes; prop caps scale up to ×2 and boundary segments to 128. Zone-block picking keeps depth ≤ 6
  (`LotPicker.MaxLotDepth`) but drags up to 16 wide. Share codes are JSON, so no v2 was needed: old mod versions
  reject a 16×12 code with a readable "Width 16 must be 1..8".
- **Core changes.**
  - Per-kind limits in `LotLayout`, applied in `LayoutValidator:100`, `BuildingConfigSerializer:262`, `LotPicker` and `ArchitecteUISystem:17`.
  - Share code v2.
  - Audit `AutoLayoutGenerator`, `Massing`, `BasementParking`, `PropPlanner`/`BoundaryPlanner` and `SiteLanes` for assumptions that depth is ≤ 6.
  - Relax the LOD2 box rule.
  - Update preview and thumbnail framing and the grid painter.
  - Tests at 16×12.

## 6. Risks, saves, kill switch, tests
- **Risks.**
  - The spawn-group write is load-bearing.
  - Never abandoning is a balance change.
  - Relocating with renters is untested.
  - Tagged buildings block roads.
  - Generation time on big lots.
  - P4's own validity checks may disagree with the game's: re-check on Build and fall back to the vanilla object tool.
  - Odd signature tooltips.
- **Mod removal.** The buildings vanish (missing prefab), as today. A Platter lot leaves bare land; a Route A lot leaves zoned cells that vanilla refills.
- **Kill switch.** `Setting.PloppedLots` hides the category and tile and refuses Plop mode.
- **AutoTest.**
  - `"plop": true` on a new map: place 12×10 behind the road block, then assert not condemned, RoadEdge set and renters > 0.
  - Force condition to the levelling cost, then assert L1→L2→L3 stays the same design.
  - Check the info section JSON.
  - Save/load.
  - In the Benchmark city: plop over growables, edit zones next to it, check it isn't condemned.

## 7. Phases (Platter route)
| Phase | Work | Days | Ships alone? |
|---|---|---|---|
| P0 | Tag component, `BuildingConfig.Plopped`, spawn-gate zone on L2–L5, autotest on ≤ 8×6 | 1–1.5 | yes ("protected design") |
| P1 | Levelling info section | 1–2 | yes, with P0 |
| P2 | Zones-menu Architecte category + tiles, size picker, design-first placement via ObjectToolSystem (≤ 8×6) | 1.5–2 | yes |
| P3 | Core size raise to 16×12 | 2–4 | yes |
| P4 | Lot-first in-world plop, shared frame overlay | 2–3 | optional |
| P5 | Relocate/edit/replace for tagged, removal + Benchmark tests, docs | 1–2 | — |
| Total | | ~8.5–14.5 | |

## 8. Platter route vs Route A
| | Route A (in zone blocks) | Platter route (plopped, tagged) |
|---|---|---|
| Max lot | Depth ≤ 6 (deeper is always condemned). Width can span adjacent zoned cells on one straight road side; can't cross nodes. About 16 wide | Whatever we allow (16×12), anywhere on a road |
| Flow | Drag along the road and away from it, paint in the world, Build. Fast; the lot shape follows the road | Zones tab, size, plop (or design then plop), editor, Build. One more step, full freedom |
| Vanilla compat | Full: zoning, condemnation, abandonment, vanilla level section and infoview | Signature-like: own level UI, no infoview, blocks roads, Relocate |
| Other mods | Works with zoning mods and on Platter's parcels | Zone-block mods ignore these buildings; no conflict with Platter |
| Mod removal | Cells refill with vanilla growables | Land is left empty |
| Levelling / demand | Vanilla (+ remap); abandonment can demolish | Same levelling via remap + spawn-gate fix; never abandoned; extra UI |
| Risk | Low–medium; road edits can condemn wide multi-block buildings | Medium; load-bearing fix, permanent tag, own checks in P4 |
| Effort | ~6–10 d (depth drag 0.5–1, painting 2–3, multi-block width 2–3, width > 8 core 1–2, tests 1) | ~8.5–14.5 d |

**Coexistence is recommended.** Both routes produce the same BuildingConfig and use the same editor; they differ in the Plopped flag, the limits and where the lot comes from. Route A stays the default "New building" flow. The Zones-menu tab offers "Large lot" for anything deeper than 6 or off-grid. Built once and shared by both:
- the size raise
- the frame overlay
- in-world painting
- the levelling section

Suggested order:
1. P0+P1
2. Route A depth drag + painting
3. P2
4. P3
5. Route A multi-block width
6. P4, only if still wanted

**Note on the real Platter.** We understand its parcels carry their own zone blocks. That isn't verified, because Platter isn't installed here. Copying it would keep vanilla levelling but would inherit the depth limit of 6, conflict with Platter itself, and need custom block ownership. Not recommended.

## Status: P0 + P1 implemented

Jacob's decisions: every zoned Architecte design is protected (not only big lots), plopping will be free and not
blocked by demand, sizes go up to 16×12 later (P3).

**P0, protected designs.**
- `Prefabs/ArchitecteProtectedGrowable` (our ComponentBase) adds only `PlaceableZonedBuildingData` to L1–L5 of every
  zoned design, in `ArchitectePrefabSystem.CreateBuildingPrefab`. Service designs are not zoned and don't get it.
  There is no `BuildingConfig.Plopped` flag: with every design tagged it would always be true.
- `ArchitecteSpawnGateSystem` writes the real spawn-group zone on L2–L5 of tagged prefabs and keeps None on a
  place-only L1 (core rule `ProtectedLevelling.SpawnGroupUsesRealZone`). It re-applies in the same frame whenever a
  growable prefab entity is `Created`: the first load and `PrefabSystem.UpdatePrefab` (library Save), which replaces the
  prefab entity with a fresh one (spawn group back to None). It also invalidates the registry's entity map then.
- The same system corrects the upkeep: `BuildingInitializeSystem` computes it as level 2 for tagged prefabs
  (signature rule); we recompute `PropertyRenterSystem.GetUpkeep` with the real level.
- `ArchitecteLevelupRemapSystem` is unchanged: it rewrites whatever `LevelupJob` picked to the same design's next level.
- `LotSpawner.IsReplaceableGrowable` keeps our own tagged buildings replaceable by the tool.
- Names: the game names tagged buildings after the prefab (`NameSystem`) and shows the prefab description, so
  `PrefabLocale.SetZonedDesign` registers the design name and a "protected" description for every level prefab.
  The building name is the street address again thanks to a small Harmony transpiler (`Patches/AddressNamePatch`):
  in `NameSystem.GetName` and `GetId` the one `HasComponent<PlaceableZonedBuildingData>` check answers "no" for our
  zoned prefabs, so they take vanilla's growable path (custom name, then "<number> <road>", "<brand>, <number>
  <road>" for companies). The design name stays in the Architecte info section; the description section keeps the
  "protected" text. Harmony is `Lib.Harmony` 2.2.2 (MIT), like Road Builder; `0Harmony.dll` ships next to our dll.
- Saves: the tag is a prefab component; instances don't change. Buildings in existing saves are protected as soon as
  the prefab carries the tag. (`RequiredComponentSystem`'s instance re-sync only converts parks; it doesn't touch us.)

**Kill switch: none, on purpose.** Taking the tag away while buildings exist puts them back under `ZoneCheckSystem`.
Today's lots (≤ 8×6) sit on cells zoned with their zone, and `CellOccupyJobs` keeps overriding the cells under a
tagged building back to its zone, so they would usually survive. Deep or off-grid lots (P3/P4) would be condemned
within ~22 in-game minutes. A setting that strips the tag is therefore not offered; a future kill switch may only hide
the Platter tile and tool.

**P1, levelling UI.** `ArchitecteInfoSection` writes `levelling` for tagged buildings: what `LevelSection.OnUpdate/
OnProcess` compute (zone, level, max level = the design's top level, under construction, progress = condition ÷
`BuildingUtils.GetLevelingCost` with the city modifiers), plus condition, leveling and abandon cost, trend, upkeep,
rent per renter, households/residents, workers and free properties. The section now sits right after vanilla's
LevelSection in the middle list (reflection, falls back to appending). `InfoSection.tsx` renders the level bar with
the game's own component (`components["Game.UI.InGame.LevelSection"]`, captured in the section-map extend callback)
under group "LevelSection" so its tooltips resolve; it falls back to plain rows inside its own error boundary.

**Behaviour changes to know.** Never abandoned (condition can sink: the inspector shows "Struggling"); roads drawn
through a building are blocked instead of demolishing it; Relocate appears in the inspector (untested with
renters); bulldozing asks for confirmation; the level infoview doesn't colour our buildings; no colour-variation
section.

**AutoTest** `"protected": true` (`Systems/AutoTest/AutoTestSystem.Protected.cs`): see the class summary. Passed in
game (2026-12-29, 0 failures) with `sample_vanilla_Residential_Medium_5x3`: tag + spawn groups (L1 0, L2–L5 zone)
on all levels, upkeep per real level; zone changed and then removed under it: not condemned (the cells are
overridden back to its zone) while the vanilla 2×2 control next to it was condemned; L1→L2→L3 through the game's
LevelupJob (5×3 has no vanilla candidate, so only the gate's spawn group made it possible) and the remap; inspector
JSON with the vanilla LevelSection hidden; all of it again after save + reload. Inspector: the vanilla level bar
(zone, 3/5) above the Architecte section, design name as the building's title.

## Status: lot-first plot flow

Both routes are lot-first (Jacob's decision). The plot route uses the vanilla object tool instead of an own Plop mode,
so snapping, rotation (right-click), the red overlap check and replacing growables are the game's.

**Flow.** Zones menu → **Architecte** tab (`Prefabs/PlotTiles.cs`: a `UIAssetCategoryPrefab` whose `m_Menu` is the Zones
menu found through a ZonePrefab's `UIObject.m_Group`; icon = the mod icon) → its only tile **Architecte plot**
(`ArchitectePlotTile`, a shortcut-tile variant). Opening the tab auto-selects the tile, whose tool
(`Systems/Plots/PlotPickerToolSystem`, a no-op tool that returns the tile from `GetPrefab` so the menu stays open) shows
the size picker (`UI/src/components/PlotPicker.tsx`): a 16 × 12 grid, hover grows W × D from the front-left corner, the
road strip marks the front, the label reads "W × D cells (W·8 m × D·8 m)", the last size is remembered (session).
A click → `PlotUISystem.Pick` → `PlotPrefabFactory.Request` → once the prefab entity is initialised,
`ToolSystem.ActivatePrefabTool(plot)`: the vanilla object tool places as many plots as the player clicks, a small
card shows the size, the count, "Change size" and "Done". Escape in the object tool (object tool → default tool)
returns to the picker; Escape / right-click / X in the picker closes it (and clears the toolbar selection).
`ToolbarCleanup.ForgetPlotSelection` forgets the tile / tab so reopening the Zones menu neither reopens the picker nor
lands on our tab.

**Designing.** Inspector → "Design this plot" → the panel in plot mode: "Design plot" tab = the editor with the size
locked to the plot (edits of another size are not written back); "Place existing" = library designs of exactly that
size, a card builds it on the plot (`PlotSystem.BuildExisting`, no new design). Edits reach C# through the usual
debounced `SetDraft`; `PlotUISystem` writes them to the plot's draft after 20 quiet frames, and at once on Build,
on close and when another draft is loaded, so closing and reopening keeps them, and they are saved with the city
(`ArchitectePlot` serialises the draft). Build → `PlotSystem.Build` (saves a new design, orders it on the plot); the
panel closes when the building is spawned. A new plot's draft starts from the player's last zone / density / style /
massing / levels (`Systems/UI/DraftChoices`, session), auto layout with the current generator (v3), a random seed.

**Saves.** `PlotSaveSystem` writes one `ArchitectePlotSizesRecord` ("3x2,12x10") per save. On load every size the save
mentions (the record and each plot's own `ArchitectePlot` data) whose plot prefab doesn't exist is requested at once
(and so remembered in plot-sizes.txt). Plots read before their prefab existed are placeholders until the save is
loaded again, so the player gets a "load this save again" dialog, like for embedded designs.

**Failed builds.** A plot's Build must save the design first (registration creates the prefabs from the library
entry; the order waits for them), so "save only once built" isn't possible. Instead the order carries
`DeleteDesignOnFail`: when it fails (plot bulldozed meanwhile, registration problem, timeout), `LotSpawnSystem` deletes
the just-saved design and its thumbnails again unless a building uses it. The plot keeps its draft (it is written
back before the build), so nothing the player designed is lost while the plot exists.

The temporary "Dev: place a 4×4 plot" setting is gone.

**AutoTest** `"plot": true` with `"loadSave": "Benchmark"` (`Systems/AutoTest/AutoTestSystem.Plot.cs`, see the class
summary): tab → picker → Pick 12 × 10 → vanilla placement (red check, road-side snap, click) → default draft from
the last choices → placing ends and the new plot opens in the editor (`plot.autoOpenEditor`) → close it, reopen the
picker → Pick 3 × 2 → Escape back to the picker → Close → bulldoze guard (the failed order's design is
deleted) → editor write-back, size lock, close + reopen → save (sizes record) → reload → inspector "Design this plot"
→ the editor's Build on both plots → Place existing on a third → 4 min simulation: road edge, not condemned, renters.
UI states for an external capture: `autotest/plot_ui_ready.txt` / `plot_ui_ack.txt`. `"plotCheckOnly"` after a restart
with plot-sizes.txt moved away checks the sizes-from-save path and the reload.

## Status: plots only, one zone variant per design (2026-12-29)

**Route A removed.** The zone-block "Build in city" tool (`BuildInCityToolSystem`/`BuildInCityUISystem`, the lot
drag/stepper/tool-options arrows, "Change lot", `BuildInCity.tsx`, `buildTool.ts`, `ToolOptions.tsx`, the drag/hover
part of `Core/Placement/LotPicker`) is gone. Every way to build goes through plots:
- panel **New building** → `PlotOpenPicker` → the size picker (panel closes);
- a service menu's Architecte tile → `PlotPickerToolSystem.TrySetPrefab` accepts it (it is an `ArchitecteShortcutPrefab`
  like the plot tile) → the picker; plots placed from it start as that service type (`PlotSystem.NextServiceType`);
- panel **Place existing** → `PlotPlaceDesign(id)` → plots of the design's size with the vanilla object tool; each
  placed plot is built as the design at once (`PlotSystem.BuildExisting`, construction site), the tool stays on for
  more copies. Service designs keep their own prefab: the vanilla object tool places it directly.
What stays from the block route: `LotSpawnSystem` block orders, `LotAnalyzer` and the evaluate/fit part of `LotPicker`
(the AutoTest harness puts test buildings on zoned test roads with them), zone writing on block orders.

**Zone variants.** A design used to register 5 level prefabs for every zone matching its kind/density (EU, NA, region
packs: up to 15 zones). Now (`Core/Placement/ZoneVariants.cs`, `DesignRegistrar.SelectVariants`):
- place-only: ONE base-game variant per city theme seen (`VariantIndex.Themes`, recorded on every city load; both EU
  and NA until one is known). Boot registration runs before any city, so the theme can't be read then; a city of a theme
  the design has no variant for re-registers it with that theme before the plot is built (`LotSpawnSystem.WantsThemeVariant`).
- grow-naturally: every base-game zone of the same type and density (`VariantPlan.BaseZoneNames`, minus prefabs with a
  `ContentPrerequisite`/`AssetPackItem`); never region packs, DLC or modded zones.
- always: variants used by placed buildings (`ModsData/Architecte/variants.txt`, recorded on spawn, on save and on
  load). Nothing else: no first-run window that keeps every base variant for existing designs (the mod isn't released;
  the only older saves are our own). Older builds' `legacy=` lines are ignored and dropped on the next write.
- safety net: a save whose building uses a variant that matches its design but isn't registered (placeholder) gets it
  recorded and registered, and the player is asked to load the save again (`DesignMigrationSystem.RecordUsage`); no
  rebuild, so level and residents stay. The next boot registers it before any save is read, so each city asks once.
  Variants whose zone no longer matches the design are rebuilt as before.
- one reload dialog per load (`Systems/ReloadPrompt`): designs added from the save, unregistered variants and plots of
  unknown sizes are reported there and shown together ("Architecte: load this save again") after the post-load scan,
  once the registrations and plot prefabs exist, so reloading right away binds everything.
Find It hiding (`AssetBrowserVisibility`) is gone: level prefabs are titled "Name", "Name (L3)", and "Name (EU Commercial
Low)" where several variants exist; plots "Architecte plot W×D"; decorative prop copies carry the vanilla prop's name.

**Plot creation cost (2026-12-29).** Creating a plot prefab took ~160 ms (16 sizes at boot: 2.6 s), almost all of it
`PrefabLocale.Refresh` calling `LocalizationManager.ReloadActiveLocale`: it re-reads every locale source of the game and
all mods and fires `onActiveDictionaryChanged`, which re-renders the UI and rebuilds every road-name label and district
name mesh (`AggregateMeshSystem`, `AreaBufferSystem`). That was the hitch on picking a new size, and the same call ran
after every design registration (Build, library Save). Refresh now writes the changed keys straight into the en-US
fallback dictionary and the active one (the UI translates through a synchronous `activeDictionary` lookup), which also
fixes new names not showing in other languages. The mesh + geometry file of a plot take ~1 ms (44 vertices); the shared
material (5 small textures, ~35 ms) is now made at boot. Plots stay on demand (only sizes in use exist, so Find It lists
only those, all titled "Architecte plot W×D"); the log line "Plot prefab … created … in N ms" has the per-size time.

**Rear access (2026-12-29).** A driveway that reaches only the back or a side edge of the lot (core `SiteLanes`) gets
street entries on that edge; each is a dead end of the invisible drive pathway. The road found it (GenerateEdgesSystem
`FindNodeConnections`), but `Net/ReferencesSystem` dropped the attachment: `AllowConnection` rejects a link that crosses
the lot's back / left / right edge unless the building prefab has `BackAccess` / `LeftAccess` / `RightAccess`, and
`ValidateConnection` rejects a dead end pointing backwards or sideways without them. `SiteLaneBuilder.AccessFor` now sets
the prefab's `m_AccessType` from the entry sides (left = lot x 0 = building-local +X). Checked in game with the rear road
drawn by the vanilla net tool after placing (`rearRoad` + `rearRoadTool`): the back entry is in the road's ConnectedNode
buffer, the road builds 6 connection lanes to the driveway, the car park stays a spawn location (30 vs 18 on the copy
without a road behind) and survives save + reload. A road made from a Permanent creation definition (the harness without
`rearRoadTool`) never attaches dead ends that already exist: vanilla matches them only against the Temp copies the net
tool makes.

**Migration decision (2026-12-29).** `DesignMigration.Fate`: a placed copy is rebuilt only when its variant's zone exists
in this session and no longer accepts the design's kind/density. A matching unregistered variant (pack / DLC / mod zone,
or a base variant the one-variant rule doesn't register) is registered and recorded with the reload dialog; a variant
whose zone isn't loaded (pack not in the playset) is left alone and recorded, so it binds again when the pack is back.
