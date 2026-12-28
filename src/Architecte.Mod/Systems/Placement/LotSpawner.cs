using System;
using System.Collections.Generic;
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
    }

    /// <summary>Spawns buildings exactly the way ZoneSpawnSystem.SpawnBuildingJob.Spawn does: an entity with
    /// CreationDefinition (Permanent [| Construction]) + ObjectDefinition at ZoneUtils.GetPosition/GetRotation of
    /// the block, with the height sampled at the lot front. GenerateObjectsSystem turns it into the building,
    /// even while the game is paused. Shared by the "Build in city" tool, the lot test harness and the AutoTest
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

        /// <summary>Is this building a growable we may demolish to make room (zoned, not signature/placeable)?</summary>
        public static bool IsReplaceableGrowable(EntityManager em, Entity building)
        {
            if (!em.Exists(building) || !em.HasComponent<Building>(building) || !em.HasComponent<PrefabRef>(building)) return false;
            if (em.HasComponent<Temp>(building) || em.HasComponent<Deleted>(building) || em.HasComponent<Owner>(building)) return false;
            var prefab = em.GetComponentData<PrefabRef>(building).m_Prefab;
            return em.HasComponent<SpawnableBuildingData>(prefab) && !em.HasComponent<PlaceableZonedBuildingData>(prefab) && !em.HasComponent<SignatureBuildingData>(prefab);
        }
    }

    /// <summary>Runs the queued <see cref="LotOrder"/>s on the main thread, before ModificationSystem (like the
    /// AutoTest harness), so it works whether or not the tool is still active. Step 1 demolishes replaced growables
    /// (adds Deleted, like vanilla CondemnedBuildingSystem). Step 2, two frames later so their zone cells are free,
    /// creates the definition.</summary>
    public partial class LotSpawnSystem : GameSystemBase
    {
        private static readonly Queue<LotOrder> s_Queue = new Queue<LotOrder>();
        private readonly List<(LotOrder order, int wait)> m_Waiting = new List<(LotOrder, int)>();
        private TerrainSystem m_TerrainSystem;
        private PrefabSystem m_PrefabSystem;

        public static void Enqueue(LotOrder order) => s_Queue.Enqueue(order);
        public static int Pending => s_Queue.Count;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_TerrainSystem = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
        }

        protected override void OnUpdate()
        {
            while (s_Queue.Count > 0)
            {
                var o = s_Queue.Dequeue();
                var demolished = 0;
                foreach (var b in o.Replace)
                {
                    if (!LotSpawner.IsReplaceableGrowable(EntityManager, b)) continue;
                    EntityManager.AddComponent<Deleted>(b);
                    demolished++;
                }
                if (demolished > 0) Mod.Log.Info($"[Architecte] Build in city ({o.Source}): demolished {demolished} growable(s) to make room for '{o.PrefabName}'");
                m_Waiting.Add((o, demolished > 0 ? 2 : 0));
            }
            for (var i = 0; i < m_Waiting.Count; i++)
            {
                var (o, wait) = m_Waiting[i];
                if (wait > 0) { m_Waiting[i] = (o, wait - 1); continue; }
                m_Waiting.RemoveAt(i--);
                Spawn(o);
            }
        }

        private void Spawn(LotOrder o)
        {
            try
            {
                if (!EntityManager.Exists(o.Block) || !EntityManager.HasComponent<Block>(o.Block) || !EntityManager.Exists(o.Prefab))
                {
                    Mod.Log.Warn($"[Architecte] Build in city ({o.Source}): block or prefab vanished; '{o.PrefabName}' not built");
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
                Mod.Log.Info($"[Architecte] Build in city ({o.Source}): spawned '{o.PrefabName}' on block {o.Block.Index}:{o.Block.Version} cells x{o.X0}+{o.Width} depth {o.Depth} at ({t.m_Position.x:0.0},{t.m_Position.y:0.0},{t.m_Position.z:0.0}) construction={o.Construction}");
                o.OnSpawned?.Invoke(o);
            }
            catch (Exception e)
            {
                Mod.Log.Error(e, $"[Architecte] Build in city ({o.Source}): spawning '{o.PrefabName}' failed");
            }
        }
    }
}
