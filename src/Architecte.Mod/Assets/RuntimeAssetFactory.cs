using System;
using System.Collections.Generic;
using System.Linq;
using MeshData = Architecte.Core.Geometry.MeshData;
using Architecte.Core.Textures;
using Colossal.IO.AssetDatabase;
using Colossal.Mathematics;
using Game.Prefabs;
using Unity.Mathematics;
using UnityEngine;
using Hash128 = Colossal.Hash128;

namespace Architecte.Mod.Assets
{
    /// <summary>Creates persisted (Save()d) Geometry/Texture/Surface assets in the private database and the
    /// RenderPrefabs that point at them. Every asset gets a deterministic GUID from its path, so regenerating
    /// the same key overwrites instead of accumulating. Main thread only.</summary>
    public static class RuntimeAssetFactory
    {
        private const string kRoot = "Architecte";

        private static Hash128 Guid(string folder, string name, string ext) => Hash128.CreateGuid($"{kRoot}/{folder}/{name}{ext}");

        /// <summary>Texture -> TextureAsset (+Save). The source Texture2D is destroyed afterwards; the game
        /// reloads the asset from disk on demand.</summary>
        public static TextureAsset CreateTexture(string folder, string name, TextureImage image, bool linear, bool compress = false)
        {
            var db = ArchitecteDatabase.Get();
            var tex = UnityConverters.ToTexture(image, name, linear);
            if (compress)
            {
                // BC3/DXT5: 4x smaller on disk and in VRAM. Falls back to RGBA32 if the runtime can't compress.
                try { tex.Compress(highQuality: false); }
                catch (Exception e) { Mod.Log.Warn($"[Architecte] Texture {name}: Compress failed ({e.Message}); keeping RGBA32"); }
            }
            var asset = db.AddAsset<TextureAsset, Texture>(AssetDataPath.Create($"{kRoot}/{folder}", name), tex, Guid(folder, name, ".Texture"));
            asset.Save(0, force: true);
            Mod.LogVerbose($"[Architecte] Texture {folder}/{name}: {image.Width}x{image.Height} format={asset.format} mips={asset.mipsCount}");
            // Drops our refcounts: frees the CPU copy and destroys tex (TextureAsset.Unload).
            asset.Unload();
            return asset;
        }

        /// <summary>Non-VT SurfaceAsset on the given template (+Save, textures must already be saved).</summary>
        public static SurfaceAsset CreateSurface(string folder, string name, SurfaceTemplate template, IDictionary<string, TextureAsset> textures)
        {
            var db = ArchitecteDatabase.Get();
            var s = db.AddAsset<SurfaceAsset>(AssetDataPath.Create($"{kRoot}/{folder}", name), Guid(folder, name, ".Surface"));
            s.SetMaterialHash(template.Hash);
            s.UpdateFloats(template.Floats);
            s.UpdateInts(new Dictionary<string, int>());
            s.UpdateVectors(template.Vectors);
            s.UpdateColors(template.Colors);
            s.UpdateTextures(textures);
            s.UpdateKeywords(Array.Empty<string>()); // float32 normals/tangents: NO _TANGENTSPACE_OCTO

            var desc = AssetDatabase.global.resources.materialLibrary.GetMaterialDescription(template.Hash);
            if (desc != null && desc.m_Stacks != null)
            {
                s.Save(0, force: true, saveTextures: false, vt: false);
            }
            else
            {
                // SurfaceAsset.Save dereferences m_Stacks unconditionally; templates without VT stacks (e.g.
                // "Windows") would throw there. SaveData writes the identical non-VT payload.
                Mod.LogVerbose($"[Architecte] Surface {name}: template {template.Hash} has no VT stacks, using SaveData");
                s.SaveData(force: true);
            }
            return s;
        }

        /// <summary>MeshData (core lot space) -> Mesh (game building space) -> GeometryAsset (+Save) -> RenderPrefab
        /// with correct bounds/counts/surface area. lods (optional, nearest first) become extra RenderPrefabs
        /// chained through LodProperties.m_LodMeshes. Not added to the PrefabSystem here.</summary>
        /// <remarks>interiorWindows: surfaces[MeshData.WindowSubMesh] is a "Windows"-template surface, so the glass
        /// gets the interior-mapping vertex data (see <see cref="UnityConverters.ToMeshes"/>). Without lodSurfaces the
        /// LODs take the first surfaces (as many as each LOD has submeshes; LODs carry no glass).</remarks>
        public static RenderPrefab CreateRenderPrefab(string folder, string name, MeshData lod0, BuildingSpace space,
            IReadOnlyList<SurfaceAsset> surfaces, IReadOnlyList<MeshData> lods = null, IReadOnlyList<SurfaceAsset> lodSurfaces = null,
            bool interiorWindows = false)
        {
            var render = CreateSingle(folder, name, lod0, space, surfaces, interiorWindows);
            if (lods != null && lods.Count > 0)
            {
                var chain = new List<RenderPrefab>();
                for (var i = 0; i < lods.Count; i++)
                    chain.Add(CreateSingle(folder, $"{name}_LOD{i + 1}", lods[i], space, lodSurfaces ?? Take(surfaces, Math.Max(1, lods[i].SubMeshes.Count)), false));
                var lp = render.AddComponent<LodProperties>();
                lp.m_Bias = 0f;
                lp.m_ShadowBias = 0f;
                lp.m_LodMeshes = chain.ToArray();
            }
            return render;
        }

