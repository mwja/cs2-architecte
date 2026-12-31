# Architecte: service buildings (design + phase B status)

Status: **phase B (MVP) implemented, not yet verified in game.** Sections 1-11 are the phase A design; the
"Phase B as built" section right below says what was built and where it differs. References like
`Game.Prefabs/PoliceStation.cs` point into the game decompile.

## Phase B as built

**Service types** (core `Generation/BuildingProfile.cs`, `ServiceTypes`): `police` (template `PoliceStation02`),
`fire` (`FireHouse01`), `clinic` (`MedicalClinic02`), `power-solar` (`SolarPowerStation01`), `power-gas`
(`GasPowerPlant01`, cheap to add: same code path, the fuel/resource components are copied as-is). A design is a
service when `kind = "service"`; JSON/share codes of growables are unchanged (the new keys are only written for
services). One level (`GeometryLevels = {1}`), surface parking, the appearance zone of the type (office low for
civic, industrial low for power). Road cells are vehicle bays, Parking cells staff parking. Solar: unpainted cells
become a panel field (Garden cells + tilted panel rows, `Geometry/SolarArray.cs`, trees dropped there).

**Lot size**: kept at ≤ 8×6 cells for the MVP (the lot tool, preview and share-code validation all assume it).
A solar plant is therefore much smaller than the vanilla 36×69 one; its figures scale by lot area with a floor of
only 0.01 (`ServiceScaling.PlantMinRatio`), so MW, cost, workers and upkeep per lot cell match the template: a 6×6
solar plant is 36/2484 ≈ 1.45 % of SolarPowerStation01 → ~2.9 MW, ¢21.7k, 1 worker. (The first cut clamped at 0.5×,
which made a 6×6 plant 100 MW for ¢750k, ~35× vanilla per cell.) Bigger lots are phase C.

**Scaling** (`Stats/ServiceScaling.cs`): r = floor area / template floor area (civic, clamped to [0.5, 2]) or lot
area ratio (power, clamped to [0.01, 2], `ServiceScaling.Clamp(type, r)`); applied to vehicles, capacities, production, battery, workers, upkeep (+ upkeep items),
consumption, coverage capacity, pollution and construction cost. Ranges, efficiencies, XP are not scaled.

**Prefab** (`Prefabs/ServicePrefabBuilder.cs`, `DesignRegistrar.RegisterService`): one `BuildingPrefab
"{designId}_Service"`, no SpawnableBuilding/BuildingProperties; template components copied with the game's
`PrefabBase.AddComponentFrom` (whitelist in `ServicePrefabBuilder.Copied`). Not copied: Unlockable (so service
designs are placeable without unlocking the vanilla building in the progression tree: a known MVP shortcut),
ObjectSubObjects/Lanes/Areas, terraform, effects, obsolete ids, upgrades. Electricity markers (producers only):
low-voltage markers on the lot's front edge (they LocalConnect to the road's low-voltage lines), high-voltage
markers kept relative to the template's front edge, clamped into our lot. `UIObject` in the template's toolbar
category, priority template+1, our thumbnail. Names via `Prefabs/PrefabLocale.cs` (Assets.NAME/DESCRIPTION,
LocalizationManager.ReloadActiveLocale by reflection).

**Power plants and the grid** (in-game autotest 2026-12-28: solar plant "capacity=0, no
ElectricityBuildingConnection"). Vanilla chain: `ElectricityBuildingGraphSystem` (Modification4B) looks at a
building only when it is Created/Updated; it collects its marker sub-net nodes (Node + net prefab with
ElectricityConnectionData, orphan or already valved; `FindMarkerNodes`), creates `ElectricityBuildingConnection`
(producer edge source → producer node; consumer/charge/discharge/transformer nodes as applicable), a valve + flow node
per marker, edges producer node → valve → marker node, and marker node → the flow node of every net edge in the
marker's ConnectedEdge buffer (the road edge the low-voltage marker LocalConnected to: search radius road half-width
+ marker half-width + 4 m, +8 m on zoning roads). `PowerPlantAISystem` (every 128 frames) only ticks producers that
have the connection; it sets capacity = production × efficiency (× sun factor for solar:
max(0, −sun.forward.y) × intensity / 110000 × cloudiness penalty, so 0 at night) and lastProduction = the producer
edge's flow (what the consumers draw). A consumer's "connected" flag means fulfilled ≥ wanted (supplied), not wired.
Root cause of the failure (decompile, not yet confirmed in game): our marker sub-nets are emitted by `SiteNetSystem`
≥ 6 frames after the building's Created frame and nothing marked the building Updated afterwards, so the graph system
never saw them. Vanilla `BuildingConstructionSystem` marks the building Updated in the frame it emits sub-nets; we now
do the same, plus a bounded follow-up nudge (≤ 3, 32 frames apart) while a service building has live marker nodes
but no connection (also heals plants placed before the fix). Our template has no Transformer component (vanilla
solar has none either): the old test's "transformerEdges" check was wrong.

**Placement** (since 2026-12-29 through a plot, like every Architecte building): plot Build → `LotSpawnSystem.TryResolveService`: no zoning, no construction
phase (the vanilla object tool builds service buildings finished too), construction cost subtracted from
`PlayerMoney` at spawn. `SiteNetSystem` now also runs when site lanes are off if any service design exists (it
emits the marker sub-nets for LotSpawner-placed buildings). "Place existing" for a service design hands its
prefab to the vanilla object tool (`ToolSystem.ActivatePrefabTool`).

