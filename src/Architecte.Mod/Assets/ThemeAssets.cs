using System;
using System.Collections.Generic;
using System.Diagnostics;
using Architecte.Core.Math;
using Architecte.Core.Textures;
using Architecte.Mod.Systems;
using Colossal.IO.AssetDatabase;

namespace Architecte.Mod.Assets
{
    /// <summary>ONE texture set + ONE surface per texture theme, shared by every design drawn with it (VRAM
    /// budget, PLAN.md). Created lazily on first use, main thread only.</summary>
    public static class ThemeAssets
    {
        /// <summary>Must equal GenerationOptions.AtlasTileSize used for meshes (UV padding depends on it).</summary>
        public const int TileSize = 256;

        private static readonly Dictionary<string, SurfaceAsset> s_Surfaces = new Dictionary<string, SurfaceAsset>(StringComparer.Ordinal);
        private static readonly ProceduralTextureThemes s_Themes = new ProceduralTextureThemes();

        public static int Count => s_Surfaces.Count;

        public static SurfaceAsset GetSurface(string themeId)
        {
            if (s_Surfaces.TryGetValue(themeId, out var existing)) return existing;
            var sw = Stopwatch.StartNew();
            var set = s_Themes.Generate(themeId, TileSize);
            var genMs = sw.ElapsedMilliseconds;
            var folder = "Themes/" + themeId;
            var key = "Theme_" + themeId.Replace('-', '_');
            var textures = new Dictionary<string, TextureAsset>
            {
                { "_BaseColorMap", RuntimeAssetFactory.CreateTexture(folder, key + "_BaseColor", set.Albedo, linear: false, compress: true) },
                // Core normal map: plain RGB tangent-space (OpenGL/Unity convention), A = 255, so RGB and
                // DXT5nm-style (x = R*A) unpacking agree.
                { "_NormalMap", RuntimeAssetFactory.CreateTexture(folder, key + "_Normal", set.Normal, linear: true, compress: true) },
                // Mask: R metallic, G AO, B window mask (HDRP reads B as detail mask, harmless without a detail map), A smoothness.
                { "_MaskMap", RuntimeAssetFactory.CreateTexture(folder, key + "_Mask", set.Mask, linear: true, compress: true) },
                // Not in TextureSet yet: game-layer defaults (no colour-variation channel, no emission).
                { "_ControlMask", RuntimeAssetFactory.CreateTexture(folder, key + "_Control", Solid(16, new Rgba32(0, 0, 0, 0)), linear: true) },
                { "_EmissiveColorMap", RuntimeAssetFactory.CreateTexture(folder, key + "_Emissive", Solid(16, new Rgba32(0, 0, 0, 255)), linear: false) },
            };
            var template = ArchitectePrefabSystem.MainTemplate ?? SurfaceTemplate.FromLibrary("Default");
            var surface = RuntimeAssetFactory.CreateSurface(folder, key + "_Main", template, textures);
            s_Surfaces[themeId] = surface;
            Mod.Log.Info($"[Architecte] Theme '{themeId}': atlas {set.Albedo.Width}px generated in {genMs} ms, uploaded+saved in {sw.ElapsedMilliseconds - genMs} ms");
            return surface;
        }

        private static TextureImage Solid(int size, Rgba32 c)
        {
            var img = new TextureImage(size, size);
            img.Fill(c);
            return img;
        }
    }
}
