using System;
using System.Collections.Generic;
using System.Linq;
using Colossal.IO.AssetDatabase;

namespace Architecte.Mod.Assets
{
    /// <summary>ONE shared "Windows"-template surface for the glass of every design (interior mapping, lit at night).
    /// Its textures (_BaseColorMap, _MaskMap, _NormalMap, _InteriorAtlas) are the vanilla window surface's own
    /// non-VT TextureAssets, referenced by id (SurfaceAsset stores texture GUIDs and resolves them through
    /// AssetDatabase.global), so nothing is copied. Keywords stay empty: our meshes carry float normals/tangents,
    /// not the octahedral packing behind vanilla's _TANGENTSPACE_OCTO.
    /// If no vanilla window surface was seen, or creating ours fails, <see cref="GetSurface"/> returns null and
    /// designs draw their glass with the main material (atlas UVs, painted glass), as before.</summary>
    public static class WindowAssets
    {
        public const int WindowsTemplateHash = 2; // material library: hash=2 'Windows' shader BH/SG_WinShader
        /// <summary>Design StyleOptions key: "off" draws that design's glass with the main material.</summary>
        public const string Option = "dev.windows";

        private static SurfaceAsset s_Source;
        private static string s_SourceName = "";
        private static SurfaceAsset s_Surface;
        private static bool s_Failed;

        /// <summary>Remember the first vanilla interior-mapped window surface ("_Win", template 2). Call with every
        /// surface of a vanilla building looked at during template discovery.</summary>
        public static void Consider(SurfaceAsset s, string owner)
        {
            if (s_Source != null || s == null) return;
            try
            {
                var n = s.name ?? "";
                if (n.IndexOf("_Win", StringComparison.Ordinal) < 0) return; // not _Wim/_Wif (milk/frosted)
                s.LoadProperties(true);
                try
                {
                    if (s.materialTemplateHash != WindowsTemplateHash || s.isVTMaterial) return;
                    if (s.textures == null || !s.textures.ContainsKey("_InteriorAtlas")) return;
                    s_Source = s;
                    s_SourceName = $"{owner}[{n}]";
                    Mod.LogVerbose($"[Architecte] Window surface source: {s_SourceName} textures=[{string.Join(",", s.textures.Keys.OrderBy(k => k, StringComparer.Ordinal))}] floats=[{string.Join(", ", (s.floats ?? new Dictionary<string, float>()).Select(kv => kv.Key + "=" + kv.Value))}]");
                }
                finally { s.UnloadProperties(); }
            }
            catch (Exception e) { Mod.Log.Warn(e, $"[Architecte] Window surface probe on {owner} failed"); }
        }

        /// <summary>Our window surface, created on first use; null = use the main material for glass.</summary>
        public static SurfaceAsset GetSurface()
        {
            if (s_Surface != null) return s_Surface;
            if (s_Failed || s_Source == null) return null;
            try
            {
                var template = SurfaceTemplate.FromVanilla(s_Source, s_SourceName);
                var textures = new Dictionary<string, TextureAsset>(StringComparer.Ordinal);
                s_Source.LoadProperties(true);
                try
                {
                    foreach (var kv in s_Source.textures)
                        if (kv.Value != null) textures[kv.Key] = kv.Value;
                }
                finally { s_Source.UnloadProperties(); }
                if (!textures.ContainsKey("_InteriorAtlas")) throw new InvalidOperationException("vanilla window surface has no _InteriorAtlas");
                template.Hash = WindowsTemplateHash;
                s_Surface = RuntimeAssetFactory.CreateSurface("Windows", "Architecte_Windows", template, textures);
                Mod.LogVerbose($"[Architecte] Window surface created from {s_SourceName}: textures=[{string.Join(",", textures.Keys.OrderBy(k => k, StringComparer.Ordinal))}]");
                return s_Surface;
            }
            catch (Exception e)
            {
                s_Failed = true;
                Mod.Log.Warn(e, "[Architecte] Could not create the window surface; glass uses the main material");
                return null;
            }
        }

        public static string Describe() => s_Surface != null ? $"interior-mapped ({s_SourceName})" : s_Failed ? "failed (main material)" : s_Source == null ? "no vanilla source (main material)" : "not created yet";
    }
}
