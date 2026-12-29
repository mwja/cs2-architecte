using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Architecte.Core.Geometry;
using Architecte.Core.Math;
using Architecte.Core.Textures;
using Architecte.Mod.Assets;
using Architecte.Mod.Systems.Plots;
using Colossal.IO.AssetDatabase;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;
using MeshData = Architecte.Core.Geometry.MeshData;

namespace Architecte.Mod.Prefabs
{
    /// <summary>Prefab data of an "Architecte plot" placeholder: its lot size in cells.</summary>
    public struct ArchitectePlotData : IComponentData
    {
        public int2 m_Size;
    }

    /// <summary>Marks a BuildingPrefab as an Architecte plot (docs/PLATTER_PLAN.md, lot-first Platter route): the
    /// prefab gets <see cref="ArchitectePlotData"/>, every placed instance gets the <see cref="ArchitectePlot"/>
    /// component (its draft id; written into the save). Nothing else: no SpawnableBuilding, no BuildingPropertyData,
    /// so no zone, renters, upkeep or random spawning. BuildingInitializeSystem gives every BuildingPrefab
    /// PlacementFlags.RoadSide, so the vanilla object tool snaps it to the road side like any building.</summary>
    public class ArchitectePlotMarker : ComponentBase
    {
        public int m_Width;
        public int m_Depth;

        public override void GetPrefabComponents(HashSet<ComponentType> components)
        {
            components.Add(ComponentType.ReadWrite<ArchitectePlotData>());
        }

        public override void GetArchetypeComponents(HashSet<ComponentType> components)
        {
            components.Add(ComponentType.ReadWrite<ArchitectePlot>());
        }

        public override void Initialize(EntityManager entityManager, Entity entity)
        {
            base.Initialize(entityManager, entity);
            entityManager.SetComponentData(entity, new ArchitectePlotData { m_Size = new int2(m_Width, m_Depth) });
        }
    }

    /// <summary>Creates the plot placeholder BuildingPrefab of a size on first use ("Architecte_Plot_{W}x{D}"), at
    /// most <see cref="MaxWidth"/> x <see cref="MaxDepth"/> = 192 variants. Mesh: a flat packed-earth site plus a
    /// low construction-fence outline with a gate at the road, one tiny shared texture set (64 px), a few dozen
    /// triangles per size. Main thread only.
    ///
    /// Saves reference prefabs by name, and a placed plot whose prefab doesn't exist when the save is read becomes a
    /// placeholder. So every size ever created is remembered in ModsData/Architecte/plot-sizes.txt and created again
    /// at boot (<see cref="RegisterKnown"/>), before any save is loaded.</summary>
    public static class PlotPrefabFactory
    {
        public const int MaxWidth = 16, MaxDepth = 12;
        public const string Prefix = "Architecte_Plot_";
        private const string Folder = "Plot";
        private const float FenceHeight = 1.4f;
        private const float FenceInset = 0.4f;

        private static readonly Dictionary<int2, BuildingPrefab> s_Prefabs = new Dictionary<int2, BuildingPrefab>();
        private static SurfaceAsset[] s_Surfaces;

        public static string SizesFile => Path.Combine(ArchitecteDatabase.ModsDataPath, "plot-sizes.txt");

        public static string PrefabName(int w, int d) => $"{Prefix}{w}x{d}";

        public static bool IsValidSize(int w, int d) => w >= 1 && d >= 1 && w <= MaxWidth && d <= MaxDepth;

        public static int Count => s_Prefabs.Count;

        /// <summary>The plot prefab of that size has been created.</summary>
        public static bool Exists(int w, int d) => s_Prefabs.ContainsKey(new int2(w, d));

        private static readonly List<int2> s_Requests = new List<int2>();

        /// <summary>Sizes requested and not created yet.</summary>
        public static bool AnyRequested => s_Requests.Count > 0;

