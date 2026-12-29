using System;
using System.Collections.Generic;
using Architecte.Mod.Prefabs;
using Colossal.Mathematics;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Net;
using Game.Objects;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace Architecte.Mod.Systems
{
    /// <summary>Gives placed Architecte buildings their site sub-nets (the invisible drive pathway of
    /// <see cref="SiteLaneBuilder"/>), and logs how the site lanes are doing.
    ///
    /// Why this system: only ZoneSpawnSystem (growables picked by the zone spawner, ZoneSpawnSystem.cs:677-680) and
    /// BuildingConstructionSystem (level-up into a new prefab, BuildingConstructionSystem.cs:332-343) turn a
    /// prefab's Prefabs.SubNet buffer into sub-net definitions; GenerateObjectsSystem does not. Our designs are
    /// placed by LotSpawner / the autotest with plain CreationDefinition + ObjectDefinition, so their sub-nets would
    /// never exist. We emit them the way BuildingConstructionSystem.CreateNets does for an existing building
    /// (CreationDefinition.m_Owner = the building, Permanent, NetCourse in world space; :401-470). Buildings that
    /// already have live sub-nets (zone spawn, saves, level-ups) are left alone.
    ///
    /// Runs in MainLoop before ModificationSystem, so the definitions are generated in the same frame.
    ///
    /// Electricity (service designs with marker sub-nets, docs/SERVICES_DESIGN.md "Power plants and the grid"):
    /// ElectricityBuildingGraphSystem only builds a building's grid connection (ElectricityBuildingConnection, the
    /// producer/valve/marker flow nodes and the marker → road edge flow edge) when the building is Created or
    /// Updated (ElectricityBuildingGraphSystem.cs:554-580, FindMarkerNodes :201). Our marker sub-nets arrive
    /// <see cref="GraceFrames"/>+ frames after the building's Created frame, so without a nudge it never sees them
    /// and PowerPlantAISystem (query requires ElectricityBuildingConnection) never gives the plant a capacity.
    /// Vanilla BuildingConstructionSystem marks the building Updated in the frame it emits sub-net definitions
    /// (BuildingConstructionSystem.cs:225, :342); we do the same, and once more after the sub-nets are live if the
    /// building still has marker nodes but no connection (also heals plants placed before this fix).</summary>
    public partial class SiteNetSystem : GameSystemBase
    {
        /// <summary>Frames a building must exist without sub-nets before we add them (lets a zone spawn's own
        /// sub-net definitions land first).</summary>
        private const int GraceFrames = 6;
        /// <summary>Fast scan: buildings whose archetype has a Game.Net.SubNet buffer (ours get it from
        /// ObjectSubNets). Full scan: every building (catches ones saved before site lanes were switched on).</summary>
        private const int ScanInterval = 4;
        private const int FullScanInterval = 256;
        private const int StatusInterval = 1800;

        private PrefabSystem m_PrefabSystem;
        private SimulationSystem m_SimulationSystem;
        private Game.Net.SearchSystem m_NetSearch;
        /// <summary>Last parking gate outcome per building (logged when it changes).</summary>
        private readonly Dictionary<Entity, string> m_GateStatus = new Dictionary<Entity, string>();
        private EntityQuery m_BuildingQuery;
        private EntityQuery m_SubNetBuildingQuery;
        private readonly Dictionary<Entity, int> m_FirstSeen = new Dictionary<Entity, int>();
        private readonly HashSet<Entity> m_Emitted = new HashSet<Entity>();
        private readonly Dictionary<Entity, string> m_LastStatus = new Dictionary<Entity, string>();
        /// <summary>Electricity nudges per building (count, last frame): at most <see cref="MaxElectricityTouches"/>.</summary>
        private readonly Dictionary<Entity, int2> m_ElectricityTouches = new Dictionary<Entity, int2>();
        private const int MaxElectricityTouches = 3;
        private const int ElectricityTouchGap = 32;
        private int m_Frame;
        private bool m_Failed;

        public static int SubNetsEmitted { get; private set; }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_SimulationSystem = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_NetSearch = World.GetOrCreateSystemManaged<Game.Net.SearchSystem>();
            m_BuildingQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Transform>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            m_SubNetBuildingQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Transform>(), ComponentType.ReadOnly<Game.Net.SubNet>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
        }

        protected override void OnUpdate()
        {
            if (m_Failed || !ArchitectePrefabSystem.Done) return;
            // Site lanes off: still needed for service designs (their electricity marker sub-nets).
            if ((!SiteLaneBuilder.Enabled || !LaneCatalog.Ready) && !PrefabRegistry.HasServices) return;
            m_Frame++;
            if (m_Frame % ScanInterval != 0) return;
            try { Scan(m_Frame % FullScanInterval == 0, Mod.DevMode && m_Frame % StatusInterval < ScanInterval); }
            catch (Exception e)
            {
                m_Failed = true;
                Mod.Log.Error(e, "[Architecte][SiteNets] failed; no more site sub-nets this session");
            }
        }

        private void Scan(bool full, bool logStatus)
        {
            PrefabRegistry.EnsureEntityMap(m_PrefabSystem);
            var statusLines = 0;
            var gateTree = default(Colossal.Collections.NativeQuadTree<Entity, Game.Common.QuadTreeBoundsXZ>);
            var gateReady = false;
            using (var buildings = (full ? m_BuildingQuery : m_SubNetBuildingQuery).ToEntityArray(Allocator.Temp))
            {
                var alive = new HashSet<Entity>();
                foreach (var e in buildings)
                {
                    var prefab = EntityManager.GetComponentData<PrefabRef>(e).m_Prefab;
                    if (!PrefabRegistry.TryGetByEntity(prefab, out var design, out var level)) continue;
                    if (!EntityManager.HasBuffer<Game.Prefabs.SubNet>(prefab) || EntityManager.GetBuffer<Game.Prefabs.SubNet>(prefab, true).Length == 0) continue;
                    alive.Add(e);
                    if (HasLiveSubNets(e))
                    {
                        m_FirstSeen.Remove(e);
                        if (full && SiteLaneBuilder.Enabled)
                        {
                            if (!gateReady)
                            {
                                gateTree = m_NetSearch.GetNetSearchTree(true, out var deps);
                                deps.Complete();
                                gateReady = true;
                            }
                            Gate(gateTree, e, design.DesignId, level);
                        }
                        if (design.IsService) TouchForElectricity(e, design.DesignId);
                        if (logStatus && statusLines++ < 12) LogStatus(e, design.DesignId, level); // each one scans all cars: cap it
                        continue;
                    }
                    if (m_Emitted.Contains(e)) continue;
                    if (EntityManager.HasComponent<UnderConstruction>(e) && EntityManager.GetComponentData<UnderConstruction>(e).m_NewPrefab != Entity.Null)
                        continue; // level-up in progress: BuildingConstructionSystem recreates the sub-nets
                    if (!m_FirstSeen.TryGetValue(e, out var first)) { m_FirstSeen[e] = m_Frame; continue; }
                    if (m_Frame - first < GraceFrames) continue;
                    var n = EmitSubNetDefinitions(EntityManager, e, prefab);
                    // BuildingConstructionSystem.UpdatePrefab: the owner is Updated in the frame its sub-nets are
                    // emitted, so the graph systems (electricity markers) look at it again.
                    if (design.IsService) EntityManager.AddComponent<Updated>(e);
                    m_Emitted.Add(e);
                    m_FirstSeen.Remove(e);
                    SubNetsEmitted += n;
                    Mod.LogVerbose($"[Architecte][SiteNets] {design.DesignId} L{level} building={e.Index}:{e.Version}: created {n} sub-net definitions ('{LaneCatalog.DriveNet?.name}')");
                }
                if (!full) return; // only a full scan knows which buildings are gone
                m_Emitted.RemoveWhere(x => !alive.Contains(x));
                var stale = new List<Entity>();
                foreach (var k in m_FirstSeen.Keys) if (!alive.Contains(k)) stale.Add(k);
                foreach (var k in m_LastStatus.Keys) if (!alive.Contains(k)) stale.Add(k);
                foreach (var k in m_ElectricityTouches.Keys) if (!alive.Contains(k)) stale.Add(k);
                foreach (var k in m_GateStatus.Keys) if (!alive.Contains(k)) stale.Add(k);
                foreach (var k in stale) { m_FirstSeen.Remove(k); m_LastStatus.Remove(k); m_ElectricityTouches.Remove(k); m_GateStatus.Remove(k); }
            }
        }

        /// <summary>Rear / side access: parking lanes on a pathway island stop attracting car trips until a road
        /// reaches that part of the driveway (<see cref="SiteParkingGate"/>). One log line when the outcome changes.</summary>
        private void Gate(Colossal.Collections.NativeQuadTree<Entity, Game.Common.QuadTreeBoundsXZ> tree, Entity building, string designId, int level)
        {
            try
            {
                var r = SiteParkingGate.Apply(EntityManager, tree, building);
                if (r.Lanes == 0) return;
                GateDisabledLanes += r.Disabled; GateEnabledLanes += r.Enabled;
                var s = r.ToString();
                var key = $"{r.ConnectedGroups}/{r.Groups}";
                if (m_GateStatus.TryGetValue(building, out var last) && last == key && !r.Changed) return;
                m_GateStatus[building] = key;
                if (r.ConnectedGroups < r.Groups || r.Changed)
                    Mod.Log.Info($"[Architecte][SiteNets] {designId} L{level} building={building.Index}:{building.Version}: {s}" +
                                 (r.ConnectedGroups < r.Groups ? " (no road reaches part of the driveway: that parking is decorative until one does)" : ""));
            }
            catch (Exception e)
            {
                Mod.Log.Warn(e, $"[Architecte][SiteNets] parking gate failed for building {building.Index}:{building.Version}");
            }
        }

        /// <summary>Parking lanes taken out of / put back into buildings' spawn locations this session.</summary>
        public static int GateDisabledLanes { get; private set; }
        public static int GateEnabledLanes { get; private set; }

        private bool HasLiveSubNets(Entity building)
        {
            if (!EntityManager.HasBuffer<Game.Net.SubNet>(building)) return false;
            var buf = EntityManager.GetBuffer<Game.Net.SubNet>(building, true);
            for (var i = 0; i < buf.Length; i++)
                if (EntityManager.Exists(buf[i].m_SubNet) && !EntityManager.HasComponent<Deleted>(buf[i].m_SubNet)) return true;
            return false;
        }

        /// <summary>Marks a service building Updated (bounded) while it has live electricity marker nodes but no
        /// ElectricityBuildingConnection although it is a producer, battery, transformer or consumer.</summary>
        private void TouchForElectricity(Entity building, string designId)
        {
            if (EntityManager.HasComponent<ElectricityBuildingConnection>(building)) return;
            if (!EntityManager.HasComponent<ElectricityProducer>(building) && !EntityManager.HasComponent<Game.Buildings.Battery>(building)
                && !EntityManager.HasComponent<Game.Buildings.Transformer>(building) && !EntityManager.HasComponent<ElectricityConsumer>(building)) return;
            m_ElectricityTouches.TryGetValue(building, out var t);
            if (t.x >= MaxElectricityTouches || (t.x > 0 && m_Frame - t.y < ElectricityTouchGap)) return;
            var markers = CountMarkerNodes(EntityManager, building);
            if (markers == 0) return;
            EntityManager.AddComponent<Updated>(building);
            m_ElectricityTouches[building] = new int2(t.x + 1, m_Frame);
            ElectricityTouches++;
            Mod.LogVerbose($"[Architecte][SiteNets] {designId} building={building.Index}:{building.Version}: {markers} electricity marker node(s) live but no ElectricityBuildingConnection: marked Updated (nudge {t.x + 1}/{MaxElectricityTouches})");
        }

        /// <summary>Electricity nudges done this session (AutoTest diagnostics).</summary>
        public static int ElectricityTouches { get; private set; }

        /// <summary>Live sub-net nodes of <paramref name="building"/> whose net prefab has ElectricityConnectionData.</summary>
        public static int CountMarkerNodes(EntityManager em, Entity building)
        {
            if (!em.HasBuffer<Game.Net.SubNet>(building)) return 0;
            var buf = em.GetBuffer<Game.Net.SubNet>(building, true);
            var n = 0;
            for (var i = 0; i < buf.Length; i++)
            {
                var sn = buf[i].m_SubNet;
                if (!em.Exists(sn) || em.HasComponent<Deleted>(sn) || !em.HasComponent<Game.Net.Node>(sn) || !em.HasComponent<PrefabRef>(sn)) continue;
                if (em.HasComponent<ElectricityConnectionData>(em.GetComponentData<PrefabRef>(sn).m_Prefab)) n++;
            }
            return n;
        }

        /// <summary>BuildingConstructionSystem.CreateNets / CreateSubNet for an existing owner (Permanent definitions
        /// with m_Owner = the building, generated this frame). Does not mark the owner Updated.</summary>
        public static int EmitSubNetDefinitions(EntityManager EntityManager, Entity building, Entity prefab)
        {
            var subNets = new List<Game.Prefabs.SubNet>();
            var pbuf = EntityManager.GetBuffer<Game.Prefabs.SubNet>(prefab, true);
            for (var i = 0; i < pbuf.Length; i++) subNets.Add(pbuf[i]);
            var transform = EntityManager.GetComponentData<Transform>(building);
            if (!EntityManager.HasBuffer<Game.Net.SubNet>(building)) EntityManager.AddBuffer<Game.Net.SubNet>(building);

            // Node positions: average of the curve ends sharing a node index (ZoneSpawnSystem.Spawn).
            var nodePositions = new List<float4>();
            foreach (var s in subNets)
            {
                AddNode(nodePositions, s.m_NodeIndex.x, s.m_Curve.a);
                AddNode(nodePositions, s.m_NodeIndex.y, s.m_Curve.d);
            }
            for (var j = 0; j < nodePositions.Count; j++) nodePositions[j] /= math.max(1f, nodePositions[j].w);

            var random = new Unity.Mathematics.Random((uint)(building.Index * 7919 + 17) | 1u);
            foreach (var s in subNets)
            {
                var e = EntityManager.CreateEntity();
                EntityManager.AddComponentData(e, new CreationDefinition
                {
                    m_Prefab = s.m_Prefab,
                    m_Owner = building,
                    m_RandomSeed = random.NextInt(),
                    m_Flags = CreationFlags.Permanent,
                });
                EntityManager.AddComponentData(e, default(Updated));
                var course = default(NetCourse);
                course.m_Curve = ObjectUtils.LocalToWorld(transform.m_Position, transform.m_Rotation, s.m_Curve);
                course.m_StartPosition.m_Position = course.m_Curve.a;
                course.m_StartPosition.m_Rotation = NetUtils.GetNodeRotation(MathUtils.StartTangent(course.m_Curve), transform.m_Rotation);
                course.m_StartPosition.m_CourseDelta = 0f;
                course.m_StartPosition.m_Elevation = new float2(s.m_Curve.a.y);
                course.m_StartPosition.m_ParentMesh = s.m_ParentMesh.x;
                if (s.m_NodeIndex.x >= 0)
                    course.m_StartPosition.m_Position = ObjectUtils.LocalToWorld(transform.m_Position, transform.m_Rotation, nodePositions[s.m_NodeIndex.x].xyz);
                course.m_EndPosition.m_Position = course.m_Curve.d;
                course.m_EndPosition.m_Rotation = NetUtils.GetNodeRotation(MathUtils.EndTangent(course.m_Curve), transform.m_Rotation);
                course.m_EndPosition.m_CourseDelta = 1f;
                course.m_EndPosition.m_Elevation = new float2(s.m_Curve.d.y);
                course.m_EndPosition.m_ParentMesh = s.m_ParentMesh.y;
                if (s.m_NodeIndex.y >= 0)
                    course.m_EndPosition.m_Position = ObjectUtils.LocalToWorld(transform.m_Position, transform.m_Rotation, nodePositions[s.m_NodeIndex.y].xyz);
                course.m_Length = MathUtils.Length(course.m_Curve);
                course.m_FixedIndex = -1;
                course.m_StartPosition.m_Flags |= CoursePosFlags.IsFirst | CoursePosFlags.DisableMerge;
                course.m_EndPosition.m_Flags |= CoursePosFlags.IsLast | CoursePosFlags.DisableMerge;
                if (course.m_StartPosition.m_Position.Equals(course.m_EndPosition.m_Position))
                {
                    course.m_StartPosition.m_Flags |= CoursePosFlags.IsLast;
                    course.m_EndPosition.m_Flags |= CoursePosFlags.IsFirst;
                }
                EntityManager.AddComponentData(e, course);
                if (s.m_Upgrades != default(CompositionFlags))
                    EntityManager.AddComponentData(e, new Game.Net.Upgraded { m_Flags = s.m_Upgrades });
            }
            return subNets.Count;
        }

        private static void AddNode(List<float4> nodes, int index, float3 p)
        {
            if (index < 0) return;
            while (nodes.Count <= index) nodes.Add(default);
            nodes[index] += new float4(p, 1f);
        }

        /// <summary>One line per building when its counts change (sub-net edges, street link, parking links,
        /// slots, parked cars), with the simulation frame so a run shows whether cars park there over time.</summary>
        private bool LogStatus(Entity building, string designId, int level)
        {
            var s = AutoTest.AutoTestLanes.Describe(EntityManager, building);
            if (m_LastStatus.TryGetValue(building, out var last) && last == s) return false;
            m_LastStatus[building] = s;
            Mod.LogVerbose($"[Architecte][SiteNets] status simFrame={m_SimulationSystem.frameIndex} {designId} L{level} building={building.Index}: {s}");
            return true;
        }
    }
}
