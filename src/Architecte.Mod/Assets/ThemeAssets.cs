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
        /// <summary>Default colour set per surface cache key, for surfaces drawn with the colour mask.</summary>
        private static readonly Dictionary<string, TintSet> s_Tints = new Dictionary<string, TintSet>(StringComparer.Ordinal);

        public static int Count => s_Surfaces.Count;

        /// <summary>Dev/experiment hook: config.StyleOptions["dev.mask"] selects a material variant so different
        /// channel interpretations can be compared side by side in game (see ApplyVariant). Empty = shipping look.</summary>
        public const string VariantOption = "dev.mask";

        /// <summary>True when designs drawn with this variant use the colour mask (neutral albedo + _ControlMask) and
        /// so need ColorProperties: the switch is on (<see cref="ColorMasks.Enabled"/>) and the dev variant has no "nocv".</summary>
        public static bool UsesColorMask(string variant) => ColorMasks.Enabled && !HasToken(variant, "nocv");

        /// <summary>Default colours (walls, trim, roof) of a theme surface that uses the colour mask; null otherwise.
        /// Creates the surface if needed.</summary>
        public static TintSet DefaultTints(string themeId, string variant = "")
        {
            GetSurface(themeId, variant);
            return s_Tints.TryGetValue(CacheKey(themeId, variant ?? ""), out var t) ? t : null;
        }

        private static string CacheKey(string themeId, string variant) => variant.Length == 0 ? themeId : themeId + "#" + variant;
        private static bool HasToken(string variant, string token) => !string.IsNullOrEmpty(variant) && Array.IndexOf(variant.Split('+'), token) >= 0;

        public static SurfaceAsset GetSurface(string themeId, string variant = "")
        {
            variant = variant ?? "";
            var cacheKey = CacheKey(themeId, variant);
            if (s_Surfaces.TryGetValue(cacheKey, out var existing)) return existing;
            var sw = Stopwatch.StartNew();
            var colorMask = UsesColorMask(variant);
            var set = s_Themes.Generate(themeId, TileSize, colorMask);
            if (variant.Length > 0) ApplyVariant(set, variant);
            var tokens = new HashSet<string>(variant.Split('+'), StringComparer.Ordinal);
            // Game shader layout (GameMaterial): mask G is the clear coat, not AO -> 0; matte surfaces less smooth;
            // albedo a little darker. "coat" / "bright" undo these for A/B checks.
            var albedo = tokens.Contains("bright") ? set.Albedo : GameMaterial.ScaledAlbedo(set.Albedo);
            var mask = tokens.Contains("coat") ? set.Mask : GameMaterial.ShaderMask(set.Mask);
            var genMs = sw.ElapsedMilliseconds;
            var folder = "Themes/" + themeId + (variant.Length > 0 ? "_" + variant : "");
            var key = "Theme_" + themeId.Replace('-', '_') + (variant.Length > 0 ? "_" + variant : "");
            var textures = new Dictionary<string, TextureAsset>
            {
                { "_BaseColorMap", RuntimeAssetFactory.CreateTexture(folder, key + "_BaseColor", albedo, linear: false, compress: true) },
                // Core normal map: plain RGB tangent-space (OpenGL/Unity convention), A = 255, so RGB and
                // DXT5nm-style (x = R*A) unpacking agree.
                { "_NormalMap", RuntimeAssetFactory.CreateTexture(folder, key + "_Normal", set.Normal, linear: true, compress: true) },
                // Mask (SG_DefaultShader): R metallic, G clear coat (0), B 0, A smoothness.
                { "_MaskMap", RuntimeAssetFactory.CreateTexture(folder, key + "_Mask", mask, linear: true, compress: true) },
                // Colour variation: R walls, G trim/frames, B roof (A 255; dev variant "ca0" = A 0). Uncompressed: the
                // neutral albedo was computed against exactly these values (Core ColorVariation). Without the colour
                // mask: black (no channel), as in 1.1.0.
                { "_ControlMask", colorMask
                    ? RuntimeAssetFactory.CreateTexture(folder, key + "_Control", tokens.Contains("ca0") ? WithAlpha(set.Control, 0) : set.Control, linear: true)
                    : RuntimeAssetFactory.CreateTexture(folder, key + "_Control", Solid(16, new Rgba32(0, 0, 0, 0)), linear: true) },
                { "_EmissiveColorMap", RuntimeAssetFactory.CreateTexture(folder, key + "_Emissive", Solid(16, new Rgba32(0, 0, 0, 255)), linear: false) },
            };
            var template = WithFloats(ArchitectePrefabSystem.MainTemplate ?? SurfaceTemplate.FromLibrary("Default"), tokens);
            var surface = RuntimeAssetFactory.CreateSurface(folder, key + "_Main", template, textures);
            s_Surfaces[cacheKey] = surface;
            if (colorMask && set.DefaultTints != null) s_Tints[cacheKey] = set.DefaultTints;
            Mod.LogVerbose($"[Architecte] Theme '{cacheKey}': atlas {set.Albedo.Width}px generated in {genMs} ms, uploaded+saved in {sw.ElapsedMilliseconds - genMs} ms"
                + (colorMask ? $"; colour mask {set.Control?.Width}px, default colours {set.DefaultTints}" : "; no colour mask"));
            return surface;
        }

        /// <summary>Copy of the template with our scalar overrides: _CoatStrength 0 (no clear coat on buildings);
        /// variant "coat" keeps the template's; "sm&lt;value&gt;" sets _Smoothness (e.g. sm0.2).</summary>
        private static SurfaceTemplate WithFloats(SurfaceTemplate t, HashSet<string> tokens)
        {
            var c = new SurfaceTemplate
            {
                Hash = t.Hash, TemplateName = t.TemplateName, Source = t.Source,
                Floats = new Dictionary<string, float>(t.Floats), Vectors = t.Vectors, Colors = t.Colors,
                VanillaTextureNames = t.VanillaTextureNames, VanillaKeywords = t.VanillaKeywords,
            };
            if (!tokens.Contains("coat")) c.Floats["_CoatStrength"] = 0f;
            foreach (var tok in tokens)
                if (tok.StartsWith("sm", StringComparison.Ordinal) && float.TryParse(tok.Substring(2), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var sm))
                    c.Floats["_Smoothness"] = sm;
            return c;
        }

        /// <summary>Material experiments. Tokens joined by '+': g0 (mask G=0), b0 (mask B=0), r0 (mask R=0),
        /// s50 (smoothness x0.5), s25, dark (albedo x0.8), darker (albedo x0.65); applied to the core maps before
        /// the game conversion. Conversion/float tokens: coat (old mask with G = AO, template coat strength),
        /// bright (no albedo darkening), sm&lt;value&gt; (_Smoothness float). Colour mask tokens: nocv (this design without
        /// the colour mask: painted albedo, black control, no ColorProperties), ca0 (control mask alpha 0 instead of 255).</summary>
        private static void ApplyVariant(TextureSet set, string variant)
        {
            foreach (var token in variant.Split('+'))
            {
                if (token == "coat" || token == "bright" || token == "nocv" || token == "ca0" || token.StartsWith("sm", StringComparison.Ordinal)) continue;
                switch (token)
                {
                    case "g0": Channel(set.Mask, 1, v => 0); break;
                    case "b0": Channel(set.Mask, 2, v => 0); break;
                    case "r0": Channel(set.Mask, 0, v => 0); break;
                    case "s50": Channel(set.Mask, 3, v => v / 2); break;
                    case "s25": Channel(set.Mask, 3, v => v / 4); break;
                    case "dark": for (var c = 0; c < 3; c++) Channel(set.Albedo, c, v => v * 4 / 5); break;
                    case "darker": for (var c = 0; c < 3; c++) Channel(set.Albedo, c, v => v * 13 / 20); break;
                    default: Mod.Log.Warn($"[Architecte] Unknown material variant token '{token}'"); break;
                }
            }
        }

        private static void Channel(TextureImage img, int channel, Func<int, int> f)
        {
            var px = img.Pixels;
            for (var i = channel; i < px.Length; i += 4) px[i] = (byte)Math.Max(0, Math.Min(255, f(px[i])));
        }

        private static TextureImage WithAlpha(TextureImage src, byte a)
        {
            var o = new TextureImage(src.Width, src.Height);
            Array.Copy(src.Pixels, o.Pixels, src.Pixels.Length);
            for (var i = 3; i < o.Pixels.Length; i += 4) o.Pixels[i] = a;
            return o;
        }

        private static TextureImage Solid(int size, Rgba32 c)
        {
            var img = new TextureImage(size, size);
            img.Fill(c);
            return img;
        }
    }
}