        /// <summary>The plot prefab of that size, or null while it is being created: the first call queues it and
        /// <see cref="ProcessRequests"/> creates it on the next PrefabSystem update. Prefabs must be added in the
        /// PrefabUpdate phase before PrefabInitializeSystem: one added elsewhere (e.g. from a MainLoop system after
        /// PrefabSystem ran) loses its Created tag at the end of the frame and is never initialised. Poll until the
        /// prefab is returned AND its entity has BuildingData, then ActivatePrefabTool. Null for an invalid size.</summary>
        public static BuildingPrefab Request(int w, int d)
        {
            if (!IsValidSize(w, d)) { Mod.Log.Warn($"[Architecte] Plot {w}x{d}: invalid size (1..{MaxWidth} x 1..{MaxDepth})"); return null; }
            if (s_Prefabs.TryGetValue(new int2(w, d), out var existing)) return existing;
            if (!s_Requests.Contains(new int2(w, d))) s_Requests.Add(new int2(w, d));
            return null;
        }

        /// <summary>ArchitectePrefabSystem (PrefabUpdate, before PrefabInitializeSystem): create the requested sizes.</summary>
        public static void ProcessRequests(PrefabSystem prefabSystem)
        {
            if (s_Requests.Count == 0 || Systems.ArchitectePrefabSystem.MainTemplate == null) return;
            var todo = s_Requests.ToArray();
            s_Requests.Clear();
            foreach (var s in todo)
            {
                try { if (Create(prefabSystem, s.x, s.y) != null) RememberSize(s.x, s.y); }
                catch (Exception e) { Mod.Log.Error(e, $"[Architecte] Plot {s.x}x{s.y}: creating the prefab failed"); }
            }
        }

        /// <summary>Boot: creates every size listed in plot-sizes.txt (saves may contain them).</summary>
        public static void RegisterKnown(PrefabSystem prefabSystem)
        {
            // The shared material (5 tiny textures + 1 surface, ~35 ms) is made here, at boot, so the first size picked
            // in a city doesn't pay for it.
            try { Surfaces(); }
            catch (Exception e) { Mod.Log.Warn(e, "[Architecte] Plot material failed; it is retried with the first plot"); }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var sizes = ReadSizes();
            var made = new List<string>();
            foreach (var s in sizes)
            {
                try { if (Create(prefabSystem, s.x, s.y) != null) made.Add($"{s.x}x{s.y}"); }
                catch (Exception e) { Mod.Log.Error(e, $"[Architecte] Plot {s.x}x{s.y}: creating the prefab failed"); }
            }
            Mod.Log.Info($"[Architecte] Plot prefabs at boot: {made.Count} size(s) in {sw.ElapsedMilliseconds} ms from {SizesFile}: [{string.Join(", ", made)}]");
        }

        /// <summary>Plot size of a prefab entity, or false when it isn't a plot.</summary>
        public static bool TryGetSize(EntityManager em, Entity prefab, out int2 size)
        {
            size = default;
            if (prefab == Entity.Null || !em.HasComponent<ArchitectePlotData>(prefab)) return false;
            size = em.GetComponentData<ArchitectePlotData>(prefab).m_Size;
            return true;
        }

        private static BuildingPrefab Create(PrefabSystem prefabSystem, int w, int d)
        {
            var key = new int2(w, d);
            if (s_Prefabs.TryGetValue(key, out var existing)) return existing;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var surfaces = Surfaces();
            var name = PrefabName(w, d);
            var render = RuntimeAssetFactory.CreateRenderPrefab(Folder, name, BuildMesh(w, d), new BuildingSpace(w, d), surfaces);
            if (!prefabSystem.AddPrefab(render)) throw new InvalidOperationException($"AddPrefab rejected {render.name}");
            var b = UnityEngine.ScriptableObject.CreateInstance<BuildingPrefab>();
            b.name = name;
            b.m_LotWidth = w;
            b.m_LotDepth = d;
            b.m_AccessType = BuildingAccessType.Front;
            b.m_Circular = false;
            b.m_Meshes = new[] { new ObjectMeshInfo { m_Mesh = render, m_Position = float3.zero, m_Rotation = quaternion.identity } };
            var marker = b.AddComponent<ArchitectePlotMarker>();
            marker.m_Width = w;
            marker.m_Depth = d;
            if (!prefabSystem.AddPrefab(b)) throw new InvalidOperationException($"AddPrefab rejected {b.name}");
            s_Prefabs[key] = b;
            PrefabLocale.Set(PrefabLocale.NameKey(name), $"Architecte plot {w}×{d}");
            PrefabLocale.Set(PrefabLocale.DescriptionKey(name), $"A reserved {w}×{d} lot ({w * 8}×{d * 8} m). Design the building for it with Architecte, then build it here.");
            PrefabLocale.Refresh();
            Mod.Log.Info($"[Architecte] Plot prefab '{name}' created ({w * 8}x{d * 8} m) in {sw.Elapsed.TotalMilliseconds:0.0} ms");
            return b;
        }

