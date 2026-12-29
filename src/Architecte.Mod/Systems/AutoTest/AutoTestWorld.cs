using System;
using System.Collections.Generic;
using System.Linq;
using Architecte.Mod.Prefabs;
using Colossal.Mathematics;
using Game.Buildings;
using Game.Common;
using Game.Objects;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace Architecte.Mod.Systems.AutoTest
{
    /// <summary>One building the test places: our prefab at a level, or the vanilla comparison building.</summary>
    public sealed class Placement
    {
        public string Label;          // e.g. "L3" or "vanilla"
        public string DesignId;       // variant id (row owner)
        public string PrefabName;
        public Entity Prefab;
        public bool Ours;
        public int Level;
        public int LotWidth, LotDepth;
        public float Height;
        public float3 Position;       // Transform position (lot centre, ground)
        public quaternion Rotation = quaternion.identity; // identity = road side +Z (bare-land rows); a block's rotation on a road
        public Entity Block;          // zone block when placed on a road (placeOnRoad), else Null
        public int BlockX0;
        public Entity Building;       // matched after creation
    }

    public sealed class Row
    {
        public string DesignId;
        public string ConfigId;
        public List<Placement> Items = new List<Placement>();
        public float3 Center;
        public float Width, Depth, MaxHeight;
    }

    /// <summary>World-side helpers: choose a site, place buildings (CreationDefinition + ObjectDefinition, the
    /// ZoneSpawnSystem.Spawn pattern with CreationFlags.Permanent and no Construction flag), find them again.</summary>
    public static class AutoTestWorld
    {
        public const float Gap = 14f;

        public static List<RegisteredDesign> SelectDesigns(AutoTestOptions o, out string detail)
        {
            // One variant per design: the first zone variant (stable order by DesignId).
            var all = PrefabRegistry.Growables.OrderBy(d => d.DesignId, StringComparer.Ordinal).ToList();
            var picked = new List<RegisteredDesign>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var wanted = o.Designs != null && o.Designs.Count > 0 ? new HashSet<string>(o.Designs, StringComparer.OrdinalIgnoreCase) : null;
            foreach (var d in all)
            {
                if (wanted != null && !wanted.Contains(d.DesignId) && (d.ConfigId == null || !wanted.Contains(d.ConfigId))) continue;
                var key = wanted != null && wanted.Contains(d.DesignId) ? d.DesignId : (d.ConfigId ?? d.DesignId);
                if (!seen.Add(key)) continue;
                picked.Add(d);
            }
            detail = $"{picked.Count} design(s) of {all.Count} registered variant(s): {string.Join(", ", picked.Select(p => p.DesignId))}";
            return picked;
        }

        public static List<Row> BuildRows(EntityManager em, PrefabSystem ps, List<RegisteredDesign> designs, AutoTestOptions o, out List<string> notes)
        {
            notes = new List<string>();
            var rows = new List<Row>();
            var vanilla = o.VanillaComparison ? CollectVanilla(em, ps) : new List<(Entity e, string name, Entity zone, int2 lot, int level, float height)>();
            if (o.VanillaComparison) notes.Add($"vanilla growable candidates: {vanilla.Count}");
            foreach (var d in designs)
            {
                var row = new Row { DesignId = d.DesignId, ConfigId = d.ConfigId };
                Entity zone = Entity.Null;
                foreach (var level in o.Levels)
                {
                    var p = d.Levels[level - 1];
                    if (p == null) { notes.Add($"{d.DesignId}: no L{level} prefab"); continue; }
                    if (!ps.TryGetEntity(p, out var e)) { notes.Add($"{p.name}: NOT IN PREFAB SYSTEM"); continue; }
                    var pl = MakePlacement(em, e, p.name, "L" + level, d.DesignId, true, level, d.LotWidth, d.LotDepth);
                    if (zone == Entity.Null && em.HasComponent<SpawnableBuildingData>(e)) zone = em.GetComponentData<SpawnableBuildingData>(e).m_ZonePrefab;
                    row.Items.Add(pl);
                }
                if (o.VanillaComparison && row.Items.Count > 0)
                {
                    var best = PickVanilla(vanilla, zone, d.LotWidth, d.LotDepth);
                    if (best.e != Entity.Null)
                        row.Items.Add(MakePlacement(em, best.e, best.name, "vanilla", d.DesignId, false, best.level, best.lot.x, best.lot.y));
                    else notes.Add($"{d.DesignId}: no vanilla growable found for zone entity {zone.Index}");
                }
                if (row.Items.Count == 0) continue;
                if (o.Stills)
                {
                    // Each building alone in its own row: nothing else in its 3/4 frames.
                    foreach (var it in row.Items) rows.Add(MakeRow(d, new List<Placement> { it }));
                    continue;
                }
                row.Width = row.Items.Sum(i => i.LotWidth * 8f) + Gap * (row.Items.Count - 1);
                row.Depth = row.Items.Max(i => i.LotDepth * 8f);
                row.MaxHeight = row.Items.Max(i => i.Height);
                rows.Add(row);
            }
            return rows;
        }

        private static Row MakeRow(RegisteredDesign d, List<Placement> items)
        {
            var row = new Row { DesignId = d.DesignId, ConfigId = d.ConfigId, Items = items };
            row.Width = items.Sum(i => i.LotWidth * 8f) + Gap * (items.Count - 1);
            row.Depth = items.Max(i => i.LotDepth * 8f);
            row.MaxHeight = items.Max(i => i.Height);
            return row;
        }

        private static Placement MakePlacement(EntityManager em, Entity e, string name, string label, string designId, bool ours, int level, int w, int d)
        {
            var pl = new Placement { Label = label, DesignId = designId, PrefabName = name, Prefab = e, Ours = ours, Level = level, LotWidth = w, LotDepth = d, Height = 20f };
            if (em.HasComponent<BuildingData>(e)) { var lot = em.GetComponentData<BuildingData>(e).m_LotSize; pl.LotWidth = lot.x; pl.LotDepth = lot.y; }
            if (em.HasComponent<ObjectGeometryData>(e)) pl.Height = math.max(4f, em.GetComponentData<ObjectGeometryData>(e).m_Size.y);
            return pl;
        }

        private static List<(Entity e, string name, Entity zone, int2 lot, int level, float height)> CollectVanilla(EntityManager em, PrefabSystem ps)
        {
            var list = new List<(Entity, string, Entity, int2, int, float)>();
            PrefabRegistry.EnsureEntityMap(ps);
            using (var q = em.CreateEntityQuery(ComponentType.ReadOnly<SpawnableBuildingData>(), ComponentType.ReadOnly<BuildingData>(), ComponentType.ReadOnly<PrefabData>()))
            using (var ents = q.ToEntityArray(Allocator.Temp))
            {
                foreach (var e in ents)
                {
                    if (PrefabRegistry.TryGetByEntity(e, out _, out _)) continue;
                    if (em.HasComponent<SignatureBuildingData>(e)) continue;
                    if (!em.IsComponentEnabled<PrefabData>(e)) continue; // locked / missing content
                    var name = ps.GetPrefabName(e);
                    if (name == null || name.StartsWith("Architecte", StringComparison.Ordinal)) continue;
                    var s = em.GetComponentData<SpawnableBuildingData>(e);
                    var lot = em.GetComponentData<BuildingData>(e).m_LotSize;
                    var h = em.HasComponent<ObjectGeometryData>(e) ? em.GetComponentData<ObjectGeometryData>(e).m_Size.y : 0f;
                    list.Add((e, name, s.m_ZonePrefab, lot, s.m_Level, h));
                }
            }
            return list;
        }

        private static (Entity e, string name, Entity zone, int2 lot, int level, float height) PickVanilla(
            List<(Entity e, string name, Entity zone, int2 lot, int level, float height)> all, Entity zone, int w, int d)
        {
            (Entity e, string name, Entity zone, int2 lot, int level, float height) best = default;
            var bestScore = int.MaxValue;
            foreach (var c in all)
            {
                if (zone != Entity.Null && c.zone != zone) continue;
                var score = math.abs(c.lot.x - w) * 4 + math.abs(c.lot.y - d) * 2 + math.abs(c.level - 3);
                if (score < bestScore || (score == bestScore && string.CompareOrdinal(c.name, best.name) < 0)) { best = c; bestScore = score; }
            }
            return best;
        }

        /// <summary>Lay rows out in a grid around 'centre'. Every row faces +Z (identity rotation = road side +Z,
        /// see Assets/BuildingSpace.cs). Rows are spaced so that the front camera of one row isn't inside the next.</summary>
        public static float2 LayoutSize(List<Row> rows, out int perLine, out float pitchX, out float pitchZ)
        {
            var n = math.max(1, rows.Count);
            perLine = n <= 4 ? n : (int)math.ceil(math.sqrt(n));
            var maxW = rows.Count > 0 ? rows.Max(r => r.Width) : 64f;
            var maxD = rows.Count > 0 ? rows.Max(r => r.Depth) : 48f;
            pitchX = maxW + 120f;
            pitchZ = maxD + math.max(300f, OverviewZoom(maxW, rows.Count > 0 ? rows.Max(r => r.MaxHeight) : 30f) + 80f);
            var lines = (n + perLine - 1) / perLine;
            return new float2(perLine * pitchX, lines * pitchZ);
        }

        public static float OverviewZoom(float width, float height) => math.clamp(math.max(width * 1.05f, height * 2.2f) + 30f, 80f, 700f);

        public static void Layout(List<Row> rows, float2 centre, ref TerrainHeightData terrain)
        {
            LayoutSize(rows, out var perLine, out var pitchX, out var pitchZ);
            var lines = (rows.Count + perLine - 1) / perLine;
            for (var i = 0; i < rows.Count; i++)
            {
                var col = i % perLine;
                var line = i / perLine;
                var cx = centre.x + (col - (perLine - 1) * 0.5f) * pitchX;
                var cz = centre.y - (line - (lines - 1) * 0.5f) * pitchZ;
                var row = rows[i];
                var x = cx - row.Width * 0.5f;
                foreach (var it in row.Items)
                {
                    var w = it.LotWidth * 8f;
                    // Align lot fronts on one line (z = cz + row.Depth/2): the lot centre sits half its depth behind.
                    var pz = cz + row.Depth * 0.5f - it.LotDepth * 4f;
                    var pos = new float3(x + w * 0.5f, 0f, pz);
                    var front = new float3(pos.x, 0f, pz + it.LotDepth * 4f);
                    pos.y = terrain.isCreated ? TerrainUtils.SampleHeight(ref terrain, front) : 0f;
                    it.Position = pos;
                    x += w + Gap;
                }
                row.Center = new float3(cx, terrain.isCreated ? TerrainUtils.SampleHeight(ref terrain, new float3(cx, 0, cz)) : 0f, cz);
            }
        }

        /// <summary>Spiral search from the map centre for a dry, flat rectangle of the given size with no roads or
        /// buildings and few trees.</summary>
        public static float2 ChooseSite(EntityManager em, TerrainSystem terrainSystem, WaterSystem waterSystem, float2 size, out string detail)
        {
            var hd = terrainSystem.GetHeightData(true);
            if (!hd.isCreated) { detail = "terrain height data not created; using (0,0)"; return float2.zero; }
            var bounds = TerrainUtils.GetBounds(ref hd);
            WaterSurfacesData ws = default;
            var hasWater = false;
            if (waterSystem != null && waterSystem.Loaded)
            {
                ws = waterSystem.GetSurfacesData(out var deps);
                deps.Complete();
                hasWater = ws.depths.isCreated;
            }

            // Obstacles: buildings + net nodes (roads, rails, pipes on the surface), trees (penalty).
            var hard = Positions(em, ComponentType.ReadOnly<Building>());
            hard.AddRange(Positions(em, ComponentType.ReadOnly<Game.Net.Node>(), true));
            var trees = Positions(em, ComponentType.ReadOnly<Tree>());

            var half = size * 0.5f + 40f;
            var best = float2.zero;
            var bestScore = float.MaxValue;
            var bestInfo = "";
            var tested = 0;
            for (var ring = 0; ring <= 12; ring++)
            {
                var r = ring * 220f;
                var steps = ring == 0 ? 1 : ring * 8;
                for (var s = 0; s < steps; s++)
                {
                    var a = steps == 1 ? 0f : s * (2f * math.PI / steps);
                    var c = new float2(math.cos(a), math.sin(a)) * r;
                    if (c.x - half.x < bounds.min.x + 200 || c.x + half.x > bounds.max.x - 200 || c.y - half.y < bounds.min.z + 200 || c.y + half.y > bounds.max.z - 200) continue;
                    tested++;
                    // Cheapest test first: height range (trees/obstacles only add to the score).
                    float hmin = float.MaxValue, hmax = float.MinValue;
                    for (var x = -half.x; x <= half.x; x += 24f)
                        for (var z = -half.y; z <= half.y; z += 24f)
                        {
                            var h = TerrainUtils.SampleHeight(ref hd, new float3(c.x + x, 0f, c.y + z));
                            hmin = math.min(hmin, h); hmax = math.max(hmax, h);
                        }
                    var range = hmax - hmin;
                    var baseScore = range + r * 0.001f;
                    if (baseScore >= bestScore) continue;
                    var wet = false;
                    if (hasWater)
                        for (var x = -half.x; x <= half.x && !wet; x += 24f)
                            for (var z = -half.y; z <= half.y && !wet; z += 24f)
                                wet = WaterUtils.SampleDepth(ref ws, new float3(c.x + x, 0f, c.y + z)) > 0.05f;
                    if (wet) continue;
                    if (Count(hard, c, half) > 0) continue;
                    var treeCount = Count(trees, c, half);
                    var score = baseScore + treeCount * 0.002f;
                    if (score < bestScore) { bestScore = score; best = c; bestInfo = $"centre=({c.x:0},{c.y:0}) heightRange={range:0.0}m trees={treeCount}"; }
                }
                if (bestScore < 3f) break; // flat enough, closest to the centre
            }
            detail = bestScore == float.MaxValue
                ? $"no dry obstacle-free site among {tested} candidates; using (0,0)"
                : $"{bestInfo} (tested {tested} candidates, size {size.x:0}x{size.y:0}m, water data {(hasWater ? "yes" : "no")})";
            return bestScore == float.MaxValue ? float2.zero : best;
        }

        private static List<float2> Positions(EntityManager em, ComponentType type, bool node = false)
        {
            var list = new List<float2>();
            var desc = new EntityQueryDesc
            {
                All = node ? new[] { type } : new[] { type, ComponentType.ReadOnly<Transform>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            };
            using (var q = em.CreateEntityQuery(desc))
            {
                if (node)
                {
                    using (var nodes = q.ToComponentDataArray<Game.Net.Node>(Allocator.Temp))
                        foreach (var n in nodes) list.Add(n.m_Position.xz);
                }
                else
                {
                    using (var ts = q.ToComponentDataArray<Transform>(Allocator.Temp))
                        foreach (var t in ts) list.Add(t.m_Position.xz);
                }
            }
            return list;
        }

        private static int Count(List<float2> pts, float2 c, float2 half)
        {
            var n = 0;
            foreach (var p in pts) if (math.abs(p.x - c.x) <= half.x && math.abs(p.y - c.y) <= half.y) n++;
            return n;
        }

        /// <summary>Delete trees inside the layout rectangle so they don't hide the buildings (adds Deleted, the
        /// usual way mods bulldoze plain objects).</summary>
        public static int ClearTrees(EntityManager em, float2 centre, float2 size)
        {
            var half = size * 0.5f + 30f;
            var n = 0;
            var desc = new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Tree>(), ComponentType.ReadOnly<Transform>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Owner>() },
            };
            using (var q = em.CreateEntityQuery(desc))
            using (var ents = q.ToEntityArray(Allocator.Temp))
            using (var ts = q.ToComponentDataArray<Transform>(Allocator.Temp))
            {
                for (var i = 0; i < ents.Length; i++)
                {
                    var p = ts[i].m_Position.xz;
                    if (math.abs(p.x - centre.x) > half.x || math.abs(p.y - centre.y) > half.y) continue;
                    em.AddComponent<Deleted>(ents[i]);
                    n++;
                }
            }
            return n;
        }

        /// <summary>The ZoneSpawnSystem.Spawn pattern: an entity with CreationDefinition + ObjectDefinition + Updated
        /// (+ Deleted so the definition itself is cleaned up), picked up by GenerateObjectsSystem
        /// (Modification1, runs while paused). Permanent and without Construction = a finished building.</summary>
        public static void CreateDefinition(EntityManager em, Placement p, int seed)
            => global::Architecte.Mod.Systems.Placement.LotSpawner.CreateDefinition(em, p.Prefab, p.Position, p.Rotation, seed, construction: false);

        /// <summary>Find each placement's building (same prefab, within 1.5 m) and count buildings by kind.</summary>
        public static string Match(EntityManager em, PrefabSystem ps, List<Row> rows, bool requireSameEntity)
        {
            PrefabRegistry.InvalidateEntityMap();
            PrefabRegistry.EnsureEntityMap(ps);
            var desc = new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Transform>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            };
            int all, ours = 0, badRef = 0, condemned = 0;
            using (var q = em.CreateEntityQuery(desc))
            using (var ents = q.ToEntityArray(Allocator.Temp))
            using (var refs = q.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            using (var ts = q.ToComponentDataArray<Transform>(Allocator.Temp))
            {
                all = ents.Length;
                for (var i = 0; i < ents.Length; i++)
                {
                    var pf = refs[i].m_Prefab;
                    if (!em.Exists(pf) || !em.HasComponent<PrefabData>(pf)) badRef++;
                    if (PrefabRegistry.TryGetByEntity(pf, out _, out _)) ours++;
                    if (em.HasComponent<Condemned>(ents[i])) condemned++;
                }
                foreach (var row in rows)
                    foreach (var p in row.Items)
                    {
                        p.Building = Entity.Null;
                        for (var i = 0; i < ents.Length; i++)
                        {
                            if (math.distance(ts[i].m_Position.xz, p.Position.xz) > 1.5f) continue;
                            if (!ps.TryGetPrefab<PrefabBase>(refs[i], out var prefab) || prefab == null || prefab.name != p.PrefabName) continue;
                            p.Building = ents[i];
                            break;
                        }
                    }
            }
            var placed = rows.Sum(r => r.Items.Count);
            var found = rows.Sum(r => r.Items.Count(p => p.Building != Entity.Null));
            var oursFound = rows.Sum(r => r.Items.Count(p => p.Ours && p.Building != Entity.Null));
            var oursPlaced = rows.Sum(r => r.Items.Count(p => p.Ours));
            return $"matched {found}/{placed} placements (ours {oursFound}/{oursPlaced}); city buildings={all}, referencing Architecte prefabs={ours}, invalid PrefabRef={badRef}, condemned={condemned}";
        }

        /// <summary>Per-prefab render data: sub-mesh count and each mesh's index count / state flags.</summary>
        public static string DescribePrefab(EntityManager em, Placement p)
        {
            var e = p.Prefab;
            var s = $"{p.PrefabName}: entity={e.Index}:{e.Version}";
            if (em.HasComponent<PrefabData>(e)) s += $" prefabIndex={em.GetComponentData<PrefabData>(e).m_Index} enabled={em.IsComponentEnabled<PrefabData>(e)}";
            s += $" lot={p.LotWidth}x{p.LotDepth} height={p.Height:0.0}";
            if (em.HasBuffer<SubMesh>(e))
            {
                var subs = em.GetBuffer<SubMesh>(e, true);
                s += $" subMeshes={subs.Length}";
                for (var i = 0; i < subs.Length && i < 4; i++)
                {
                    var m = subs[i].m_SubMesh;
                    if (em.HasComponent<MeshData>(m))
                    {
                        var md = em.GetComponentData<MeshData>(m);
                        s += $" [mesh{i} idx={md.m_IndexCount} state={md.m_State} lods={(em.HasBuffer<LodMesh>(m) ? em.GetBuffer<LodMesh>(m, true).Length : 0)}]";
                    }
                    else s += $" [mesh{i} NO MeshData]";
                }
            }
            else s += " subMeshes=NONE";
            if (p.Building != Entity.Null) s += $" building={p.Building.Index}:{p.Building.Version}";
            return s;
        }
    }
}
