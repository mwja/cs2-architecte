using System;
using System.Collections.Generic;
using System.Linq;
using Architecte.Core.Placement;
using Architecte.Mod.Prefabs;
using Architecte.Mod.Systems.Placement;
using Colossal.IO.AssetDatabase;
using Game;
using Game.Buildings;
using Game.City;
using Game.Common;
using Game.Prefabs;
using Game.SceneFlow;
using Game.Tools;
using Game.Zones;
using Game.Assets;
using Game.UI;
using Game.UI.Menu;
using Colossal.Serialization.Entities;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace Architecte.Mod.Systems.AutoTest
{
    /// <summary>autotest.json "loadSave": parking occupancy in a POPULATED city instead of a new map.
    /// Main menu → load the named save (read only: it is never saved over) → place each selected design (one zone
    /// variant each, at most "parkingMax") on a free lot of road frontage near the city's centre of buildings, through
    /// a LotSpawnSystem block order (zone the lot cells, spawn finished) → structural check
    /// (markers, garage lanes, capacity) → run the simulation "parkingMinutes" real minutes at "parkingSpeed"
    /// (1..3, the game's speed buttons) → occupancy per building: garage and surface cars, residents vs visitors.
    /// With "saveLoadTest": true the result city is saved as a NEW save "ArchitecteAutoTest_Parking", never under
    /// the loaded name.</summary>
    public partial class AutoTestSystem
    {
        private const string ParkingSaveName = "ArchitecteAutoTest_Parking";

        private sealed class ParkItem
        {
            public RegisteredDesign Design;
            public LotOrder Order;
            public bool Spawned, Failed;
            public Entity Building;
            public PedestrianWatch Peds;
        }

        private readonly List<ParkItem> m_Park = new List<ParkItem>();
        private float m_ParkRunStart, m_ParkLastLog;
        private float m_SimSpeed = 1f;
        private bool m_SaveOnly;
        private EntityQuery m_PedQuery;
        private int m_PedFrame;

        private bool ParkingMode => !string.IsNullOrEmpty(m_Options.LoadSave);

        private void StartLoadUserSave()
        {
            SaveGameMetadata pick = null;
            var names = new List<string>();
            foreach (var s in AssetDatabase.global.GetAssets(default(SearchFilter<SaveGameMetadata>)))
            {
                try
                {
                    if (s?.target == null) continue;
                    names.Add(s.target.displayName ?? SafeName(s));
                    if (!Eq(s.target.displayName, m_Options.LoadSave) && !Eq(s.name, m_Options.LoadSave)) continue;
                    if (pick == null || s.target.lastModified > pick.target.lastModified) pick = s;
                }
                catch { /* skip broken metadata */ }
            }
            if (pick == null)
            {
                Abort($"save '{m_Options.LoadSave}' not found; {names.Count} saves: {string.Join(", ", names.Distinct().Take(30))}");
                return;
            }
            var info = pick.target;
            var mapMeta = World.GetOrCreateSystemManaged<MapMetadataSystem>();
            mapMeta.mapName = info.mapName;
            mapMeta.prefabReferences = info.prefabReferences;
            var city = World.GetOrCreateSystemManaged<CityConfigurationSystem>();
            city.overrideLoadedOptions = false;
            city.overrideThemeName = null;
            m_Result.Fact("loadSave", info.displayName ?? SafeName(pick));
            m_Result.Step("loadSave", true, $"loading '{info.displayName}' ({SafeName(pick)}, city '{info.cityName}', lastModified {info.lastModified:s}); it will NOT be saved over");
            m_GameLoaded = false;
            StartTask(() => GameManager.instance.Load(GameMode.Game, Purpose.LoadGame, pick));
            Enter(Phase.ParkLoading);
        }

        private void TickParkSettle()
        {
            if (m_PhaseFrames < 300 && !TimedOut(60f)) return; // paused by OnUpdate; let lanes/pathfind data settle
            m_Result.Step("parkSettle", true, $"paused; city buildings={CountBuildings(out _)}");
            if (!string.IsNullOrEmpty(m_Options.MigrationDesign)) { StartMigrationCheck(); return; } // Migration.cs
            if (m_Options.Services) { StartServicesInCity(); return; } // city services instead of parking (ServicesCity.cs)
            if (m_Options.Plot && m_Options.PlotCheckOnly) { ApplyEnvironment(m_Options.TimeOfDay); NextPlotStage(0); Enter(Phase.PlotAfterReload); return; }
            if (m_Options.Showcase) { StartShowcase(); return; } // presentation pictures (Showcase.cs)
            if (m_Options.Plot) { StartPlot(); return; } // Architecte plot spike (Plot.cs)
            Enter(Phase.ParkPlace);
        }

        private int CountBuildings(out float2 centre)
        {
            centre = float2.zero;
            using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<Transform>() }, None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() } }))
            using (var ts = q.ToComponentDataArray<Transform>(Allocator.Temp))
            {
                for (var i = 0; i < ts.Length; i++) centre += ts[i].m_Position.xz;
                if (ts.Length > 0) centre /= ts.Length;
                return ts.Length;
            }
        }

        private void TickParkPlace()
        {
            var designs = AutoTestWorld.SelectDesigns(m_Options, out var dsel).Take(Math.Max(1, m_Options.ParkingMax)).ToList();
            m_Result.Step("selectDesigns", designs.Count > 0, dsel + $"; placing at most {m_Options.ParkingMax}");
            if (designs.Count == 0) { Enter(Phase.Finish); return; }
            CountBuildings(out var centre);

            var blocks = new List<(Entity e, float dist)>();
            using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Block>(), ComponentType.ReadOnly<Cell>() }, None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() } }))
            using (var es = q.ToEntityArray(Allocator.Temp))
            using (var bs = q.ToComponentDataArray<Block>(Allocator.Temp))
                for (var i = 0; i < es.Length; i++) blocks.Add((es[i], math.distance(bs[i].m_Position.xz, centre)));
            blocks.Sort((a, b) => a.dist != b.dist ? a.dist.CompareTo(b.dist) : a.e.Index.CompareTo(b.e.Index));
            AutoTestResult.Info($"parking: {blocks.Count} zone blocks; city centre of buildings ({centre.x:0},{centre.y:0})");

            var used = new Dictionary<Entity, List<int2>>();
            var seed = 777;
            foreach (var d in designs)
            {
                int w = d.LotWidth, dp = d.LotDepth;
                var l1 = PrefabRegistry.GetLevelEntity(m_PrefabSystem, d, 1);
                var height = l1 != Entity.Null && EntityManager.HasComponent<ObjectGeometryData>(l1) ? EntityManager.GetComponentData<ObjectGeometryData>(l1).m_Size.y : 0f;
                Entity foundBlock = Entity.Null;
                var foundX = -1;
                var tried = 0;
                foreach (var (e, dist) in blocks)
                {
                    if (tried++ > 600) break;
                    var b = EntityManager.GetComponentData<Block>(e);
                    if (b.m_Size.x < w || b.m_Size.y < dp) continue;
                    for (var x0 = 0; x0 + w <= b.m_Size.x && foundX < 0; x0++)
                    {
                        if (used.TryGetValue(e, out var spans) && spans.Any(s => x0 < s.y && s.x < x0 + w)) continue;
                        var lot = LotAnalyzer.PickSite(EntityManager, e, x0, w, dp);
                        if (lot == null || !lot.Selection.CanBuild || lot.Growables.Count > 0 || lot.Others > 0) continue;
                        if (height > 0f && LotPicker.Fits(lot.Grid, lot.Selection, w, dp, height) == LotFit.TooTall) continue;
                        foundBlock = e; foundX = x0;
                    }
                    if (foundX >= 0) break;
                }
                if (foundX < 0) { m_Result.Step("park.lot " + d.DesignId, false, $"no free {w}x{dp} lot of road frontage found in {tried} block(s)"); continue; }
                if (!used.TryGetValue(foundBlock, out var list)) used[foundBlock] = list = new List<int2>();
                list.Add(new int2(foundX - 1, foundX + w + 1)); // a cell of margin between our lots
                var item = new ParkItem { Design = d };
                item.Order = new LotOrder
                {
                    ConfigId = d.ConfigId,
                    Name = d.DesignId,
                    PreferZoneName = d.ZoneName,
                    Block = foundBlock,
                    X0 = foundX,
                    Width = w,
                    Depth = dp,
                    ZoneLot = true,
                    Recheck = true,
                    Construction = false,
                    Seed = seed++,
                    Source = "autotest-parking",
                    OnSpawned = o => item.Spawned = true,
                    OnFailed = (o, why) => item.Failed = true,
                };
                m_Park.Add(item);
                LotSpawnSystem.Enqueue(item.Order);
                var bpos = EntityManager.GetComponentData<Block>(foundBlock).m_Position;
                m_Result.Step("park.lot " + d.DesignId, true, $"block {foundBlock.Index}:{foundBlock.Version} x{foundX}+{w} depth {dp} at ({bpos.x:0},{bpos.z:0}), {math.distance(bpos.xz, centre):0} m from the centre; parking {ParkingModeOf(d)}");
            }
            if (m_Park.Count == 0) { Enter(Phase.Finish); return; }
            Enter(Phase.ParkSpawn);
        }

        /// <summary>The design's parking mode (explicit, or mapped for legacy designs): the report needs both kinds
        /// (pick designs with "designs" in autotest.json; set the mode in the editor's Parking toggle).</summary>
        private static string ParkingModeOf(RegisteredDesign d)
        {
            try
            {
                var cfg = d.ConfigId != null ? Architecte.Mod.Library.DesignLibrary.Instance?.Get(d.ConfigId) : null;
                if (cfg == null) return "?";
                var explicitMode = Architecte.Core.Layout.ParkingModes.GetExplicit(cfg);
                return explicitMode.HasValue ? explicitMode.Value.ToString() : Architecte.Core.Layout.ParkingModes.Resolve(cfg) + " (legacy)";
            }
            catch (Exception e) { return "? " + e.Message; }
        }

        private void TickParkSpawn()
        {
            var pending = m_Park.Count(p => !p.Spawned && !p.Failed);
            if (pending > 0 && m_PhaseFrames < LotSpawnSystem.RegistrationTimeoutFrames + 300) return;
            foreach (var p in m_Park)
                if (p.Spawned && p.Building == Entity.Null && p.Order.Prefab != Entity.Null)
                    p.Building = FindBuilding(p.Order.Prefab, p.Order.Position, 2f);
            if (m_Park.Any(p => p.Spawned && p.Building == Entity.Null) && m_PhaseFrames < 600) return; // GenerateObjectsSystem + sub-objects
            var found = m_Park.Count(p => p.Building != Entity.Null);
            m_Result.Step("park.spawned", found > 0, $"{found}/{m_Park.Count} placed; failed: {string.Join("; ", m_Park.Where(p => p.Failed || p.Building == Entity.Null).Select(p => $"{p.Design.DesignId}: {p.Order.Problem ?? "building not found"}"))}");
            if (found == 0) { Enter(Phase.Finish); return; }
            ReportParking("park.structure", final: false);
            StartPedestrianWatch();
            m_SimSpeed = math.pow(2f, math.clamp(m_Options.ParkingSpeed, 1, 3) - 1); // TimeUISystem.IndexToSpeed: 1, 2, 4
            SimWindow(true);
            m_ParkRunStart = m_ParkLastLog = Now;
            AutoTestResult.Info($"parking: simulating {m_Options.ParkingMinutes:0.#} real minute(s) at speed {m_Options.ParkingSpeed} (selectedSpeed {m_SimSpeed})");
            Enter(Phase.ParkRun);
        }

        private void TickParkRun()
        {
            var elapsed = Now - m_ParkRunStart;
            if (++m_PedFrame % 8 == 0) SamplePedestrians();
            // A signature-building / milestone unlock popup pauses the simulation (Benchmark unlocks one within a
            // minute): close it the way the game does (Showcase.cs), or the city stands still for the whole run.
            if (m_PedFrame % 60 == 0) DismissUnlockPopups();
            if (Now - m_ParkLastLog >= 60f)
            {
                m_ParkLastLog = Now;
                AutoTestResult.Info($"parking: {elapsed / 60f:0.0}/{m_Options.ParkingMinutes:0.#} min: " + string.Join("; ", m_Park.Where(p => p.Building != Entity.Null && EntityManager.Exists(p.Building)).Select(p =>
                {
                    var c = AutoTestParking.Count(EntityManager, m_PrefabSystem, p.Building);
                    return $"{PrefabName(p.Building)} garage {c.VehicleCount}/{c.Capacity} (res {c.GarageResident}, vis {c.GarageVisitor}) surface {c.SurfaceParked} (res {c.SurfaceResident}, vis {c.SurfaceVisitor})" +
                           (p.Peds != null ? $" peds parking {p.Peds.OnParking} nearDoor {p.Peds.NearDoor} elsewhere {p.Peds.OnLot} sidewalk {p.Peds.Sidewalk}, appear/vanish positions {p.Peds.AppearPositions}/{p.Peds.VanishPositions}, doorsUsed {p.Peds.DoorsUsed}" : "");
                })) + $"; game time {World.GetOrCreateSystemManaged<Game.Simulation.TimeSystem>().GetCurrentDateTime():HH:mm}");
            }
            if (elapsed < m_Options.ParkingMinutes * 60f) return;
            SimWindow(false);
            m_SimSpeed = 1f;
            ReportParking("park.occupancy", final: true);
            ReportPedestrians();
            QueueParkingShots(() =>
            {
                if (m_Options.SaveLoadTest) { m_SaveOnly = true; StartSave(ParkingSaveName); }
                else Enter(Phase.Finish);
            });
        }

        // ---- doors check: where citizens stand / appear / vanish on our lots (AutoTestPedestrians.cs)

        private void StartPedestrianWatch()
        {
            m_PedQuery = PedestrianWatch.Query(EntityManager);
            foreach (var p in m_Park)
            {
                if (p.Building == Entity.Null || !EntityManager.Exists(p.Building)) continue;
                try
                {
                    var prefab = EntityManager.GetComponentData<PrefabRef>(p.Building).m_Prefab;
                    var lot = EntityManager.HasComponent<BuildingData>(prefab) ? EntityManager.GetComponentData<BuildingData>(prefab).m_LotSize : new int2(p.Design.LotWidth, p.Design.LotDepth);
                    Architecte.Core.Layout.LotLayout layout = null;
                    var cfg = p.Design.ConfigId != null ? Architecte.Mod.Library.DesignLibrary.Instance?.Get(p.Design.ConfigId) : null;
                    if (cfg != null) layout = DesignRegistrar.Generator.Generate(cfg, DesignRegistrar.Options(cfg, null, meshes: false, lods: false)).Layout;
                    var c = AutoTestParking.Count(EntityManager, m_PrefabSystem, p.Building);
                    p.Peds = new PedestrianWatch(EntityManager, p.Building, lot.x, lot.y, layout, c.DoorPoints);
                    AutoTestResult.Info($"  pedestrians: watching {PrefabName(p.Building)} lot {lot.x}x{lot.y}, {c.DoorPoints?.Count ?? 0} door(s), layout {(layout != null ? string.Join("/", Enumerable.Range(0, layout.Depth).Select(z => string.Concat(Enumerable.Range(0, layout.Width).Select(x => (int)layout[x, z])))) : "unknown")}");
                }
                catch (Exception e) { AutoTestResult.Warn($"pedestrian watch {p.Design.DesignId}: {e.Message}"); }
            }
        }

        private void SamplePedestrians()
        {
            if (!m_Park.Any(p => p.Peds != null)) return;
            using (var es = m_PedQuery.ToEntityArray(Allocator.Temp))
            using (var ts = m_PedQuery.ToComponentDataArray<Transform>(Allocator.Temp))
                foreach (var p in m_Park)
                    if (p.Peds != null && EntityManager.Exists(p.Building)) p.Peds.Sample(EntityManager, es, ts);
        }

        private void ReportPedestrians()
        {
            int parking = 0, door = 0, lotOther = 0, appearPos = 0, vanishPos = 0, buildings = 0, spread = 0, noAccess = 0;
            foreach (var p in m_Park)
            {
                if (p.Peds == null || !EntityManager.Exists(p.Building)) continue;
                buildings++;
                var c = AutoTestParking.Count(EntityManager, m_PrefabSystem, p.Building);
                AutoTestResult.Info($"  doors   park {PrefabName(p.Building)} {p.Peds} | spawnElements ourPed={c.ElemOurPed}/{c.ExpectedPedSpawns} icons=[{c.Icons}]{(c.NoPedestrianAccess ? " NO-PEDESTRIAN-ACCESS" : "")}");
                parking += p.Peds.OnParking; door += p.Peds.NearDoor; lotOther += p.Peds.OnLot;
                appearPos += p.Peds.AppearPositions; vanishPos += p.Peds.VanishPositions;
                if (c.NoPedestrianAccess) noAccess++;
                if (p.Peds.DoorsUsed >= System.Math.Min(2, c.DoorPoints?.Count ?? 0)) spread++;
            }
            m_Result.Fact("pedSightingsParking", parking);
            m_Result.Fact("pedSightingsNearDoor", door);
            m_Result.Fact("pedSightingsLotElsewhere", lotOther);
            m_Result.Fact("pedAppearVanishPositions", $"{appearPos}/{vanishPos}");
            m_Result.Step("park.pedestrians", buildings > 0 && noAccess == 0 && door >= parking && spread == buildings,
                $"{buildings} building(s): sightings parking {parking}, near doors {door}, lot elsewhere {lotOther}; appear/vanish at {appearPos}/{vanishPos} distinct 2 m positions; " +
                $"{spread}/{buildings} use >= 2 doors (or all they have); {noAccess} with the no-pedestrian-access icon");
        }

        /// <summary>Street-level and aerial shots of each placed lot (paused, so the citizens stand still).</summary>
        private void QueueParkingShots(Action after)
        {
            m_Shots.Clear(); m_ShotFiles.Clear(); m_ShotFailures = 0; m_ShotSetName = "parkShots";
            var hourNow = World.GetOrCreateSystemManaged<Game.Simulation.TimeSystem>().GetCurrentDateTime().Hour;
            float? light = hourNow < 7 || hourNow >= 19 ? 13f : (float?)null; // visual only (PlanetarySystem), the citizens stay where they are
            foreach (var p in m_Park)
            {
                if (p.Building == Entity.Null || !EntityManager.Exists(p.Building)) continue;
                var t = EntityManager.GetComponentData<Transform>(p.Building);
                var prefab = EntityManager.GetComponentData<PrefabRef>(p.Building).m_Prefab;
                var lot = EntityManager.HasComponent<BuildingData>(prefab) ? EntityManager.GetComponentData<BuildingData>(prefab).m_LotSize : new int2(4, 4);
                var fwd = math.rotate(t.m_Rotation, new float3(0, 0, 1)); // building front (towards the street)
                var yaw = math.degrees(math.atan2(-fwd.x, -fwd.z));
                var name = PrefabName(p.Building);
                var front = t.m_Position + fwd * (lot.y * 2f);
                var span = math.max(lot.x, lot.y) * 8f;
                m_Shots.Enqueue(new Shot { Name = $"park_{name}_street", Pivot = front + new float3(0, 2f, 0), Yaw = yaw - 20f, Pitch = 12f, Zoom = math.clamp(span * 0.9f, 35f, 120f), Hour = light });
                m_Shots.Enqueue(new Shot { Name = $"park_{name}_aerial", Pivot = t.m_Position, Yaw = yaw, Pitch = 55f, Zoom = math.clamp(span * 1.6f + 20f, 60f, 260f), Hour = light });
            }
            m_AfterShots = after;
            Enter(Phase.Shots);
        }

        private void ReportParking(string step, bool final)
        {
            int buildings = 0, cap = 0, expected = 0, count = 0, gRes = 0, gVis = 0, sRes = 0, sVis = 0, sCount = 0, mismatch = 0;
            foreach (var p in m_Park)
            {
                if (p.Building == Entity.Null) continue;
                if (!EntityManager.Exists(p.Building) || EntityManager.HasComponent<Deleted>(p.Building))
                {
                    AutoTestResult.Info($"  MISSING park {p.Design.DesignId}: building gone (demolished/abandoned?)");
                    continue;
                }
                buildings++;
                var c = AutoTestParking.Count(EntityManager, m_PrefabSystem, p.Building);
                cap += c.Capacity; expected += c.ExpectedCapacity; count += c.VehicleCount;
                gRes += c.GarageResident; gVis += c.GarageVisitor; sRes += c.SurfaceResident; sVis += c.SurfaceVisitor; sCount += c.SurfaceParked;
                if (!c.StructureOk) mismatch++;
                var renters = EntityManager.HasBuffer<Renter>(p.Building) ? EntityManager.GetBuffer<Renter>(p.Building, true).Length : 0;
                AutoTestResult.Info($"  found   park {PrefabName(p.Building)} building={p.Building.Index}:{p.Building.Version} renters={renters} condemned={EntityManager.HasComponent<Condemned>(p.Building)} | "
                                    + AutoTestLanes.Describe(EntityManager, p.Building) + " | " + c);
            }
            var tag = final ? "AfterRun" : "";
            m_Result.Fact("parkBuildings" + tag, buildings);
            m_Result.Fact("parkGarageCapacity" + tag, $"{cap}/{expected}");
            m_Result.Fact("parkGarageVehicles" + tag, count);
            m_Result.Fact("parkGarageResidentsVisitors" + tag, $"{gRes}/{gVis}");
            m_Result.Fact("parkSurfaceCars" + tag, sCount);
            m_Result.Fact("parkSurfaceResidentsVisitors" + tag, $"{sRes}/{sVis}");
            m_Result.Step(step, buildings > 0 && mismatch == 0,
                $"{buildings} building(s); garage capacity {cap} (expected {expected}), parked {count} (residents {gRes}, visitors {gVis}); surface parked {sCount} (residents {sRes}, visitors {sVis}); {mismatch} structural mismatch(es)" +
                (final ? $"; simulated {(Now - m_ParkRunStart) / 60f:0.0} real min" : ""));
        }
    }
}