        // ------------------------------------------------------------------ sizes file

        private static List<int2> ReadSizes()
        {
            var list = new List<int2>();
            try
            {
                if (!File.Exists(SizesFile)) return list;
                foreach (var raw in File.ReadAllLines(SizesFile))
                {
                    var parts = raw.Trim().Split('x');
                    if (parts.Length != 2 || !int.TryParse(parts[0], out var w) || !int.TryParse(parts[1], out var d) || !IsValidSize(w, d)) continue;
                    var s = new int2(w, d);
                    if (!list.Contains(s)) list.Add(s);
                }
            }
            catch (Exception e) { Mod.Log.Warn(e, $"[Architecte] Could not read {SizesFile}"); }
            return list;
        }

        private static void RememberSize(int w, int d)
        {
            try
            {
                var sizes = ReadSizes();
                if (sizes.Contains(new int2(w, d))) return;
                sizes.Add(new int2(w, d));
                Architecte.Mod.Library.SafeFile.WriteAllText(SizesFile, string.Join(System.Environment.NewLine, sizes.OrderBy(s => s.x).ThenBy(s => s.y).Select(s => $"{s.x}x{s.y}")) + System.Environment.NewLine);
            }
            catch (Exception e) { Mod.Log.Warn(e, $"[Architecte] Could not write {SizesFile}; plot {w}x{d} may load as a placeholder after a restart"); }
        }

        // ------------------------------------------------------------------ assets

        // Atlas 64x64: left half packed earth, right half orange/white fence stripes.
        private static readonly AtlasRegion EarthTile = new AtlasRegion(0.02f, 0.02f, 0.48f, 0.98f);
        private static readonly AtlasRegion FenceTile = new AtlasRegion(0.52f, 0.02f, 0.98f, 0.98f);

        private static SurfaceAsset[] Surfaces()
        {
            if (s_Surfaces != null) return s_Surfaces;
            var textures = new Dictionary<string, TextureAsset>
            {
                { "_BaseColorMap", RuntimeAssetFactory.CreateTexture(Folder, "Plot_BaseColor", Albedo(), linear: false) },
                { "_NormalMap", RuntimeAssetFactory.CreateTexture(Folder, "Plot_Normal", Solid(new Rgba32(128, 128, 255, 255)), linear: true) },
                // Matte: the game's mask G is clear coat (see memory notes), A smoothness low.
                { "_MaskMap", RuntimeAssetFactory.CreateTexture(Folder, "Plot_Mask", Solid(new Rgba32(0, 0, 0, 30)), linear: true) },
                { "_ControlMask", RuntimeAssetFactory.CreateTexture(Folder, "Plot_Control", Solid(new Rgba32(0, 0, 0, 0)), linear: true) },
                { "_EmissiveColorMap", RuntimeAssetFactory.CreateTexture(Folder, "Plot_Emissive", Solid(new Rgba32(0, 0, 0, 255)), linear: false) },
            };
            s_Surfaces = new[] { RuntimeAssetFactory.CreateSurface(Folder, "Plot_Main", Systems.ArchitectePrefabSystem.MainTemplate, textures) };
            return s_Surfaces;
        }

        private static TextureImage Solid(Rgba32 c)
        {
            var img = new TextureImage(8, 8);
            img.Fill(c);
            return img;
        }