        private static IReadOnlyList<SurfaceAsset> Take(IReadOnlyList<SurfaceAsset> s, int n)
        {
            if (s.Count <= n) return s;
            var a = new SurfaceAsset[n];
            for (var i = 0; i < n; i++) a[i] = s[i];
            return a;
        }

        private static RenderPrefab CreateSingle(string folder, string name, MeshData data, BuildingSpace space, IReadOnlyList<SurfaceAsset> surfaces, bool interiorWindows)
        {
            var db = ArchitecteDatabase.Get();
            var meshes = UnityConverters.ToMeshes(data, space, name, interiorWindows, out var area);
            var subMeshes = meshes.Sum(m => m.subMeshCount);
            if (subMeshes != surfaces.Count)
                throw new InvalidOperationException($"{name}: {subMeshes} submeshes in {meshes.Length} meshes but {surfaces.Count} surfaces");

            var geo = db.AddAsset<GeometryAsset>(AssetDataPath.Create($"{kRoot}/{folder}", name), Guid(folder, name, ".Geometry"));
            geo.SetData(meshes);
            geo.Save(force: true);

            int vertexCount = 0, indexCount = 0;
            for (var i = 0; i < meshes.Length; i++) { vertexCount += geo.GetVertexCount(i); indexCount += geo.GetIndicesCount(i); }
            // RenderPrefab.meshCount is the number of material slots (BatchMeshSystem sizes per-submesh arrays with it).
            var meshCount = subMeshes;
            var b = meshes[0].bounds;
            for (var i = 1; i < meshes.Length; i++) b.Encapsulate(meshes[i].bounds);

            var render = ScriptableObject.CreateInstance<RenderPrefab>();
            render.name = name + " Mesh";
            render.geometryAsset = geo;
            render.surfaceAssets = surfaces;
            render.bounds = new Bounds3(new float3(b.min.x, b.min.y, b.min.z), new float3(b.max.x, b.max.y, b.max.z));
            render.surfaceArea = (float)area;
            render.vertexCount = vertexCount;
            render.indexCount = indexCount;
            render.meshCount = meshCount;
            render.isImpostor = false;
            render.manualVTRequired = false;

            // Free the CPU copy and our readable Mesh; the game streams the file back (GeometryAsset.Unload
            // destroys m_Instances = our mesh).
            geo.Unload();

            Mod.LogVerbose($"[Architecte] Render {render.name}: meshes={meshes.Length} verts={vertexCount} idx={indexCount} submeshes={meshCount} area={area:0.0}m2 bounds=({b.min.x:0.0},{b.min.y:0.0},{b.min.z:0.0})..({b.max.x:0.0},{b.max.y:0.0},{b.max.z:0.0})");
            return render;
        }
    }

    /// <summary>Material template + default property values for our surfaces (read at runtime from a vanilla
    /// growable's main surface; fallback: the material library's "Default").</summary>
    public sealed class SurfaceTemplate
    {
        public int Hash;
        public string TemplateName = "";
        public string Source = "";
        public Dictionary<string, float> Floats = new Dictionary<string, float>();
        public Dictionary<string, Vector4> Vectors = new Dictionary<string, Vector4>();
        public Dictionary<string, Color> Colors = new Dictionary<string, Color>();
        public List<string> VanillaTextureNames = new List<string>();
        public List<string> VanillaKeywords = new List<string>();

        public override string ToString() => $"hash={Hash} name='{TemplateName}' source={Source} floats={Floats.Count} vectors={Vectors.Count} colors={Colors.Count} vanillaTextures=[{string.Join(",", VanillaTextureNames)}] vanillaKeywords=[{string.Join(",", VanillaKeywords)}]";

        /// <summary>Copy a vanilla surface's template and scalar defaults (not its textures or keywords: vanilla
        /// textures are VT and keywords include _TANGENTSPACE_OCTO which our float normals must not use).</summary>
        public static SurfaceTemplate FromVanilla(SurfaceAsset s, string source)
        {
            s.LoadProperties(true);
            try
            {
                var t = new SurfaceTemplate
                {
                    Hash = s.materialTemplateHash,
                    TemplateName = s.GetTemplateMaterial()?.name ?? "?",
                    Source = source,
                };
                if (s.floats != null) foreach (var kv in s.floats) t.Floats[kv.Key] = kv.Value;
                if (s.vectors != null)
                    foreach (var kv in s.vectors)
                        if (kv.Key.IndexOf("VT", StringComparison.Ordinal) < 0 && kv.Key.IndexOf("Stack", StringComparison.OrdinalIgnoreCase) < 0)
                            t.Vectors[kv.Key] = kv.Value;
                if (s.colors != null) foreach (var kv in s.colors) t.Colors[kv.Key] = kv.Value;
                if (s.textures != null) t.VanillaTextureNames.AddRange(s.textures.Keys.OrderBy(k => k, StringComparer.Ordinal));
                if (s.keywords != null) t.VanillaKeywords.AddRange(s.keywords.OrderBy(k => k, StringComparer.Ordinal));
                return t;
            }
            finally
            {
                s.UnloadProperties();
            }
        }

        public static SurfaceTemplate FromLibrary(string templateName)
        {
            var lib = AssetDatabase.global.resources.materialLibrary;
            return new SurfaceTemplate { Hash = lib.GetMaterialHash(templateName), TemplateName = templateName, Source = "materialLibrary" };
        }
    }
}
