using System;
using System.Collections.Generic;
using Architecte.Core.Placement;
using Architecte.Mod.Prefabs;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Objects;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Game.Zones;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace Architecte.Mod.Systems.Placement
{
    /// <summary>One "build this prefab on that lot" order.</summary>
    public sealed class LotOrder
    {
        public Entity Prefab;
        public string PrefabName;
        public Entity Block;
        /// <summary>Cell span on the block: x0..x0+Width-1, rows 0..Depth-1 (0 = road).</summary>
        public int X0, Width, Depth;
        /// <summary>Growables to demolish first (the "replace" case). Never non-growables: the tool filters.</summary>
        public List<Entity> Replace = new List<Entity>();
        /// <summary>true = construction site first (like ZoneSpawnSystem); false = finished building at once.</summary>
        public bool Construction = true;
        public int Seed;
        public string Source = "tool";
        /// <summary>Filled when the definition is created.</summary>
        public float3 Position;
        public quaternion Rotation;
        public Action<LotOrder> OnSpawned;

        // ---- design orders (build-in-city): Prefab is resolved from the registry once the design is registered

        /// <summary>Library design to build. With <see cref="Prefab"/> = Null, LotSpawnSystem waits until the
        /// design's L1 prefab for this lot size exists and is initialised (a design saved this frame is registered
        /// a frame or more later), then picks the zone variant (<see cref="BuildPlan.ChooseZone"/>).</summary>
        public string ConfigId;
        /// <summary>Display name for messages and logs.</summary>
        public string Name;
        /// <summary>Zone the lot cells already have (preferred variant), or null.</summary>
        public string PreferZoneName;
        /// <summary>Give the lot cells the building's zone first (what ApplyZonesSystem does after the zone tool),
        /// so ZoneCheckSystem accepts the building on an unzoned lot.</summary>
        public bool ZoneLot;
        /// <summary>Re-check the lot (and re-list the growables to replace) right before building.</summary>
        public bool Recheck;
        /// <summary>The zone the lot was given ("" when ZoneLot is off). Filled when the prefab is resolved.</summary>
        public string ZoneName = "";
        public ZoneType ZoneType;
        /// <summary>Why the order was dropped (also passed to OnFailed).</summary>
        public string Problem;
        public Action<LotOrder, string> OnFailed;
        /// <summary>Frames spent waiting for the registration.</summary>
        public int WaitedFrames;
        /// <summary>The registered variant the order builds ("{configId}_{zoneSlug}"); recorded in the variant index
        /// once spawned, so it stays registered for the saves that will contain the building.</summary>
        public string VariantId;
        /// <summary>The design had no variant for the city's theme: its registration was re-queued with that theme.</summary>
        public bool ThemeVariantRequested;

        // ---- service designs: one non-spawnable prefab, never zoned, built finished, paid like the vanilla tool
        /// <summary>Set when the order resolved to a service design's prefab.</summary>
        public bool IsService;
        /// <summary>Construction cost charged when the building is spawned (PlaceableObjectData.m_ConstructionCost).</summary>
        public int Cost;
        /// <summary>City money right before / after the charge (AutoTest checks).</summary>
        public int MoneyBefore, MoneyAfter;
        public bool Charged;

        // ---- plot orders (lot-first Platter route): no block; the building replaces this placed Architecte plot
        /// <summary>A placed plot (<see cref="Plots.ArchitectePlot"/>). When set, Block/X0 are ignored: the plot's
        /// transform is taken, the plot is deleted and the building created at exactly that transform two frames
        /// later. Width/Depth must be the plot's size. Fails when the plot is gone (bulldozed) by then.</summary>
        public Entity Plot;
        /// <summary>The design was saved just for this order (a plot's Build): when the order fails, nothing was built
        /// from it, so it is deleted from the library again instead of cluttering it (see PlotSystem.Build).</summary>
        public bool DeleteDesignOnFail;
        /// <summary>Set when <see cref="DeleteDesignOnFail"/> removed the design.</summary>
        public bool DesignDeleted;

        // ---- rebuild orders (Systems.DesignMigrationSystem): a placed copy whose prefab is a retired zone variant or
        // missing (grey placeholder after a load) is replaced by the design's current variant at the same spot
        /// <summary>The building to replace. When set, Block/X0 are ignored: once the new prefab is resolved, the
        /// building is deleted (like a demolished growable) and the new one created at its transform two frames later,
        /// shifted along its forward axis so the front edge stays when the depth differs.</summary>
        public Entity Rebuild;
        /// <summary>Lot depth (cells) of the building being replaced; 0 = same as the new one.</summary>
        public int RebuildOldDepth;
    }

    /// <summary>Spawns buildings exactly the way ZoneSpawnSystem.SpawnBuildingJob.Spawn does: an entity with
    /// CreationDefinition (Permanent [| Construction]) + ObjectDefinition at ZoneUtils.GetPosition/GetRotation of
    /// the block, with the height sampled at the lot front. GenerateObjectsSystem turns it into the building,
    /// even while the game is paused. Shared by plot builds, rebuilds, the lot test harness and the AutoTest
    /// harness (AutoTestWorld.CreateDefinition).</summary>
    public static class LotSpawner
    {
        /// <summary>The definition entity itself (+ Updated, + Deleted so it is cleaned up after generation).</summary>
        public static Entity CreateDefinition(EntityManager em, Entity prefab, float3 position, quaternion rotation, int seed, bool construction)
        {
            var e = em.CreateEntity(ComponentType.ReadWrite<CreationDefinition>(), ComponentType.ReadWrite<ObjectDefinition>(), ComponentType.ReadWrite<Updated>(), ComponentType.ReadWrite<Deleted>());
            var flags = CreationFlags.Permanent;
            if (construction) flags |= CreationFlags.Construction;
            em.SetComponentData(e, new CreationDefinition { m_Prefab = prefab, m_Flags = flags, m_RandomSeed = seed });
            em.SetComponentData(e, new ObjectDefinition
            {
                m_ParentMesh = -1,
                m_Position = position,
                m_Rotation = rotation,
                m_LocalPosition = position,
                m_LocalRotation = rotation,
            });
            return e;
        }

        /// <summary>The prefab's sub-nets as Permanent definitions owned by the building that the definition at
        /// (<paramref name="position"/>, <paramref name="rotation"/>) creates in the same frame: ZoneSpawnSystem.Spawn /
        /// CreateSubNet (OwnerDefinition, not m_Owner), the vanilla way a spawned building gets its sub-nets together
        /// with its Created frame. Returns the number of definitions.</summary>
        public static int CreateSubNetDefinitions(EntityManager em, Entity prefab, float3 position, quaternion rotation, int seed)
        {
            if (!em.HasBuffer<Game.Prefabs.SubNet>(prefab)) return 0;
            var buf = em.GetBuffer<Game.Prefabs.SubNet>(prefab, true);
            var subNets = new List<Game.Prefabs.SubNet>();
            for (var i = 0; i < buf.Length; i++) subNets.Add(buf[i]);
            var owner = new OwnerDefinition { m_Prefab = prefab, m_Position = position, m_Rotation = rotation };
            var nodes = new List<float4>();
            void AddNode(int index, float3 p)
            {
                if (index < 0) return;
                while (nodes.Count <= index) nodes.Add(default);
                nodes[index] += new float4(p, 1f);
            }
            foreach (var s in subNets) { AddNode(s.m_NodeIndex.x, s.m_Curve.a); AddNode(s.m_NodeIndex.y, s.m_Curve.d); }
            for (var j = 0; j < nodes.Count; j++) nodes[j] /= math.max(1f, nodes[j].w);
            var random = new Unity.Mathematics.Random((uint)seed | 1u);
            foreach (var s in subNets)
            {
                var e = em.CreateEntity();
                em.AddComponentData(e, new CreationDefinition { m_Prefab = s.m_Prefab, m_RandomSeed = random.NextInt(), m_Flags = CreationFlags.Permanent });
                em.AddComponentData(e, default(Updated));
                em.AddComponentData(e, owner);
                var c = default(Game.Tools.NetCourse);
                c.m_Curve = ObjectUtils.LocalToWorld(position, rotation, s.m_Curve);
                c.m_StartPosition.m_Position = c.m_Curve.a;
                c.m_StartPosition.m_Rotation = Game.Net.NetUtils.GetNodeRotation(Colossal.Mathematics.MathUtils.StartTangent(c.m_Curve), rotation);
                c.m_StartPosition.m_CourseDelta = 0f;
                c.m_StartPosition.m_Elevation = new float2(s.m_Curve.a.y);
                c.m_StartPosition.m_ParentMesh = s.m_ParentMesh.x;
                if (s.m_NodeIndex.x >= 0) c.m_StartPosition.m_Position = ObjectUtils.LocalToWorld(position, rotation, nodes[s.m_NodeIndex.x].xyz);
                c.m_EndPosition.m_Position = c.m_Curve.d;
                c.m_EndPosition.m_Rotation = Game.Net.NetUtils.GetNodeRotation(Colossal.Mathematics.MathUtils.EndTangent(c.m_Curve), rotation);
                c.m_EndPosition.m_CourseDelta = 1f;
                c.m_EndPosition.m_Elevation = new float2(s.m_Curve.d.y);
                c.m_EndPosition.m_ParentMesh = s.m_ParentMesh.y;
                if (s.m_NodeIndex.y >= 0) c.m_EndPosition.m_Position = ObjectUtils.LocalToWorld(position, rotation, nodes[s.m_NodeIndex.y].xyz);
                c.m_Length = Colossal.Mathematics.MathUtils.Length(c.m_Curve);
                c.m_FixedIndex = -1;
                c.m_StartPosition.m_Flags |= Game.Tools.CoursePosFlags.IsFirst | Game.Tools.CoursePosFlags.DisableMerge;
                c.m_EndPosition.m_Flags |= Game.Tools.CoursePosFlags.IsLast | Game.Tools.CoursePosFlags.DisableMerge;
                if (c.m_StartPosition.m_Position.Equals(c.m_EndPosition.m_Position))
                {
                    c.m_StartPosition.m_Flags |= Game.Tools.CoursePosFlags.IsLast;
                    c.m_EndPosition.m_Flags |= Game.Tools.CoursePosFlags.IsFirst;
                }
                em.AddComponentData(e, c);
                if (s.m_Upgrades != default(Game.Prefabs.CompositionFlags))
                    em.AddComponentData(e, new Game.Net.Upgraded { m_Flags = s.m_Upgrades });
            }
            return subNets.Count;
        }

        /// <summary>Transform of a lot covering cells [x0, x0+w) x [0, d) of the block, the ZoneSpawnSystem way.</summary>
        public static Transform LotTransform(Block block, int x0, int w, int d, ref TerrainHeightData terrain, float placementOffsetY = 0f)
        {
            var t = new Transform
            {
                m_Position = ZoneUtils.GetPosition(block, new int2(x0, 0), new int2(x0 + w, d)),
                m_Rotation = ZoneUtils.GetRotation(block),
            };
            if (terrain.isCreated)
            {
                var front = BuildingUtils.CalculateFrontPosition(t, d);
                t.m_Position.y = TerrainUtils.SampleHeight(ref terrain, front) + placementOffsetY;
            }
            return t;
        }

        /// <summary>World corners of the lot (front-left, front-right, back-right, back-left) at the block height,
        /// for the overlay.</summary>
        public static void LotFrame(Block block, int x0, int w, int d, out float3 center, out float2 forward, out float2 right)
        {
            center = ZoneUtils.GetPosition(block, new int2(x0, 0), new int2(x0 + w, d));
            forward = block.m_Direction;
            right = new float2(forward.y, -forward.x); // MathUtils.Right
        }

        /// <summary>Is this building a growable we may demolish to make room (zoned, not signature/placeable)?
        /// Our own zoned designs carry the plopped-growable tag (protected) but stay replaceable by the tool, as
        /// they were before the tag.</summary>
        public static bool IsReplaceableGrowable(EntityManager em, Entity building)
        {
            if (!em.Exists(building) || !em.HasComponent<Building>(building) || !em.HasComponent<PrefabRef>(building)) return false;
            if (em.HasComponent<Temp>(building) || em.HasComponent<Deleted>(building) || em.HasComponent<Owner>(building)) return false;
            var prefab = em.GetComponentData<PrefabRef>(building).m_Prefab;
            if (!em.HasComponent<SpawnableBuildingData>(prefab) || em.HasComponent<SignatureBuildingData>(prefab)) return false;
            return !em.HasComponent<PlaceableZonedBuildingData>(prefab) || IsOurDesign(em, prefab);
        }

        private static bool IsOurDesign(EntityManager em, Entity prefab)
        {
            var ps = em.World.GetExistingSystemManaged<PrefabSystem>();
            if (ps == null) return false;
            PrefabRegistry.EnsureEntityMap(ps);
            return PrefabRegistry.TryGetByEntity(prefab, out var d, out _) && !d.IsService;
        }
    }

    /// <summary>Runs the queued <see cref="LotOrder"/>s on the main thread, before ModificationSystem (like the
    /// AutoTest harness), so it works whether or not the tool is still active.
    /// Step 0 (design orders only): wait until the design's prefab is registered and initialised, pick the zone variant.
    /// Step 1: re-check the lot if asked, zone its cells (Cell.m_Zone + Updated on the block, like ApplyZonesSystem)
    /// and demolish replaced growables (adds Deleted, like vanilla CondemnedBuildingSystem).
    /// Step 2, two frames later so the cells are re-checked and free: create the definition.</summary>
    public partial class LotSpawnSystem : GameSystemBase
    {
        /// <summary>Registration of a design saved this frame takes a frame or two (one design per frame, then
        /// PrefabInitializeSystem); a long queue or a slow generation more. Give up after ~30 s.</summary>
        public const int RegistrationTimeoutFrames = 1800;

        private static readonly Queue<LotOrder> s_Queue = new Queue<LotOrder>();
        private readonly List<LotOrder> m_Resolving = new List<LotOrder>();
        private readonly List<(LotOrder order, int wait)> m_Waiting = new List<(LotOrder, int)>();
        /// <summary>Plot builds whose batches get refreshed: seen in game, a building created on a plot's spot kept
        /// the blue selection outline (a stale MeshLayer.Outline; no Error / Warning / Override / Highlighted / Temp
        /// on it) until its batches were updated. Refreshed ~30 frames after the spawn and once more when its
        /// construction ends.</summary>
        private readonly List<PlotRefresh> m_Refresh = new List<PlotRefresh>();

        private sealed class PlotRefresh
        {
            public Entity Prefab, Building;
            public float3 Position;
            public int Frames;
            public bool First, Construction;
        }
        private TerrainSystem m_TerrainSystem;
        private PrefabSystem m_PrefabSystem;
        private CitySystem m_CitySystem;

        public static void Enqueue(LotOrder order) => s_Queue.Enqueue(order);
        public static int Pending => s_Queue.Count;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_TerrainSystem = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_CitySystem = World.GetOrCreateSystemManaged<CitySystem>();
        }

        protected override void OnUpdate()
        {
            while (s_Queue.Count > 0)
            {
                var o = s_Queue.Dequeue();
                if (o.Prefab == Entity.Null && !string.IsNullOrEmpty(o.ConfigId)) m_Resolving.Add(o);
                else Prepare(o);
            }
            for (var i = 0; i < m_Resolving.Count; i++)
            {
                var o = m_Resolving[i];
                bool done;
                try { done = TryResolve(o); }
                catch (Exception e) { Mod.Log.Error(e, $"[Architecte] Build in city ({o.Source}): resolving '{o.Name}' failed"); Fail(o, "error: " + e.Message); done = true; o.Prefab = Entity.Null; }
                if (!done) continue;
                m_Resolving.RemoveAt(i--);
                if (o.Prefab != Entity.Null) Prepare(o);
            }
            for (var i = 0; i < m_Waiting.Count; i++)
            {
                var (o, wait) = m_Waiting[i];
                if (wait > 0) { m_Waiting[i] = (o, wait - 1); continue; }
                m_Waiting.RemoveAt(i--);
                Spawn(o);
            }
            for (var i = 0; i < m_Refresh.Count; i++)
                if (TickRefresh(m_Refresh[i])) m_Refresh.RemoveAt(i--);
        }

        /// <summary>True when done with this entry.</summary>
        private bool TickRefresh(PlotRefresh r)
        {
            r.Frames++;
            if (r.Frames > 60 * 60 * 20) return true; // give up after ~20 min of frames
            if (!r.First)
            {
                if (r.Frames < 30) return false;
                if (r.Building == Entity.Null)
                {
                    using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Transform>() }, None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() } }))
                    using (var es = q.ToEntityArray(Unity.Collections.Allocator.Temp))
                        foreach (var e in es)
                            if (EntityManager.GetComponentData<PrefabRef>(e).m_Prefab == r.Prefab && math.distance(EntityManager.GetComponentData<Transform>(e).m_Position.xz, r.Position.xz) < 2f) { r.Building = e; break; }
                    if (r.Building == Entity.Null) return r.Frames > 600;
                }
                RefreshBatches(r.Building);
                r.First = true;
                return !r.Construction;
            }
            if (!EntityManager.Exists(r.Building) || EntityManager.HasComponent<Deleted>(r.Building)) return true;
            if (EntityManager.HasComponent<UnderConstruction>(r.Building)) return false;
            RefreshBatches(r.Building);
            return true;
        }

        private void RefreshBatches(Entity building)
        {
            if (!EntityManager.Exists(building)) return;
            var list = new List<Entity> { building };
            if (EntityManager.HasBuffer<Game.Objects.SubObject>(building))
                foreach (var so in EntityManager.GetBuffer<Game.Objects.SubObject>(building, true)) list.Add(so.m_SubObject);
            foreach (var e in list)
                if (EntityManager.Exists(e) && !EntityManager.HasComponent<Deleted>(e) && !EntityManager.HasComponent<BatchesUpdated>(e))
                    EntityManager.AddComponent<BatchesUpdated>(e);
        }

        /// <summary>Design order: true when resolved (Prefab set) or failed (Prefab stays Null).</summary>
        private bool TryResolve(LotOrder o)
        {
            o.WaitedFrames++;
            if (ArchitectePrefabSystem.IsQueued(o.ConfigId)) return TimedOut(o, "still queued for registration");
            // The design's current kind decides (a design edited from service to growable keeps its old service
            // prefab until restart).
            var current = Architecte.Mod.Library.DesignLibrary.Instance?.Get(o.ConfigId);
            if (current != null && current.IsService && o.Rebuild != Entity.Null) { Fail(o, "the design is now a city service; placed growable copies are left as they are"); return true; }
            if (current != null && current.IsService)
            {
                var service = PrefabRegistry.ServiceFor(o.ConfigId);
                if (service != null) return TryResolveService(o, service);
                if (ArchitectePrefabSystem.TryGetOutcome(o.ConfigId, out var why) && why != null) { Fail(o, why); return true; }
                return TimedOut(o, "service design not registered yet");
            }
            var variants = new List<RegisteredDesign>();
            foreach (var d in PrefabRegistry.ForConfig(o.ConfigId))
                if (!d.IsService && d.LotWidth == o.Width && d.LotDepth == o.Depth) variants.Add(d);
            if (variants.Count == 0)
            {
                if (ArchitectePrefabSystem.TryGetOutcome(o.ConfigId, out var problem) && problem != null) { Fail(o, problem); return true; }
                return TimedOut(o, $"no registered {o.Width}x{o.Depth} prefab");
            }
            var cityTheme = LotAnalyzer.CityTheme(World, m_PrefabSystem);
            if (WantsThemeVariant(o, current, variants, cityTheme)) return TimedOut(o, $"registering the '{cityTheme}' variant");
            variants.Sort((a, b) => string.CompareOrdinal(a.ZoneName, b.ZoneName));
            var zv = new List<ZoneVariant>();
            foreach (var v in variants)
            {
                var z = ZoneCatalog.Snapshot.Find(x => x.Name == v.ZoneName);
                zv.Add(new ZoneVariant(v.ZoneName, z?.Theme));
            }
            var pick = variants[Math.Max(0, BuildPlan.ChooseZone(zv, o.PreferZoneName, cityTheme))];
            var l1 = PrefabRegistry.GetLevelEntity(m_PrefabSystem, pick, 1);
            if (l1 == Entity.Null || !EntityManager.HasComponent<BuildingData>(l1) || !EntityManager.HasComponent<ObjectGeometryData>(l1))
                return TimedOut(o, "prefab entity not initialised");
            var lot = EntityManager.GetComponentData<BuildingData>(l1).m_LotSize;
            if (lot.x != o.Width || lot.y != o.Depth || EntityManager.GetComponentData<ObjectGeometryData>(l1).m_Size.y <= 0f)
                return TimedOut(o, $"prefab data not ready (lot {lot.x}x{lot.y})");
            if (o.ZoneLot)
            {
                var zone = ZoneCatalog.Snapshot.Find(x => x.Name == pick.ZoneName);
                if (zone == null || zone.Entity == Entity.Null || !EntityManager.HasComponent<ZoneData>(zone.Entity)) { Fail(o, $"zone '{pick.ZoneName}' not found"); return true; }
                o.ZoneType = EntityManager.GetComponentData<ZoneData>(zone.Entity).m_ZoneType;
                o.ZoneName = pick.ZoneName;
            }
            o.Prefab = l1;
            o.PrefabName = m_PrefabSystem.GetPrefabName(l1);
            o.VariantId = pick.DesignId;
            Mod.Log.Info($"[Architecte] Build in city ({o.Source}): '{o.Name}' prefab ready after {o.WaitedFrames} frame(s): '{o.PrefabName}' zone '{pick.ZoneName}' (of {variants.Count} variant(s))");
            return true;
        }

        /// <summary>Place-only designs register one variant per city theme seen so far (Core VariantPlan). A city of a
        /// theme the design has no variant for yet (the first city of that theme): remember the theme (next boot registers
        /// it directly) and re-register the design with it, then build on that variant. Once per order; orders onto a
        /// zoned block (harness) keep the block's zone instead.</summary>
        private bool WantsThemeVariant(LotOrder o, Architecte.Core.Config.BuildingConfig cfg, List<RegisteredDesign> variants, string cityTheme)
        {
            if (o.ThemeVariantRequested || cfg == null || cfg.IsService || string.IsNullOrEmpty(cityTheme) || !string.IsNullOrEmpty(o.PreferZoneName)) return false;
            if (cfg.Width != o.Width || cfg.Depth != o.Depth) return false;
            var matching = ZoneCatalog.For(ZoneCatalog.Snapshot, cfg.Zone, cfg.Density);
            var want = VariantPlan.PickForTheme(ZoneCatalog.Candidates(matching), cityTheme);
            if (want == null || variants.Exists(v => v.ZoneName == want)) return false;
            o.ThemeVariantRequested = true;
            if (VariantStore.Index.AddTheme(cityTheme)) VariantStore.Save();
            ArchitectePrefabSystem.EnqueueRegistration(cfg);
            Mod.Log.Info($"[Architecte] Build in city ({o.Source}): '{o.Name}' has no variant for this city's theme '{cityTheme}' ({want}); registering it first");
            return true;
        }

        /// <summary>Service design: its single prefab; no zoning, no construction phase (the vanilla object tool builds
        /// service buildings finished), and the construction cost is charged at spawn like ToolApplySystem does.</summary>
        private bool TryResolveService(LotOrder o, RegisteredDesign d)
        {
            if (d.LotWidth != o.Width || d.LotDepth != o.Depth)
            {
                if (ArchitectePrefabSystem.TryGetOutcome(o.ConfigId, out var problem) && problem != null) { Fail(o, problem); return true; }
                return TimedOut(o, $"service prefab is {d.LotWidth}x{d.LotDepth}, lot is {o.Width}x{o.Depth}");
            }
            var e = PrefabRegistry.GetLevelEntity(m_PrefabSystem, d, 1);
            if (e == Entity.Null || !EntityManager.HasComponent<BuildingData>(e) || !EntityManager.HasComponent<ObjectGeometryData>(e))
                return TimedOut(o, "service prefab entity not initialised");
            var lot = EntityManager.GetComponentData<BuildingData>(e).m_LotSize;
            if (lot.x != o.Width || lot.y != o.Depth || EntityManager.GetComponentData<ObjectGeometryData>(e).m_Size.y <= 0f)
                return TimedOut(o, $"service prefab data not ready (lot {lot.x}x{lot.y})");
            o.IsService = true;
            o.ZoneLot = false;
            o.Construction = false;
            o.ZoneName = "";
            o.Cost = EntityManager.HasComponent<PlaceableObjectData>(e) ? (int)System.Math.Min(int.MaxValue, EntityManager.GetComponentData<PlaceableObjectData>(e).m_ConstructionCost) : (int)(d.Figures?.ConstructionCost ?? 0);
            o.Prefab = e;
            o.PrefabName = m_PrefabSystem.GetPrefabName(e);
            Mod.Log.Info($"[Architecte] Build in city ({o.Source}): service '{o.Name}' prefab ready after {o.WaitedFrames} frame(s): '{o.PrefabName}' ({d.ServiceTypeId}) cost {o.Cost}");
            return true;
        }

        /// <summary>Subtracts the cost from the city's PlayerMoney (ToolApplySystem's way; unlimited money is handled
        /// by PlayerMoney itself).</summary>
        private void Charge(LotOrder o)
        {
            if (o.Cost <= 0) return;
            var city = m_CitySystem.City;
            if (city == Entity.Null || !EntityManager.HasComponent<Game.City.PlayerMoney>(city)) { Mod.Log.Warn($"[Architecte] Build in city ({o.Source}): no city money to charge {o.Cost} for '{o.Name}'"); return; }
            var money = EntityManager.GetComponentData<Game.City.PlayerMoney>(city);
            o.MoneyBefore = money.money;
            money.Subtract(o.Cost);
            EntityManager.SetComponentData(city, money);
            o.MoneyAfter = money.money;
            o.Charged = true;
            Mod.Log.Info($"[Architecte] Build in city ({o.Source}): charged {o.Cost} for '{o.Name}' (money {o.MoneyBefore} -> {o.MoneyAfter}{(money.m_Unlimited ? ", unlimited" : "")})");
        }

        private bool TimedOut(LotOrder o, string what)
        {
            if (o.WaitedFrames < RegistrationTimeoutFrames) return false;
            Fail(o, $"timed out waiting for the design's prefab ({what})");
            return true;
        }

        private void Fail(LotOrder o, string problem)
        {
            o.Problem = problem;
            Mod.Log.Warn($"[Architecte] Build in city ({o.Source}): '{o.Name ?? o.PrefabName}' not built: {problem}");
            if (o.DeleteDesignOnFail && !string.IsNullOrEmpty(o.ConfigId)) DeleteUnusedDesign(o);
            try { o.OnFailed?.Invoke(o, problem); }
            catch (Exception e) { Mod.Log.Error(e, "[Architecte] Build in city: OnFailed handler threw"); }
        }

        /// <summary>A design saved only for a failed order: delete it (JSON + thumbnails) unless a building in the city
        /// already uses one of its prefabs. Its registered prefabs stay until restart, like any deleted design.</summary>
        private void DeleteUnusedDesign(LotOrder o)
        {
            try
            {
                var lib = Architecte.Mod.Library.DesignLibrary.Instance;
                if (lib == null || !lib.Contains(o.ConfigId)) return;
                if (DesignInUse(o.ConfigId)) { Mod.Log.Info($"[Architecte] Build in city ({o.Source}): design {o.ConfigId} kept (a building uses it)"); return; }
                lib.Delete(o.ConfigId);
                Assets.DesignThumbnails.Delete(o.ConfigId);
                o.DesignDeleted = true;
                Mod.Log.Info($"[Architecte] Build in city ({o.Source}): design {o.ConfigId} '{o.Name}' deleted again (saved for this order, nothing was built)");
            }
            catch (Exception e) { Mod.Log.Warn(e, $"[Architecte] Build in city ({o.Source}): could not delete the unused design {o.ConfigId}"); }
        }

        private bool DesignInUse(string configId)
        {
            var prefabs = new HashSet<Entity>();
            foreach (var d in PrefabRegistry.ForConfig(configId))
                for (var level = 1; level <= 5; level++)
                {
                    var p = PrefabRegistry.GetLevelEntity(m_PrefabSystem, d, level);
                    if (p != Entity.Null) prefabs.Add(p);
                }
            if (prefabs.Count == 0) return false;
            using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>() }, None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() } }))
            using (var refs = q.ToComponentDataArray<PrefabRef>(Unity.Collections.Allocator.Temp))
                foreach (var r in refs)
                    if (prefabs.Contains(r.m_Prefab)) return true;
            return false;
        }

        /// <summary>Step 1: re-check, zone, demolish; spawn two frames later when anything changed.</summary>
        private void Prepare(LotOrder o)
        {
            if (o.Plot != Entity.Null) { PreparePlot(o); return; }
            if (o.Rebuild != Entity.Null) { PrepareRebuild(o); return; }
            if (o.Recheck)
            {
                var lot = LotAnalyzer.PickSite(EntityManager, o.Block, o.X0, o.Width, o.Depth);
                if (lot == null || !lot.Selection.CanBuild) { Fail(o, "lot no longer free: " + (lot?.Selection.Status.ToString() ?? "block gone")); return; }
                if (EntityManager.HasComponent<ObjectGeometryData>(o.Prefab))
                {
                    var h = EntityManager.GetComponentData<ObjectGeometryData>(o.Prefab).m_Size.y;
                    if (LotPicker.Fits(lot.Grid, lot.Selection, o.Width, o.Depth, h) == LotFit.TooTall) { Fail(o, $"taller ({h:0} m) than the height limit here"); return; }
                }
                o.Replace = lot.Growables;
            }
            var zoned = o.ZoneLot ? ZoneCells(EntityManager, o.Block, o.X0, o.Width, o.Depth, o.ZoneType) : 0;
            if (zoned > 0) Mod.Log.Info($"[Architecte] Build in city ({o.Source}): zoned {zoned} cell(s) of block {o.Block.Index}:{o.Block.Version} x{o.X0}+{o.Width} depth {o.Depth} as '{o.ZoneName}' (ZoneType {o.ZoneType.m_Index})");
            var demolished = 0;
            foreach (var b in o.Replace)
            {
                if (!LotSpawner.IsReplaceableGrowable(EntityManager, b)) continue;
                EntityManager.AddComponent<Deleted>(b);
                demolished++;
            }
            if (demolished > 0) Mod.Log.Info($"[Architecte] Build in city ({o.Source}): demolished {demolished} growable(s) to make room for '{o.PrefabName}'");
            m_Waiting.Add((o, demolished > 0 || zoned > 0 ? 2 : 0));
        }

        /// <summary>Plot order: take the plot's transform and delete it (like a bulldozed building); spawn two frames
        /// later, when the plot and its sub-objects are gone.</summary>
        private void PreparePlot(LotOrder o)
        {
            if (!Plots.PlotSystem.IsLivePlot(EntityManager, o.Plot)) { Fail(o, "the plot is gone (bulldozed?)"); return; }
            var p = EntityManager.GetComponentData<Plots.ArchitectePlot>(o.Plot);
            if (p.Width != o.Width || p.Depth != o.Depth) { Fail(o, $"plot is {p.Width}x{p.Depth}, the building {o.Width}x{o.Depth}"); return; }
            var t = EntityManager.GetComponentData<Transform>(o.Plot);
            o.Position = t.m_Position;
            o.Rotation = t.m_Rotation;
            o.ZoneLot = false;
            Plots.PlotSystem.MarkConsumed(o.Plot);
            EntityManager.AddComponent<Deleted>(o.Plot);
            Mod.Log.Info($"[Architecte] Build in city ({o.Source}): deleted plot {o.Plot.Index}:{o.Plot.Version} to build '{o.PrefabName}' at its transform");
            m_Waiting.Add((o, 2));
        }

        /// <summary>Rebuild order: take the old building's transform (front edge kept) and delete it like a demolished
        /// growable; spawn two frames later. The protected-growable tag makes the cells under the new building take its
        /// zone as an override, so the lot needs no re-zoning.</summary>
        private void PrepareRebuild(LotOrder o)
        {
            var b = o.Rebuild;
            if (!EntityManager.Exists(b) || EntityManager.HasComponent<Deleted>(b) || !EntityManager.HasComponent<Transform>(b)) { Fail(o, "the building is gone"); return; }
            var t = EntityManager.GetComponentData<Transform>(b);
            var shift = Architecte.Core.Placement.DesignMigration.FrontKeepingOffset(o.RebuildOldDepth, o.Depth);
            o.Position = t.m_Position + math.mul(t.m_Rotation, new float3(0f, 0f, shift));
            o.Rotation = t.m_Rotation;
            o.ZoneLot = false;
            EntityManager.AddComponent<Deleted>(b);
            Mod.Log.Info($"[Architecte] Build in city ({o.Source}): deleted building {b.Index}:{b.Version} to rebuild it as '{o.PrefabName}' at its transform" + (shift != 0f ? $" (moved {shift:0.#} m to keep the front edge: depth {o.RebuildOldDepth} -> {o.Depth})" : ""));
            m_Waiting.Add((o, 2));
        }

        /// <summary>ApplyZonesSystem's write for one lot: Cell.m_Zone on the visible cells x0..x0+w-1, rows
        /// 0..d-1, Overridden cleared, Updated on the block (CellCheckSystem re-checks it). Returns the cells changed.</summary>
        public static int ZoneCells(EntityManager em, Entity block, int x0, int w, int d, ZoneType zone)
        {
            if (!em.Exists(block) || !em.HasComponent<Block>(block) || !em.HasBuffer<Cell>(block)) return 0;
            var size = em.GetComponentData<Block>(block).m_Size;
            var cells = em.GetBuffer<Cell>(block);
            var n = 0;
            for (var y = 0; y < d && y < size.y; y++)
                for (var x = x0; x < x0 + w && x < size.x; x++)
                {
                    var i = y * size.x + x;
                    if (x < 0 || i >= cells.Length) continue;
                    var c = cells[i];
                    if ((c.m_State & CellFlags.Visible) == 0) continue;
                    if (c.m_Zone.Equals(zone) && (c.m_State & CellFlags.Overridden) == 0) continue;
                    c.m_Zone = zone;
                    c.m_State &= ~CellFlags.Overridden;
                    cells[i] = c;
                    n++;
                }
            if (n > 0 && !em.HasComponent<Updated>(block)) em.AddComponent<Updated>(block);
            return n;
        }

        private void Spawn(LotOrder o)
        {
            try
            {
                if (o.Plot != Entity.Null || o.Rebuild != Entity.Null) { SpawnOnPlot(o); return; }
                if (!EntityManager.Exists(o.Block) || !EntityManager.HasComponent<Block>(o.Block) || !EntityManager.Exists(o.Prefab))
                {
                    Fail(o, "block or prefab vanished");
                    return;
                }
                var block = EntityManager.GetComponentData<Block>(o.Block);
                var terrain = m_TerrainSystem.GetHeightData(true);
                var offset = 0f;
                if (EntityManager.HasComponent<PlaceableObjectData>(o.Prefab))
                {
                    var pod = EntityManager.GetComponentData<PlaceableObjectData>(o.Prefab);
                    if ((pod.m_Flags & (PlacementFlags.Shoreline | PlacementFlags.Floating)) == 0) offset = pod.m_PlacementOffset.y;
                }
                var t = LotSpawner.LotTransform(block, o.X0, o.Width, o.Depth, ref terrain, offset);
                o.Position = t.m_Position;
                o.Rotation = t.m_Rotation;
                LotSpawner.CreateDefinition(EntityManager, o.Prefab, t.m_Position, t.m_Rotation, o.Seed, o.Construction);
                if (o.IsService) Charge(o);
                RecordVariant(o);
                Mod.Log.Info($"[Architecte] Build in city ({o.Source}): spawned '{o.PrefabName}' on block {o.Block.Index}:{o.Block.Version} cells x{o.X0}+{o.Width} depth {o.Depth} at ({t.m_Position.x:0.0},{t.m_Position.y:0.0},{t.m_Position.z:0.0}) construction={o.Construction}");
                o.OnSpawned?.Invoke(o);
            }
            catch (Exception e)
            {
                Mod.Log.Error(e, $"[Architecte] Build in city ({o.Source}): spawning '{o.PrefabName}' failed");
                Fail(o, "spawn failed: " + e.Message);
            }
        }

        private static void RecordVariant(LotOrder o)
        {
            if (o.IsService || string.IsNullOrEmpty(o.VariantId)) return;
            try { VariantStore.Record(new[] { o.VariantId }); }
            catch (Exception e) { Mod.Log.Warn(e, "[Architecte] Recording the built variant failed"); }
        }

        private void SpawnOnPlot(LotOrder o)
        {
            if (!EntityManager.Exists(o.Prefab)) { Fail(o, "prefab vanished"); return; }
            LotSpawner.CreateDefinition(EntityManager, o.Prefab, o.Position, o.Rotation, o.Seed, o.Construction);
            if (o.IsService) Charge(o);
            m_Refresh.Add(new PlotRefresh { Prefab = o.Prefab, Position = o.Position, Construction = o.Construction });
            RecordVariant(o);
            var where = o.Plot != Entity.Null ? $"plot {o.Plot.Index}:{o.Plot.Version}" : $"the spot of building {o.Rebuild.Index}:{o.Rebuild.Version}";
            Mod.Log.Info($"[Architecte] Build in city ({o.Source}): spawned '{o.PrefabName}' on {where} ({o.Width}x{o.Depth}) at ({o.Position.x:0.00},{o.Position.y:0.00},{o.Position.z:0.00}) construction={o.Construction}");
            o.OnSpawned?.Invoke(o);
        }
    }
}