        private static TextureImage Albedo()
        {
            const int size = 64;
            var img = new TextureImage(size, size);
            for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                {
                    Rgba32 c;
                    if (x < size / 2)
                    {
                        var n = ((x * 7 + y * 13) ^ (x * y)) % 9; // cheap speckle
                        c = new Rgba32((byte)(132 + n), (byte)(112 + n), (byte)(88 + n));
                    }
                    else
                    {
                        // Diagonal stripes + darker top/bottom rails.
                        var rail = y < 4 || y >= size - 4;
                        var stripe = ((x + y) / 6) % 2 == 0;
                        c = rail ? new Rgba32(70, 70, 70) : stripe ? new Rgba32(235, 120, 30) : new Rgba32(240, 240, 235);
                    }
                    img.Set(x, y, c);
                }
            return img;
        }

        /// <summary>Core lot space (x along the road 0..W*8, z = 0 at the road): an earth slab just above the ground
        /// and a fence around it, open on the middle third of the road side.</summary>
        public static MeshData BuildMesh(int w, int d)
        {
            var m = new MeshData();
            float x0 = 0.2f, x1 = w * 8f - 0.2f, z0 = 0.2f, z1 = d * 8f - 0.2f;
            Quad(m, new Vec3(x0, 0.06f, z0), new Vec3(x1 - x0, 0, 0), new Vec3(0, 0, z1 - z0), Vec3.Up, EarthTile);
            float fx0 = FenceInset, fx1 = w * 8f - FenceInset, fz0 = FenceInset, fz1 = d * 8f - FenceInset;
            var gate = Math.Min(8f, (fx1 - fx0) / 3f);
            var gx0 = (fx0 + fx1 - gate) * 0.5f;
            var gx1 = gx0 + gate;
            Fence(m, new Vec3(fx0, 0, fz0), new Vec3(gx0, 0, fz0));
            Fence(m, new Vec3(gx1, 0, fz0), new Vec3(fx1, 0, fz0));
            Fence(m, new Vec3(fx1, 0, fz0), new Vec3(fx1, 0, fz1));
            Fence(m, new Vec3(fx1, 0, fz1), new Vec3(fx0, 0, fz1));
            Fence(m, new Vec3(fx0, 0, fz1), new Vec3(fx0, 0, fz0));
            m.Validate();
            return m;
        }

        /// <summary>A fence panel from a to b, both faces.</summary>
        private static void Fence(MeshData m, Vec3 a, Vec3 b)
        {
            var span = b - a;
            if (span.Length < 0.01f) return;
            var dir = span.Normalized;
            var n = new Vec3(-dir.Z, 0, dir.X);
            var up = new Vec3(0, FenceHeight, 0);
            Quad(m, a, span, up, n, FenceTile);
            Quad(m, a, span, up, new Vec3(-n.X, 0, -n.Z), FenceTile);
        }

        /// <summary>Quad p0, p0+v, p0+u+v, p0+u, front-facing along normal.</summary>
        private static void Quad(MeshData m, Vec3 p0, Vec3 u, Vec3 v, Vec3 normal, AtlasRegion tile)
        {
            var t = u.Normalized;
            var bit = v.Normalized;
            var hand = Vec3.Dot(Vec3.Cross(normal, t), bit) >= 0 ? 1f : -1f;
            var tan = new Vec4(t.X, t.Y, t.Z, hand);
            var white = Rgba32.White;
            var i0 = m.AddVertex(p0, normal, tan, tile.Map(0, 0), white);
            var i1 = m.AddVertex(p0 + v, normal, tan, tile.Map(0, 1), white);
            var i2 = m.AddVertex(p0 + u + v, normal, tan, tile.Map(1, 1), white);
            var i3 = m.AddVertex(p0 + u, normal, tan, tile.Map(1, 0), white);
            var faceNormal = Vec3.Cross(v, u + v);
            if (Vec3.Dot(faceNormal, normal) >= 0) { m.AddTriangle(i0, i1, i2); m.AddTriangle(i0, i2, i3); }
            else { m.AddTriangle(i0, i2, i1); m.AddTriangle(i0, i3, i2); }
        }
    }
}
