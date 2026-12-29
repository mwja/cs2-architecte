using System;
using System.Collections.Generic;
using Architecte.Core.Config;
using Architecte.Core.Placement;
using Architecte.Mod.Prefabs;
using Game.Buildings;
using Game.Common;
using Game.Objects;
using Game.Prefabs;
using Game.Tools;
using Game.Zones;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace Architecte.Mod.Systems.Placement
{
    /// <summary>A lot on a zone block (LotSpawnSystem block orders: AutoTest harness and lot test).</summary>
    public sealed class PickedLot
    {
        public Entity Block;
        public LotGrid Grid;
        public LotSelection Selection;
        /// <summary>Zone of the anchor cell; null when unzoned or not a zone Architecte knows.</summary>
        public ZoneInfo Zone;
        /// <summary>Growables standing on the lot (up to its available depth).</summary>
        public List<Entity> Growables = new List<Entity>();
        /// <summary>Non-growable buildings on the lot: building here is refused.</summary>
        public int Others;
    }

    /// <summary>Main-thread reads of zone blocks for block orders (harness): cells to a core LotGrid, zone type
    /// to our ZoneInfo, buildings standing on a lot, and which registered designs fit.</summary>
    public static class LotAnalyzer
    {
        public static bool TryReadGrid(EntityManager em, Entity block, out Block blockData, out LotGrid grid)
        {
            grid = null;
            blockData = default;
            if (block == Entity.Null || !em.Exists(block) || !em.HasComponent<Block>(block) || !em.HasBuffer<Cell>(block)) return false;
            blockData = em.GetComponentData<Block>(block);
            if (blockData.m_Size.x < 1 || blockData.m_Size.y < 1) return false;
            var valid = em.HasComponent<ValidArea>(block) ? em.GetComponentData<ValidArea>(block).m_Area : new int4(0, blockData.m_Size.x, 0, blockData.m_Size.y);
            var cells = em.GetBuffer<Cell>(block, true);
            grid = new LotGrid(blockData.m_Size.x, blockData.m_Size.y);
            for (var y = 0; y < blockData.m_Size.y; y++)
                for (var x = 0; x < blockData.m_Size.x; x++)
                {
                    var i = y * blockData.m_Size.x + x;
                    if (i >= cells.Length) continue;
                    var c = cells[i];
                    var inValid = x >= valid.x && x < valid.y && y >= valid.z && y < valid.w;
                    grid[x, y] = new LotCellInfo
                    {
                        Usable = inValid && (c.m_State & (CellFlags.Visible | CellFlags.Shared)) == CellFlags.Visible,
                        Zone = c.m_Zone.m_Index,
                        Occupied = (c.m_State & CellFlags.Occupied) != 0,
                        MaxHeight = c.m_Height,
                    };
                }
            return true;
        }

        /// <summary>Evaluates a span of the block for the zone of its anchor cell (the cell under the cursor).</summary>
        public static PickedLot Pick(EntityManager em, Entity block, int anchorX, int x0, int width)
        {
            if (!TryReadGrid(em, block, out var b, out var grid)) return null;
            var lot = new PickedLot { Block = block, Grid = grid };
            var zone = grid[anchorX, 0].Usable ? grid[anchorX, 0].Zone : 0;
            lot.Zone = FindZone(em, zone);
            // First pass for the depth, then look for buildings on exactly that area.
            var probe = LotPicker.Evaluate(grid, x0, width, zone, true);
            if (probe.AvailableDepth > 0)
                FindBuildings(em, b, x0, width, probe.AvailableDepth, lot.Growables, out lot.Others);
            lot.Selection = LotPicker.Evaluate(grid, x0, width, zone, lot.Others == 0);
            // Occupied cells with no building found (e.g. a prop or a building we failed to see): refuse rather than overlap.
            if (lot.Selection.Status == LotStatus.Replace && lot.Growables.Count == 0) lot.Selection.Status = LotStatus.Occupied;
            // A zone we don't build for (e.g. low-rent housing) can't host a design.
            if (lot.Selection.CanBuild && lot.Zone == null) lot.Selection.Status = LotStatus.NotZoned;
            return lot;
        }

        /// <summary>Site lot for building without zoning: x0..x0+width-1, rows 0..depth-1, any usable cells
        /// whatever their zone (the build zones them). Zone = the zone all those cells already share, if any.</summary>
        public static PickedLot PickSite(EntityManager em, Entity block, int x0, int width, int depth)
        {
            if (!TryReadGrid(em, block, out var b, out var grid)) return null;
            var lot = new PickedLot { Block = block, Grid = grid };
            depth = LotPicker.ClampDepth(depth);
            var probe = LotPicker.EvaluateSite(grid, x0, width, depth, true);
            if (probe.CanBuild) FindBuildings(em, b, x0, width, depth, lot.Growables, out lot.Others);
            lot.Selection = LotPicker.EvaluateSite(grid, x0, width, depth, lot.Others == 0);
            // Occupied cells with no building found (a prop, or a building we failed to see): refuse rather than overlap.
            if (lot.Selection.Status == LotStatus.Replace && lot.Growables.Count == 0) lot.Selection.Status = LotStatus.Occupied;
            // A non-growable building stands on the lot even though its cells aren't flagged: refuse.
            if (lot.Selection.CanBuild && lot.Others > 0) lot.Selection.Status = LotStatus.Occupied;
            lot.Zone = FindZone(em, lot.Selection.Zone);
            return lot;
        }

        /// <summary>Name of the city's theme prefab ("" when unknown), to give an unzoned lot the zone variant of the
        /// city's theme.</summary>
        public static string Describe(PickedLot l) => l == null ? "none"
            : $"block {l.Block.Index}:{l.Block.Version} {l.Selection} zone '{l.Zone?.Name ?? "-"}' growables {l.Growables.Count} others {l.Others}";

        public static string CityTheme(World world, PrefabSystem ps)
        {
            try
            {
                var city = world.GetExistingSystemManaged<Game.City.CityConfigurationSystem>();
                var theme = city != null ? city.defaultTheme : Entity.Null;
                return theme != Entity.Null ? ps.GetPrefabName(theme) ?? "" : "";
            }
            catch { return ""; }
        }

        /// <summary>ZoneInfo whose zone prefab currently has this ZoneType index (ECS data is initialised by now).</summary>
        public static ZoneInfo FindZone(EntityManager em, int zoneIndex)
        {
            if (zoneIndex == 0) return null;
            foreach (var z in ZoneCatalog.Snapshot)
            {
                if (z.Kind == null || z.Entity == Entity.Null || !em.Exists(z.Entity) || !em.HasComponent<ZoneData>(z.Entity)) continue;
                if (em.GetComponentData<ZoneData>(z.Entity).m_ZoneType.m_Index == zoneIndex) return z;
            }
            return null;
        }

        /// <summary>Buildings whose lot overlaps cells [x0, x0+w) x [0, d) of the block (cell-centre tests; both
        /// grids are 8 m).</summary>
        public static void FindBuildings(EntityManager em, Block block, int x0, int w, int d, List<Entity> growables, out int others)
        {
            others = 0;
            var centers = new List<float2>();
            for (var x = x0; x < x0 + w; x++)
                for (var y = 0; y < d; y++)
                    centers.Add(ZoneUtils.GetCellPosition(block, new int2(x, y)).xz);
            var lotCenter = ZoneUtils.GetPosition(block, new int2(x0, 0), new int2(x0 + w, d)).xz;
            var reach = math.length(new float2(w, d)) * 4f + 6f * 8f; // our lot's half-diagonal + the largest building's
            var desc = new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Transform>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Owner>() },
            };
            using (var q = em.CreateEntityQuery(desc))
            using (var ents = q.ToEntityArray(Allocator.Temp))
            using (var ts = q.ToComponentDataArray<Transform>(Allocator.Temp))
            using (var refs = q.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            {
                for (var i = 0; i < ents.Length; i++)
                {
                    var t = ts[i];
                    if (math.distance(t.m_Position.xz, lotCenter) > reach) continue;
                    var prefab = refs[i].m_Prefab;
                    var lotSize = em.HasComponent<BuildingData>(prefab) ? em.GetComponentData<BuildingData>(prefab).m_LotSize : new int2(1, 1);
                    var fwd = math.rotate(t.m_Rotation, new float3(0, 0, 1)).xz;
                    var right = math.rotate(t.m_Rotation, new float3(1, 0, 0)).xz;
                    var half = (float2)lotSize * 4f - 0.5f;
                    var hit = false;
                    foreach (var c in centers)
                    {
                        var v = c - t.m_Position.xz;
                        if (math.abs(math.dot(v, right)) < half.x && math.abs(math.dot(v, fwd)) < half.y) { hit = true; break; }
                    }
                    if (!hit) continue;
                    if (LotSpawner.IsReplaceableGrowable(em, ents[i])) growables.Add(ents[i]);
                    else others++;
                }
            }
        }

        /// <summary>One fitting design variant for the lot's zone.</summary>
        public sealed class Candidate
        {
            public BuildingConfig Config;
            public RegisteredDesign Variant;
            public Entity L1;
            public float L1Height;
            public LotFit Fit;
        }

        /// <summary>Library designs registered for the lot's zone, with their fit. Sorted: fitting first, then name.</summary>
        public static List<Candidate> Candidates(EntityManager em, PrefabSystem ps, PickedLot lot, IEnumerable<BuildingConfig> library)
        {
            var list = new List<Candidate>();
            if (lot?.Zone == null) return list;
            PrefabRegistry.EnsureEntityMap(ps);
            foreach (var cfg in library)
            {
                RegisteredDesign variant = null;
                foreach (var d in PrefabRegistry.ForConfig(cfg.Id))
                    if (d.ZoneName == lot.Zone.Name) { variant = d; break; }
                if (variant == null) continue; // not registered for this zone (other zone kind / density)
                var l1 = PrefabRegistry.GetLevelEntity(ps, variant, 1);
                if (l1 == Entity.Null) continue;
                var h = em.HasComponent<ObjectGeometryData>(l1) ? em.GetComponentData<ObjectGeometryData>(l1).m_Size.y : 0f;
                var lotSize = em.HasComponent<BuildingData>(l1) ? em.GetComponentData<BuildingData>(l1).m_LotSize : new int2(variant.LotWidth, variant.LotDepth);
                list.Add(new Candidate
                {
                    Config = cfg, Variant = variant, L1 = l1, L1Height = h,
                    Fit = LotPicker.Fits(lot.Grid, lot.Selection, lotSize.x, lotSize.y, h),
                });
            }
            list.Sort((a, b) =>
            {
                var c = ((int)a.Fit).CompareTo((int)b.Fit);
                return c != 0 ? c : string.Compare(a.Config.Name ?? "", b.Config.Name ?? "", StringComparison.CurrentCultureIgnoreCase);
            });
            return list;
        }

        /// <summary>Our Density for "new design for this lot" from the zone's game density.</summary>
        public static Density DensityFor(ZoneInfo z)
        {
            if (z == null) return Density.Medium;
            switch (z.GameDensity)
            {
                case Game.Prefabs.ZoneDensity.Low: return Density.Low;
                case Game.Prefabs.ZoneDensity.High: return Density.High;
                default: return Density.Medium;
            }
        }
    }
}
