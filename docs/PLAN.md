# Architecte: plan

A "building builder" for Cities: Skylines II, in the spirit of Road Builder. You pick a lot size (zone
cells of 8 m, depth ≤ 6), auto-generate or paint a cell layout (building / walkway / parking / courtyard /
garden / plaza), pick a style, and the mod generates zoned growable buildings for levels 1–5. Distinct
geometry at L1 → L3 → L5 by default; every level is registered so CS2's level-up works.

## Architecture

```
src/Architecte.Core      netstandard2.0, PURE C#: no Unity, no Game.dll, no Colossal.*
  Math/        Vec2/Vec3/Vec4/Rgba32/RectXZ, DeterministicRandom (SplitMix64)
  Layout/      LotLayout, CellFunction, auto-layout generator
  Config/      BuildingConfig (+ JSON serializer, hand-written: no package deps)
  Generation/  contracts (ILayoutGenerator, IBuildingStyle, ITextureThemeGenerator, ILodGenerator,
               LevelEnvelope), level progression, BuildingGenerator orchestrator
  Massing/     MassVolume/BuildingMassing (composition of extruded volumes)
  Styles/      style implementations (vanilla default + metropolis-inspired styles), shared mesh kit
  Geometry/    MeshData (plain vertex/index data), mesh kit primitives
  Lod/         LOD generation from massing
  Textures/    procedural texture themes, atlas layout, TextureImage
  Stats/       households / jobs from floor area (mirrors the game's formula)
  Export/      OBJ/MTL writer, PNG encoder (zlib via DeflateStream)
tests/Architecte.Core.Tests   net8.0 xunit: `~/.dotnet/dotnet test`
tools/Architecte.Preview      net8.0 console: writes sample buildings as OBJ+MTL+PNG to preview-out/
src/Architecte.Mod            net48 game layer (thin): prefab registration, ECS, save/load, UI bindings
src/Architecte.Mod/UI         Gameface React/TS UI module (webpack), Road Builder-style
```

Determinism is a hard rule. A building is saved as its `BuildingConfig` (id, size, zone, style, seed,
cells, generator version), never as meshes. It is regenerated on every load. All randomness goes through
`DeterministicRandom`, never `System.Random`. Avoid float-order-dependent hashing, and don't iterate
`Dictionary` order into geometry.

Budget for the RTX 2060 (6 GB):
- One material per style. All styles share a texture atlas per theme: albedo, normal and mask at
  ≤ 1024² (tiles 128–256 px), so a few MB of VRAM per theme.
- Facades are built from atlas tiles, one quad per bay × storey, so they never need UV wrapping.
- LOD0 targets ≤ ~8k triangles for a large tower and ≤ ~2k for low-rise.
- LOD1 (massing boxes with far-facade tiles) ≤ 25 % of LOD0. LOD2 is ≤ 12 boxes. LOD3 is one box.

## Auto layout (generator versions)
`BuildingConfig.GeneratorVersion` picks the auto-layout planner; a saved design keeps its version, so it regenerates
identically (`LegacyLayoutGoldenTests` hashes every v1/v2 layout up to 8x6). New designs get the current version.
- v1/v2: per-zone rectangle templates (`AutoLayoutGenerator.CreatePlan`, plus the large-lot perimeter pass beyond
  8x6); v2 adds driveways (Road cells) to auto parking.
- v3 (current): `Layout/PlotGrowthPlanner.cs`. Building masses are seeded (street front first, Poisson-disc spacing,
  perimeter zones along the lot lines), grown competitively as rectangular wings (lengthen / thicken / sprout L-T-U
  wings, weighted for frontage, lot edges and calm outlines), joined by one-cell links into one footprint; then
  courtyards / gardens, a region-grown parking area laid out as aisles with driveways along buildings and lot edges,
  plazas and passages. Eight candidates per design are validated and scored; the best wins. Underground mode plans
  no surface parking. Partial manual fills only the Empty cells, as before (planned driveways are re-laid around
  the painted cells). Preview: `Architecte.Preview --layout-maps <dir> [--sizes 8x6,16x12] [--render]`.
- v3, big lots (more than 48 cells, at least 8x6): `Layout/BlockArchetypes.cs` composes the candidates instead of free
  growth (still best of 8, scored on coverage goal, parking, tidy open space). Housing, mixed use and offices: perimeter
  blocks of one wing thickness (closed courtyard blocks split by straight cross wings into rectangular courtyards,
  open U / comb facing the garden, offset H / Z, forecourt U, slab with end returns; mixed use and offices a corner
  entrance plaza); surface parking as a tidy service court along the back or one side. Commercial: box / L / strip
  mall with a car park of double-loaded aisles, a small frontage plaza, planted edges. Industrial: shed (with office
  front, side hall, rear hall or loading recess), loading yard beside and behind it, drive and staff parking. Low-density
  housing: a row of terraced / semi-detached houses (pairs stepped back), a court of terraces, or a villa with wings;
  the vanilla style draws long house rows (and stepped pairs) on these lots as separate homes with their own gables
  (v3 configs only). Partial manual fills fall back to the growth plan if the archetype plan leaves validator errors.