**Shortcut tiles** (`Prefabs/ArchitecteShortcutPrefab.cs`): one `ArchitecteShortcutPrefab` (a bare `PrefabBase`
with a `UIObject`, priority 1 000 000 so it is last and never the category's auto-selected first tile) per
available type, in the template's category (Police, Fire & Rescue, Healthcare, Electricity), icon
`coui://ui-mods/images/Architecte_Shortcut.svg`. Selecting it: ToolbarUISystem → `ToolSystem.ActivatePrefabTool`
→ only `PlotPickerToolSystem.TrySetPrefab` accepts it → the plot size picker for that type (the tile stays selected
while it is open); plots placed from it start as an unsaved service design of that type (`PlotSystem.NextServiceType`),
and the editor opens on them as for any plot. (Before 2026-12-29 the zone-block "Build in city" tool took the tile.) `ToolbarCleanup` removes the tile from ToolbarUISystem's private "last selected asset per
category" map (reflection, best effort) so reopening the Police menu doesn't reopen Architecte.
Fallbacks if a game version stops listing non-object prefabs: make the tile a `StaticObjectPrefab` subclass with
no meshes and order our tool before ObjectToolSystem in `ToolSystem.tools`, or watch `ToolSystem.EventPrefabChanged`
for the tile and switch tools there.

**UI**: Zone picker has "City service"; then the Density picker becomes the Service picker. Parking toggle,
growth and levels strip are hidden for services. The preview card shows the scaled figures (patrol cars, jail,
engines, ambulances, patients, MW, battery, workplaces, upkeep, cost, electricity/water use), one line each. The
inspector section shows "City service: Police station".

**AutoTest `services`** (`Systems/AutoTest/AutoTestSystem.Services.cs`), new map:

```json
{ "services": true, "serviceTypes": ["police", "fire", "clinic", "power-solar"],
  "servicesWidth": 4, "servicesDepth": 4, "servicesPowerWidth": 8, "servicesPowerDepth": 6,
  "servicesSimFrames": 1500, "quitWhenDone": true }
```

Electricity diagnostics (same run; `servicesControls` default true when a power type is in the run,
`servicesControlPrefab` default `WindTurbine03`): three vanilla control buildings on the same road, spawned by the
same Permanent CreationDefinition path: `ownerdef` (sub-nets in the same frame via OwnerDefinition, the
ZoneSpawnSystem way), `late` (sub-nets ~10 frames later via m_Owner, no nudge: expected NOT wired if the root cause
holds; informational step), `lateTouch` (late + Updated nudge: expected wired). Steps `services.control.<variant>`.
After the simulation window each service building and control gets an `Info` dump (`AutoTestElectricity.Describe`:
components, prefab BuildingData flags and marker sub-nets, ElectricityBuildingConnection nodes/edges with
capacity/flow, each marker's valve/flow node edges and ConnectedEdge list, the road edge's flow node and edges incl.
the sink edge) plus the sun factor. `services.<id>.grid` passes on connection + a marker linked to the road + producer
node wired + capacity > 0 + lastProduction > 0. The vanilla object tool path needs mouse raycasts and is not driven.

Steps: `services.shortcutTiles`, then per type `services.<id>.shortcut` (tile → our tool, panel, draft preset),
`.draftPreset`, `.build`, `.prefab` (ECS data = expected scaled figures), `.toolbar`, `.placed` (lot centre,
facing, road edge), `.noZoning`, `.cost` (money diff = construction cost; unlimited money is switched off for
the run), `.infoSection`; after the simulation window `services.<id>.grid` for producers (capacity, last
production, transformer flow edges) and `services.powerSupply` (consumers on the same road supplied); summary
step `services`. Building shots `service_<id>_*` are queued with the road shots.

**AutoTest `services` in a populated city** (`AutoTestSystem.ServicesCity.cs`, `AutoTestServiceStats.cs`): with
`"loadSave"` the services run happens in that save instead of on a new map (the save is only read: `saveLoadTest` is
forced off, money and the unlimited flag are restored at the end).

```json
{ "loadSave": "Benchmark", "services": true, "serviceTypes": ["police", "fire", "clinic", "power-solar"],
  "servicesMinutes": 10, "servicesSpeed": 3, "servicesSampleSeconds": 60, "servicesCityControls": true,
  "servicesIgnite": true, "quitWhenDone": true }
```

Flow: densest 256 m cell by renters → per type a lot of road frontage near it (an empty lot within 600 m first,
else the nearest lot whose buildings are all replaceable growables), lot = the template's (5×5 for the civic types)
unless `servicesWidth`/`servicesDepth` are given → the player path (shortcut tile → ChooseLot → BuildDraft →
LotSpawner, cost charged; same `services.<id>.*` steps as the new-map run, `.noZoning` now means "zoning unchanged")
→ the vanilla template (PoliceStation02 / FireHouse01 / MedicalClinic02; not for power plants, they don't fit a
block) on a lot ≥ 40 m from ours through LotSpawner with its sub-nets in the same frame (OwnerDefinition) →
`servicesMinutes` REAL minutes at `servicesSpeed` (one in-game minute is ~182 simulation frames, under a real second
at speed 3, so the window is in real minutes like `parkingMinutes`; every line also shows the game clock). Trackers
are updated every 120 frames, one log line per station (ours / vanilla) every `servicesSampleSeconds`: efficiency and
its low factors, workers/workplaces, vehicles (capacity, owned, parked, out, en route / at target / returning /
extinguishing / transporting, distinct vehicles dispatched so far), requests assigned (ServiceDispatch +
m_TargetRequest), jail (Occupant) and arrested aboard (Passenger), patients (Patient) and transported, electricity and
water fulfilled/wanted, coverage (CoverageElement edges reached, ServiceCoverage of the service on the own road
edge); plus a city line (crime scenes, buildings on fire, citizens needing an ambulance, crime around our police
station). `servicesIgnite`: at a quarter of the window one vanilla growable 30–300 m from each fire station (and nearer
to it than to the other one) gets a building-fire event (EventData archetype + PrefabRef + TargetElement, what
FireHazardSystem.CreateFireEvent does). Steps `services.city.area`, `.<id>.lot`, `.<id>.controlLot`,
`services.city.controls`, then per type `.workers` (> 0), `.efficiency` (> 0), `.dispatch` (police: ≥ 1 patrol car
out; fire: ≥ 1 engine, or informational when no fire burned within 500 m; clinic: informational, warns when only the
vanilla clinic dispatched), `.compare` (both trackers), `.grid` for plants; one aerial shot per station at the end.

**uiTour** gets four more steps when `uiTourServices` (default true): `service_menu` (Police & Administration
menu open with the Architecte tile), `service_shortcut` (panel preset to City service · Police station),
`service_designer` (stats card), `service_built` (police station + inspector). Same ready/ack protocol.

```json
{ "uiTour": true, "uiTourServices": true, "uiTourHoldSeconds": 4, "uiTourAckTimeout": 60 }
```

**Not done / deferred**: lots bigger than 8×6; upgrades (sub-buildings); water/sewage; Unlockable kept off;
helicopters (copied and scaled but no helipad sub-object); relocation/demolition refunds for buildings placed by
our lot tool are untested.

## 1. How vanilla service buildings are composed

A vanilla service building is a `BuildingPrefab` (lot `m_LotWidth`/`m_LotDepth`, `m_AccessType`, `m_Meshes`).
It has **no `SpawnableBuilding`**. Its function comes from `ComponentBase`s. Each one turns into ECS data in
three steps:

- `GetPrefabComponents` adds the *prefab-entity* data types.
- `GetArchetypeComponents` adds the components every *instance* gets.
- `Initialize` / `LateInitialize` fills the prefab data. LateInitialize resolves references to other prefabs
  into entities.

| ComponentBase | Prefab data (Initialize) | Instance components (archetype) | Notes |
|---|---|---|---|
| `PlaceableObject` | `PlaceableObjectData` (`m_ConstructionCost`, `m_XPReward`), `PlaceableInfoviewItem` | | Build cost. Read by `GenerateObjectsSystem` into `Temp.m_Value/m_Cost`. |
| `ServiceObject` | `ServiceObjectData.m_Service` (LateInitialize → `ServicePrefab` entity) | | Budget/service category. |
| `CityServiceBuilding` | `ServiceUpkeepData` buffer (from `m_Upkeeps`: resource + amount + `m_ScaleWithUsage`), `CollectedServiceBuildingBudgetData` | `CityServiceUpkeep`, `Resources`, `TripNeeded`, `GuestVehicle`, `OwnedVehicle` | Fuel for coal/gas plants comes in as upkeep *resources*, delivered by trucks. |
| `ServiceConsumption` | `ConsumptionData` (`m_Upkeep`, `m_ElectricityConsumption`, `m_WaterConsumption`, `m_GarbageAccumulation`, `m_TelecomNeed`) | consumers (`ElectricityConsumer`, `WaterConsumer`, `GarbageProducer`…) via `ConsumptionData.AddArchetypeComponents` | Drives `BuildingInitializeSystem`'s `RequireRoad`. |
| `Workplace` | `WorkplaceData` (`m_Workplaces`, `m_Complexity`, …) | workplace/employee buffers | Staffing is an `Efficiency` factor (`EfficiencyFactor.NotEnoughEmployees`). |
| `ServiceCoverage` | `CoverageData` (`m_Service` picked from the other components, `m_Range`, `m_Capacity`, `m_Magnitude`) | `CoverageServiceType`, `CoverageElement` | `ServiceCoverageSystem` computes coverage along roads from the building's road edge. |
| `PoliceStation` | `PoliceStationData` (`m_PatrolCarCapacity`, `m_PoliceHelicopterCapacity`, `m_JailCapacity`, `m_PurposeMask`), `UpdateFrameData(8)` | `Game.Buildings.PoliceStation`, `Efficiency`, `ServiceDispatch`, `OwnedVehicle`, `ServiceDistrict`, `Occupant` | `PoliceStationAISystem` |
| `FireStation` | `FireStationData` (`m_FireEngineCapacity`, `m_FireHelicopterCapacity`, `m_DisasterResponseCapacity`, `m_VehicleEfficiency`) | `Game.Buildings.FireStation`, `Efficiency`, `ServiceDispatch`, `OwnedVehicle`, `ServiceDistrict` | `FireStationAISystem` |
| `Hospital` | `HospitalData` (`m_AmbulanceCapacity`, `m_MedicalHelicopterCapacity`, `m_PatientCapacity`, `m_TreatmentBonus`, `m_HealthRange`, …) | `Game.Buildings.Hospital`, `ServiceUsage`, `Patient`, … | clinic and hospital |
| `GarbageFacility` | `GarbageFacilityData` (`m_GarbageCapacity`, `m_VehicleCapacity`, `m_TransportCapacity`, `m_ProcessingSpeed`, `m_IndustrialWasteOnly`, `m_LongTermStorage`) | `Game.Buildings.GarbageFacility`, `Resources`, `GuestVehicle`, … | landfill and incinerator |
| `PowerPlant` | `PowerPlantData.m_ElectricityProduction` | `ElectricityProducer` (`m_Capacity`, `m_LastProduction`), `ServiceUsage`, `Efficiency` | `PowerPlantAISystem` sets capacity = production × efficiency × resource availability, plus renewables. |
| `SolarPowered` / `WindPowered` / `GroundWaterPowered` / `WaterPowered` / `GarbagePowered` | `*PoweredData` | `RenewableElectricityProduction` (+`PointOfInterest` for wind, `Game.Buildings.WaterPowered` for dams) | Added on top of `PowerPlant` (`PowerPlantAISystem` lines ~201-245). Solar follows sun intensity, wind follows the wind map, groundwater follows the groundwater map, dams follow water, garbage follows the garbage stored. |
| `ResourceConsumer` | `ResourceConsumerData` | `Game.Buildings.ResourceConsumer` (`m_ResourceAvailability`) | Coal/gas: production scales with fuel availability. |
| `Transformer`, `Battery` | `TransformerData`, `BatteryData` | `Game.Buildings.Transformer/Battery` | Grid pieces. Later phase. |
| `WaterPumpingStation`, `SewageOutlet` | `*Data` | | Need a water source or outlet at the placement spot. Out of MVP scope. |
| `School`, `Prison`, `DeathcareFacility`, `EmergencyShelter` | `*Data` | | Later. Same pattern. |
| `Pollution` | `PollutionData` (ground/air/noise, `m_ScaleWithRenters`) | `PollutionEmitModifier` | |
| `ServiceFeeCollector` | | `Game.City.ServiceFeeCollector` | Fee income (electricity, healthcare, …). |
| `UIObject` | `UIObjectData` (`m_Group` entity, `m_Priority`) | | `m_Group` = the toolbar `UIAssetCategoryPrefab`. `m_Icon` = thumbnail URL. LateInitialize adds the prefab to the group's `UIGroupElement` buffer, which is what the toolbar lists. |
| `ObjectSubObjects` | `Prefabs.SubObject` buffer | `Game.Objects.SubObject` | Props, **spawn-location markers**, decorations, positioned for the template's own footprint. |
| `ObjectSubNets` | `Prefabs.SubNet` buffer | `Game.Net.SubNet` | **Electricity, water and sewage marker nets and nodes**, internal paths. |
| `ObjectSubLanes` | `Prefabs.SubLane` buffer | `Game.Net.SubLane` | Parking, car and pedestrian lanes on the lot. |
| `ObjectSubAreas` | `Prefabs.SubArea` buffer | | Lot or surface areas, some storage areas. |
| `ServiceUpgrade` | `ServiceUpgradeData` + `ServiceUpgradeBuilding` buffer | `Game.Buildings.ServiceUpgrade` | On the *upgrade* prefab. `m_Buildings` lists the parents. LateInitialize calls `parent.AddUpgrade(em, this)`. |

`BuildingInitializeSystem` (lines ~215-300) derives `BuildingData.m_Flags`:

- `RequireRoad`: set when the consumption needs electricity, water or garbage, or there are workers, and no
  sub-net provides that layer.
- `HasLowVoltageNode` / `HasWaterNode` / `HasSewageNode`: set from the sub-net layers.

`RoadConnectionSystem` (Game.Buildings) then gives every `Building` its `m_RoadEdge`, whatever its kind. Only
`BuildingFlags.NoRoadConnection` opts out. So a service building on a road gets its road edge exactly the way
our growables do.

## 2. Placement

### Vanilla

`ObjectToolSystem.TrySetPrefab` accepts any `ObjectPrefab`. The tool writes `CreationDefinition` +
`ObjectDefinition` *without* `CreationFlags.Permanent`, so `GenerateObjectsSystem` makes `Temp` objects:

- `Temp.m_Value = PlaceableObjectData.m_ConstructionCost`.
- `Temp.m_Cost = m_Value` for new objects (`GenerateObjectsSystem.cs:~1004-1103`).

On click, `ToolApplySystem` sums `Temp.m_Cost` and calls `PlayerMoney.Subtract` on the city entity
(`ToolApplySystem.cs:~43-73`). `ApplyObjectsSystem` turns the temps into real objects.

The other pieces:

- Road snapping comes from the tool's net-side snapping, using `BuildingData` lot and access flags.
- Zone cells under the lot are blocked by the object's geometry, not by zoning.
- `ZoneCheckSystem` (Game.Buildings) only validates `SpawnableBuildingData` buildings, so a service building
  on zoned cells is never condemned.

### Ours today

`LotSpawner.CreateDefinition` uses `CreationFlags.Permanent` (the `ZoneSpawnSystem` way). That **skips `Temp`
and therefore cost**. `LotSpawnSystem` also zones the lot cells (`ZoneLot`), which a service building must not
do.

### Service buildings: what must differ

- No `SpawnableBuilding`, no `BuildingProperties`, no zoning (`ZoneLot = false`), one prefab per design instead
  of five (no levels).
- No `Lot`/`BuildingTerraform` setup is needed beyond what any `BuildingPrefab` gets: lot data and terraform
  come from `BuildingData`/`ObjectGeometryData` like every building. Copy `BuildingTerraformOverride` only if
  the template has one, and drop it in the MVP.
- **Two placement paths, both kept:**
  1. **Vanilla tool (default for "Place existing" and the toolbar).** Our prefab carries a `UIObject` in the
     template's category. The player picks it from the Police / Electricity / … menu, or our panel calls
     `ToolSystem.ActivatePrefabTool(prefab)`. Cost, snapping, zone blocking, relocation, demolish refunds and
     upgrades then come for free.
  2. **Our lot tool ("New building" → Build).** Keep `LotSpawner` but with `ZoneLot = false` and no
     growable-replace. Two ways to charge the cost: subtract `PlaceableObjectData.m_ConstructionCost` from
     `PlayerMoney` ourselves on the main thread, or skip `Permanent` and run a one-frame Temp-and-apply. The
     first is simpler and enough; the panel shows the cost. Construction flag:
     match whatever the vanilla tool does for service buildings (`GenerateObjectsSystem.cs:1451` handles
     `CreationFlags.Construction`); I haven't checked this yet. Default: off.

## 3. Vehicles, power, water

### Service vehicles

Example: `PoliceStationAISystem` creates the car with `m_PoliceCarSelectData.CreateVehicle(... m_TransformData[station] ...)`
and pathfinds from the building. `PathfindTargetSeeker` (`Game.Pathfind/PathfindTargetSeeker.cs:436-510`)
looks at the building's `SpawnLocationElement` buffer first, which holds the spawn-location sub-objects. If
none matches the vehicle (`addFrontConnection` stays true), it **falls back to the road edge**:
`AddEdgeTargets(m_RoadEdge, BuildingUtils.CalculateFrontPosition(...))`.

So **a building with only a road connection already dispatches vehicles**. They appear at the lot front.
Spawn locations add visuals: cars leave from garage doors and park in bays. The markers are
`MarkerObjectPrefab` + `SpawnLocation` (`m_ConnectionType` Road / Parking, `m_RoadTypes` Car / Helicopter,
`m_RequireAuthorization`). We already use this pattern for "Car Garage Location" in `BasementParkingBuilder`.

### Power plants

Consumers connect through their road edge (`ElectricityRoadConnectionGraphSystem`). **Producers do not.**
`ElectricityBuildingGraphSystem.FindMarkerNodes` (lines ~140-215) looks for **sub-net nodes with
`ElectricityConnectionData`** in `Game.Net.SubNet`. If there are none, the building gets no
`ElectricityBuildingConnection` and its production never reaches the grid.

So a power plant **must copy the template's electricity marker sub-nets** (`ObjectSubNets`, net prefabs with
an `ElectricityConnection` of some `m_Voltage`), re-positioned onto our lot. The dump lists them with their
bezier points and voltage. High voltage needs a player power line or transformer. A low-voltage marker
connects to the road network.