## Pipeline

```
BuildingConfig ─► LotLayout (manual cells, or ILayoutGenerator fills Empty cells)
              ─► for each geometry level L in GeometryLevels:
                    LevelEnvelope(zone, density, L)
                    style.BuildMassing(...) → BuildingMassing
                    style.BuildMesh(massing, layout, atlas) → LOD0 MeshData
                    lodGen.Generate(...) → LOD1..n
                    Stats(massing, zone, level) → households / jobs
              ─► TextureSet for style.TextureThemeId (cached per theme, shared by all buildings)
```

## Ownership (one owner per area)

| Area | Owner | Paths |
|---|---|---|
| Contracts, orchestrator, preview tool, integration | lead | `Math/`, `Generation/Contracts.cs`, `Generation/BuildingGenerator.cs`, `tools/` |
| Layout, auto-gen, level progression, config JSON, stats | layout agent | `Layout/`, `Config/`, `Generation/LevelProgression.cs`, `Stats/` |
| Mesh kit and styles, OBJ export | mesh agent | `Geometry/` (except `MeshData.cs`), `Styles/`, `Export/Obj*` |
| Procedural textures, atlas, PNG export | texture agent | `Textures/` (except contracts), `Export/Png*` |
| LOD generation | LOD agent | `Lod/` |
| Game integration (prefabs, zones, levels, save/load) | game agent (after research) | `src/Architecte.Mod/` (C#) |
| UI | UI agent (after research) | `src/Architecte.Mod/UI/` |

Contract files (`Math/Vec.cs`, `Geometry/MeshData.cs`, `Textures/TextureImage.cs`, `Massing/Massing.cs`,
`Layout/LotLayout.cs`, `Layout/CellFunction.cs`, `Config/BuildingConfig.cs`, `Generation/Contracts.cs`)
are owned by the lead. Request changes; don't make them silently.

Parallel builds: every agent builds and tests with its own artifacts path, e.g.
`~/.dotnet/dotnet test --artifacts-path /tmp/claude-1000/s/106705100985/scratchpad/art-<area>`, so
concurrent builds don't trample each other's obj/ folders.

## Game integration approach (from Road Builder, adapted)

- Configs live in `ModsData/Architecte/*.json` and are loaded at mod start, so prefabs exist before a save
  loads. Each one is also embedded in the save through an `ISerializable` component, so a save works on
  another machine: Road Builder's pattern.
- Each config produces five `BuildingPrefab`s (`{Id}_L1` … `{Id}_L5`) with `SpawnableBuilding` (zone, level).
  Each has an `ObjectMeshes` component pointing at runtime `RenderPrefab`s whose `GeometryAsset` and
  `SurfaceAsset` are created in memory from core `MeshData`/`TextureSet`. Exact APIs: see the research
  report (pending).
- Sharing: export/import a config as a compact JSON string through the clipboard or a file in
  `ModsData/Architecte/shared/`. An online catalogue like Road Builder's is out of scope.
- UI: a Gameface React module with a toolbar button. The panel has a lot-size picker, a cell painter grid,
  auto-gen and reseed buttons, a style picker, a level preview selector, stats, and save/delete/export.

## Milestones

1. Core contracts and test infrastructure. **Done.**
2. Core areas in parallel: layout/auto-gen, mesh kit and styles, textures, LODs. All headless-tested, with
   OBJ/PNG preview.
3. Game spike: one hard-coded runtime building prefab that grows in a zone. Needs Jacob to test in game.
4. Full integration: config → prefabs for L1–L5, save/load, level-ups.
5. UI.
6. Optional CC0 texture packs (source and licence recorded in `docs/ASSET_LICENSES.md`).

## Long-term goal: service and utility buildings

The user's direction (2026-12-28): beyond zoned growables, Architecte should eventually generate **service and utility buildings**: power production, water and sewage, police, fire, and later others (health, education, ...).

Design implications to respect now, so this stays possible:
- **Keep the core prefab-kind agnostic.** Layout, massing, meshing, textures and LODs must not assume "zoned growable". The zone/density/level/stats parts are one *profile*. A service profile would replace them with a capacity/role description.
- **Game layer: clone function from a vanilla template.** A service building takes its functional components (e.g. PowerPlant / WaterPumpingStation / PoliceStation / FireStation data, service coverage, upkeep, pollution, vehicles) from a chosen vanilla prefab, scaled to our footprint. It is placed as a normal (non-spawnable) building through the toolbar or our tool, not grown from zones.
- **Site elements become functional:** road and parking cells become vehicle bays and garages, plus spawn locations for service vehicles (fire engines, police cars). The SiteLanes and invisible-net work should be reusable for that.
- **Upgrades/extensions** (vanilla service building upgrades) map to optional extra volumes.

Detailed design, phases and the prefab-dump tool: `docs/SERVICES_DESIGN.md`.