### Water pumps and sewage outlets

These need water. The tools check for a surface-water or groundwater source. **Excluded from the MVP.**

## 4. Toolbar, thumbnails, toolbar shortcut

### Our prefab in a service menu

Copy the template's `UIObject.m_Group` (the `UIAssetCategoryPrefab`, whose `m_Menu` is the
`UIAssetMenuPrefab`, e.g. Police & Administration). Set `m_Priority` just after the template, and set
`m_Icon = DesignThumbnails.IconUrl(id)` (already done for growables in `DesignRegistrar.SetIcon`). Use the
localized name `Assets.NAME[<prefabName>]`. We already register those keys for our designs. The dump prints
every category with its menu, icon and member count.

### Shortcut tile (user request)

Inside each vanilla service menu (Police, Fire & Rescue, Electricity, Healthcare, Garbage…), a tile that opens
Architecte's **New building** tool with the panel open, Zone = Service and the matching kind preselected. This
is like the shortcut tiles of the "Placemaker Parks" mod. I have not read that mod's code; this design comes
from the decompile.

**Recommended: a marker prefab that only our tool accepts.**

1. Define `ArchitecteShortcutPrefab : PrefabBase` in Architecte.Mod, with a field `ServiceKind`. Register one
   per service menu at boot, e.g. `Architecte_Shortcut_Police`. Each gets a `UIObject`:
   - `m_Group` = that menu's category, resolved by name from the dump, or from the template's
     `UIObject.m_Group`.
   - `m_Priority` = very low, so the tile comes first.
   - `m_Icon` = an Architecte icon from our `coui://` host, with a service badge.

   `ToolbarUISystem` lists whatever is in the category's `UIGroupElement` buffer (`ToolbarUISystem.cs:272,
   411`). `UIObject.LateInitialize` puts the prefab there. A prefab without unlock requirements is not
   `Locked`, and without `ThemeObject` it matches every theme.
2. Clicking the tile goes through `ToolbarUISystem.SelectAsset` → `ToolSystem.ActivatePrefabTool(prefab)`.
   That loops over `ToolSystem.tools` and calls `TrySetPrefab` (`ToolSystem.cs:263-278`). Every vanilla tool
   checks for its own prefab type and rejects a plain `PrefabBase` subclass:
   - `ObjectToolSystem` wants `ObjectPrefab`, `NetToolSystem` wants `NetPrefab`, `AreaToolSystem` wants
     `AreaPrefab`.
   - `ZoneToolSystem`, `RouteToolSystem`, `TerrainToolSystem` and `BulldozeToolSystem` also check their own
     types.
   - `DefaultToolSystem`, `SelectionToolSystem` and `WaterToolSystem` return false.

   `BuildInCityToolSystem.TrySetPrefab` (today `=> false`) returns true for `ArchitecteShortcutPrefab`. It
   enters New/Picking with `PendingServiceKind`, opens the panel (UI binding `architecte.openNew(kind)`) and
   presets the draft (Zone = Service, kind).
3. Name and description come from localization keys `Assets.NAME[Architecte_Shortcut_Police]` /
   `Assets.DESCRIPTION[...]` ("Design a new police station with Architecte").

**Risks:**
- The asset detail panel or `PrefabUISystem` may assume an `ObjectPrefab` (cost, upkeep rows). Check that
  first in phase B.
- **Fallback:** make the marker a `StaticObjectPrefab` subclass with no meshes. Then put our tool *before*
  `ObjectToolSystem` in `ToolSystem.tools` (remove it and re-insert at index 0 in `OnCreate`), so our
  `TrySetPrefab` sees it first.
- A second fallback: listen to `ToolSystem.EventPrefabChanged`. If the active prefab is our marker, switch
  `activeTool` to ours on the next frame.

**Alternative (b), not recommended:** extend the asset grid through the UI module registry
(`game-ui/game/components/asset-menu/asset-grid/asset-grid.tsx`, `asset-menu.tsx`; paths in the game's
`index.js`) to append a fake tile. It is purely visual, breaks with game UI updates, and needs our own
selection handling and gamepad support. The prefab approach gets the vanilla tile, tooltip, keyboard and
gamepad navigation for free.

## 5. Upgrades (later phase)

Vanilla upgrades are `ServiceUpgrade` prefabs: either `BuildingExtensionPrefab` parts placed at fixed offsets,
or `BuildingPrefab` sub-buildings. `m_Buildings` lists their parents. To offer the template's upgrades on our
building, after our prefab entity exists, for each upgrade that lists the template:

- add `new ServiceUpgradeBuilding(ourEntity)` to the upgrade entity's buffer;
- call `ourPrefab.AddUpgrade(em, upgrade)`.

Positions of extension parts are in the template's lot space, so they need the same remapping as sub-nets, or
our own generated volumes ("upgrades map to optional extra volumes", PLAN.md). The dump lists "upgrades
listing this building" for every template.

## 6. Recommended approach: clone function from a vanilla template

Build our `BuildingPrefab` exactly like a growable (mesh/LOD/lot ours, `RuntimeAssetFactory`), **without**
`SpawnableBuilding` and `BuildingProperties`. Then, for the chosen template, copy components with the official
`PrefabBase.AddComponentFrom(ComponentBase)`. It copies through `JsonUtility` and keeps prefab references.
Scale afterwards.

| Template component | Action |
|---|---|
| `ServiceObject`, `CityServiceBuilding`, `ServiceConsumption`, `Workplace`, `ServiceCoverage`, `Pollution`, `ServiceFeeCollector`, `ResourceConsumer`, `PoliceStation`, `FireStation`, `Hospital`, `GarbageFacility`, `PowerPlant`, `*Powered`, `School`, `Prison`, `DeathcareFacility`, `EmergencyShelter`, `Transformer`, `Battery` | **Copy**, then scale. |
| `PlaceableObject` | Copy, scale `m_ConstructionCost`. |
| `UIObject` | Copy `m_Group`, `m_Priority`+1. Own `m_Icon`. |
| `ObjectSubNets` | **Rewrite**: keep only marker / utility nets (prefabs with `ElectricityConnection`, water/sewage pipes, low/high voltage). Remap each bezier from the template lot to ours, keeping the offset from the front edge centre and clamping x to ±(W·4−1) and z into our depth (use `BuildingSpace` like `SiteLaneBuilder`). Drop internal paths and roads; our site lanes replace them. |
| `ObjectSubObjects` | **Rewrite**: drop all template props and decorations. Keep nothing positional. Generate spawn markers on our lot (Road cells → vehicle bays with `SpawnLocation` Road/Car; helipad later), and our own props (`PropAttacher`). |
| `ObjectSubLanes` | **Drop.** `SiteLaneBuilder` provides ours. |
| `ObjectSubAreas` | **Drop** in the MVP. Storage or landfill areas come later, re-generated on Parking/yard cells. |
| `BuildingTerraformOverride`, `ObjectMeshes`/`m_Meshes`, LODs, `SpawnableBuilding`, `BuildingProperties`, `ThemeObject`, `ContentPrerequisite`, `UniqueObject`, `ObsoleteIdentifiers`, `ServiceUpgrade` (on the template itself), `EditorAssetCategoryOverride`, `ObjectAnimation`/`Effect*` sources tied to template meshes | **Omit.** |

**Scaling:** r = our building floor area / the template's. Approximate the template's floor area as lot area ×
a per-kind default, or use the lot-area ratio for the MVP. Clamp r to [0.5, 2].

- Multiply by r and round, keeping at least 1 where the template's value was > 0: vehicle capacities, jail,
  patient and garbage capacities, `ElectricityProduction`/`*Powered.m_Production`, `Workplace.m_Workplaces`,
  `ServiceConsumption` (upkeep, electricity, water, garbage), `ServiceCoverage.m_Capacity`, pollution,
  `PlaceableObject.m_ConstructionCost`, upkeep resource amounts.
- **Do not scale** `ServiceCoverage.m_Range`/`m_Magnitude`, purposes and flags.

Value per cost stays equal to vanilla, so balance stays sane.

### MVP templates

Expected names; the dump's `auto` mode finds the real ones.

| Service | Template | Why |
|---|---|---|
| Police | the base police station (expected `PoliceStation01`) | patrol cars and jail, no special placement |
| Fire | the base fire station (expected `FireStation01`) | fire engines |
| Electricity | the **solar plant** first (no fuel, no terrain; production follows the sun, so the autotest forces noon), then **gas** or **coal** (fuel delivered by trucks through upkeep resources and `ResourceConsumer`; works anywhere with a road and an outside connection) | wind depends on the wind map, geothermal/groundwater on maps, hydro on water, nuclear is large: later |
| Healthcare | clinic (expected `MedicalClinic01`) | optional for MVP+ |
| Garbage | landfill or incinerator | optional. The landfill has storage areas (sub-areas), so the incinerator is easier |
| Water / sewage | excluded | needs water sources |

## 7. Core changes: a profile, not a zone

Additive and backward compatible. Old JSON loads as growable, and `GeneratorVersion` stays unchanged.

### `BuildingConfig`

- `Kind` (`Growable` | `Service`), default Growable.
- `Service` (`ServiceKind`: Police, Fire, Power, Healthcare, Garbage, Education, …).
- `ServiceVariant` (string, e.g. "solar", "gas"; empty = default).
- `Template` (string, optional explicit vanilla prefab name).

The serializer writes these only when `Kind == Service`.

### `BuildingProfile` (new, `Generation/`)

Resolved from the config. For growables it is today's behaviour. For services:

- `AppearanceZone`/`AppearanceDensity`: what styles and massing read instead of `cfg.Zone`/`cfg.Density`.
  Police, Fire and Healthcare → Commercial/Low…Medium (civic low-rise). Power and Garbage → Industrial.
- `GeometryLevels = {1}`, a single level, no growth. `LevelEnvelope` for level 1 only. The 5-level loop in
  `DesignRegistrar` becomes `profile.Levels`.
- `Stats` = none. The capacity scaling above lives in the game layer, but the core reports `FloorArea` so
  scaling is testable.
- Site semantics:
  - `Road` cells = vehicle bays and aprons, which become spawn locations.
  - `Parking` = vehicle parking or garage. Parking for service vehicles comes later; staff parking now.
- `Features`, per kind:
  - Power/solar: roof and ground solar arrays on Garden/Plaza cells, as props or a mesh kit part.
  - Gas/coal: chimneys or stacks on the tallest volume.
  - Fire: a tall garage bay facade with roll-up doors.
  - Police: an antenna.
  - Helipad: later.

Core code that today switches on `cfg.Zone`/`cfg.Density` (AutoLayoutGenerator, styles, PropPlanner,
BasementParking, ParkingMode, LotPicker, BuildingStats, LevelProgression) reads `profile.AppearanceZone`/
`AppearanceDensity`. That is mechanical.

### Tests

- Service configs round-trip through JSON.
- A Police design generates one level with a non-empty mesh.
- Old configs are unchanged byte for byte.

## 8. DTO and UI flow

- **New building → zone picker** gets a **Service** option. Picking it shows a service-kind picker (and a
  variant picker for Power). Density and level previews are hidden.
- **Stats panel:** cost, upkeep and capacities scaled from the template, computed by the game layer and sent
  in the DTO (`serviceStats`).
- **Shortcut tile:** opens this same flow preset.
- **Place existing:** for service designs, the button calls `ToolSystem.ActivatePrefabTool(ourPrefab)` (the
  vanilla tool). Our lot tool also stays available.
- **Info panel section:** unchanged. "Edit design" works the same. Re-registration updates the single prefab.
  A lot-size change still needs a restart, as for growables.
- **DTO additions:** `kind`, `service`, `serviceVariant`, `template`, and a `serviceKinds` list (name, icon,
  available variants, template found yes/no).

## 9. Phases

| Phase | Scope |
|---|---|
| **A (this)** | Design + prefab dump. |
| **B (MVP)** | Profile in core + tests. `ServiceRegistrar` (clone + scale + UIObject). Police, fire and solar power. Electricity marker sub-nets remapped. Vanilla-tool placement + our lot tool with manual cost. Shortcut tiles. UI Service option. Autotest `services` mode. |
| C | Spawn markers on Road cells (vehicles leave from bays), gas/coal plant (fuel trucks), clinic, incinerator, service roof features (solar panels, chimneys). |
| D | Upgrades (template upgrades offered on ours; extensions as generated volumes), helipads, hospital, schools, landfill with storage areas. |
| E | Water pumping / sewage (water-source placement rules), transformers / batteries. |

### Autotest per service (phase B)

New mode `"services": ["police", "fire", "power-solar"]`. Two parts.

**On a new map with roads:**
- Place each service design with the vanilla tool path (Temp + apply).
- Check that `PlayerMoney` dropped by `m_ConstructionCost` (with `overrideUnlimitedMoney = false`).
- Check `Building.m_RoadEdge != Null`.
- Check that the prefab entity has the cloned data (`PoliceStationData`, `FireStationData`, `PowerPlantData`)
  with the scaled values, and that `ServiceObjectData.m_Service` equals the template's.
- Check the prefab is in the toolbar group's `UIGroupElement`, and the shortcut tile is too.
- Power: `ElectricityBuildingConnection` exists. At timeOfDay 12, `ElectricityProducer.m_Capacity > 0`.

**On a populated save (`loadSave`, like the parking test):** place our clone and the vanilla template side by
side, run N minutes, compare.
- Police: `OwnedVehicle` count > 0 and patrol dispatches (`ServiceDispatch`), coverage (`CoverageElement`)
  non-empty.
- Fire: engines out on a fire, or at least `OwnedVehicle` capacity matches.
- Power: `m_LastProduction > 0`.
- Efficiency > 0 once staffed.

Empty maps have no workers (`EfficiencyFactor.NotEnoughEmployees`, `BuildingUtils.GetVehicleCapacity` → 0), so
behaviour checks need the populated save.

## 10. Risks

- Prefab references copied by `AddComponentFrom` (JsonUtility) to prefabs added *after* boot. Mitigation:
  register service designs after vanilla init (we already register in the first PrefabUpdate). Log any null
  references.
- `ObjectSubNets` remapping. A marker that lands outside our lot or off the front won't connect. The autotest
  checks `ElectricityBuildingConnection`.
- Several vanilla systems key off `UniqueObject` or `ServiceDistrict`. We omit `UniqueObject`, so instances
  are repeatable.
- Save compatibility: a service building saved with our prefab needs the design at load. The existing
  embedding (`ArchitecteSerializeSystem`) covers it once `Kind` is serialized.
- The shortcut prefab type in the asset detail panel (see §4; fallbacks listed there).
- Balance: clamp r, and show the cost and upkeep in the panel before building.

## 11. The prefab dump (phase A tool)

`ModsData/Architecte/autotest.json`:

```json
{ "dumpPrefabsByComponent": true, "dumpPrefabs": "auto", "quitWhenDone": true }
```

It starts a new game on the first vanilla map, which needs no save. It writes
`ModsData/Architecte/autotest/prefab_dump.txt`, then quits.

### Options

- `"dumpPrefabs"` is an array of names, `"re:<regex>"` or `"auto"`.
- `"dumpAutoPerComponent"` (default 2). For PowerPlant, `auto` takes up to 14 non-upgrade buildings, to cover
  every producer type.
- `"dumpPrefabsByComponent"` is true for the default list, or an array of ComponentBase names.
- `"dumpAtMenu": true` dumps at the main menu without loading a city. It is faster, but prefab data may be less
  complete.
- `"dumpThenContinue": true` goes on with the normal run afterwards.

### What the file contains

1. Index by component: every prefab with each component, with lot size, UI group and menu, service, cost,
   upkeep/consumption, workers, upgrade marker and the component's fields.
2. UI groups of service buildings, ServicePrefabs, and every `UIAssetCategoryPrefab` with its menu, icon and
   priority (the shortcut targets).
3. Full dumps of the selected prefabs: every ComponentBase with all public fields, including ObjectSubObjects
   (prefab + position), SubNets/SubLanes (prefab + bezier), and SubAreas. Then the prefab entity's ECS
   components with values (PoliceStationData, PowerPlantData, ServiceObjectData, ConsumptionData, CoverageData,
   BuildingData flags, buffers like ServiceUpkeepData / SubObject / SubNet), and the upgrades that list the
   prefab.
4. The referenced sub-object, sub-net, lane and area prefabs (spawn locations, electricity connection nets),
   shallow.

### Questions the dump should answer

- The real template names per service, their lot sizes, and their UI category and menu names.
- Which `ObjectSubNets` the power plants use (net prefab names, `ElectricityConnection.m_Voltage`, where the
  nodes sit relative to the lot front), and whether solar plants have low-voltage markers.
- Which spawn-location sub-objects police and fire use (prefab names, `SpawnLocation` road types, positions).
- `CityServiceBuilding.m_Upkeeps` of the gas and coal plants (fuel resource and amount), and whether solar,
  police and fire have any.
- `ServiceCoverage` range and capacity per service, and workplaces and complexity.
- Whether templates carry `BuildingTerraformOverride`, `UniqueObject` or `ObjectSubAreas`.
- `BuildingData.m_Flags` on the templates (RequireRoad, HasLowVoltageNode…).
- Which upgrades exist per template.

## 12. Service bays (visible parked vehicles)

Vanilla shows a station's fleet only when the building owns *special parking lanes*:
`Game.Vehicles.ParkedVehiclesSystem` (Modification4B) runs on Created/Updated buildings with `OwnedVehicle` and spawns
the whole fleet as `ParkedCar` into the building's `SpawnLocationElement` parking lanes whose flags are
`SpecialVehicles` and not `VirtualLane` (prefab `ParkingLane.m_SpecialVehicles`; `Buildings.ReferencesSystem` adds
every parking lane the building owns). A vehicle only takes a slot it fits
(`VehicleUtils.GetParkingSize` vs slot width / `m_MaxCarLength`). Dispatch reuses a parked car; a returning car paths
to `PathMethod.SpecialParking` and parks again (`ParkingSpaceReached → ParkCar`), otherwise it is deleted. Our police
template (PoliceStation02) and FireHouse01 have no such lanes, so their vehicles were invisible.

* **Cell** `CellFunction.ServiceBay = 8`: paintable for types with ground vehicles (police, fire, clinic). A bay cell
  next to a Road cell holds `floor(8 m / slot width)` slots (max 2) facing the road; vehicles longer than 8 m use two
  cells in depth (the cell behind must also be a bay). Bays without a road neighbour are a validator warning and
  unused. Core: `Layout/ServiceBays.cs`, `SitePlan.BayFacing`, `ServiceScaling.BayVehicleCount`.
* **Count** (1.3.1): with bays the vehicle capacity is the slot count, clamped to [1, 4 × template]
  (`ServiceScaling.Fleet`, `MaxBayFleetRatio`: police 24, fire 16, clinic 12). Vehicles beyond the size-scaled fleet
  (template × r) cost what vanilla's garage extensions charge per vehicle (`ServiceType.ExtraVehicle`,
  `ServiceScaling.FleetExtras`): police ¢1 500/month, 1.33 workers, ¢3 000 (PoliceStation01 Garage Extension: +6 cars
  ¢9 000, 8 workers, ¢18 000); fire ¢1 375, 2 workers, ¢2 500 (FireHouse01 Garage Extension); clinic ¢700, 1.6
  workers, ¢5 000 (MedicalClinic01 Ambulance Depot). Fewer bays than the size-scaled fleet give fewer vehicles and
  save nothing. The editor's stats card shows the cap ("Most vehicles from bays"); bays past the cap, or fewer bays
  than the size would give, add a line to the warning list (`BayFleet.Hint`). Without bay cells the old rule
  (template × r, vehicles hidden) is kept, so existing designs don't change. 1.3.0 clamped at 2 × template, the same
  as r's own maximum, so on a big station (r = 2) adding bays changed nothing (Jacob's 13×7 police station: 24 slots,
  still 12 cars).
* **Editing a placed building** (1.3.1, decompile): Save → `PrefabSystem.UpdatePrefab` → the prefab gets a NEW
  entity in the next PrefabSystem update; `ReplacePrefabSystem` re-points every placed building's PrefabRef, adds/
  removes archetype components that differ between the old and new prefab (`CheckInstanceComponents`) and marks it
  `Updated`; its `Finalize` deletes and re-creates the building's sub-nets when the prefab's SubNet buffer changed
  (`UpdateNets`, game mode too), and `Game.Net.LaneSystem` rebuilds the sub-lanes of every Updated owner from the new
  prefab's SubLane buffer (bay lanes included); `Buildings.ReferencesSystem` adds the new parking lanes to the
  building's `SpawnLocationElement`. So bays appear on edited buildings without re-placing. What does NOT happen:
  `ParkedVehiclesSystem` fills the bays only for Created buildings, so an edited station shows its cars as they
  return from duty (and new ones are created on dispatch up to the new capacity), not instantly.
  The info panel's Architecte section broke on such edits: `PrefabRegistry`'s entity map could be rebuilt between
  the save and the entity swap and then held the deleted entity (growables were re-mapped by the spawn gate, services
  never). Fixed with Core `PrefabEntityIndex` (a miss falls back to the prefab object behind the entity).
  AutoTest: `servicesEdit` (default true) edits each vehicle service after it is built (more bays, 4 floors) and checks
  `services.<id>.edit.prefabReplaced`, `.edit.infoSection` (building selected, section visible with its design id),
  `.edit.fleet`, `.edit.lanes` (special parking lanes on the building = bay slots), `.edit.floors` (taller).
* **Lanes** (`Mod/Prefabs/ServiceVehicleCatalog.cs`): at WorldReady the largest vehicle of each class is measured
  (PoliceCarData / FireEngineData / AmbulanceData + ObjectGeometryData) and the smallest vanilla
  "Invisible SpecialParking Lane - Perpendicular …" that fits is picked; one ObjectSubLane per slot on the prefab.

## 12b. Height (1.3.1)

Service designs pin one floor count, stored as `minFloors` = `maxFloors` (`FloorRange.ServiceFloors`, 1..the type's
`ServiceType.MaxFloors`: police 8, fire 6, clinic 10, elementary 6, high school 8, college and university 12, solar 2,
gas 3). 0 / 0 (every design saved before) stays automatic: the appearance zone's level-1 envelope, e.g. 2 floors for
police. Anything but min = max (a growable range left in hand-made JSON) also stays automatic, and service floors are
never a validation error (values above the cap are clamped). The generator pins the level-1 envelope; styles skip
their own height rules then (`FloorRange.IsPinned`: Haussmann's historic cap, Swiss minimum). Floor area follows, so
capacity, workers, upkeep and cost follow through r (still clamped to [min, 2] for civic types); power plants scale by
lot area and don't change. Editor: one "Floors" stepper with Auto for services.

## 13. Education

One vanilla `Education` UIAssetCategory holds every level, ordered by priority (elementary 0–81, high 100–192,
college 200–201, university 300–410); there are no per-level sub-groups. Our four types (`school-elementary`,
`school-high`, `school-college`, `school-university`; templates ElementarySchool02, HighSchool02, College01,
University01) each have a shortcut tile in that category placed at the end of its level (priority 99, 199, 299, last).
Toolbar mods can split that menu at runtime (one playset tested has 'Elementary Schools', 'High Schools', 'Colleges',
'Universities' tabs): after a load each tile follows its template's ECS `UIObjectData.m_Group`
(`ShortcutTiles.FollowTemplateGroups`), so it always sits in the tab of its level.
`SchoolData.m_StudentCapacity` scales with r like other capacities; min r for schools is 0.1 (a 4x4 university is a
small faculty).
