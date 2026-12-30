using System;
using System.Collections.Generic;
using System.IO;
using Architecte.Core.Config;
using Architecte.Core.Export;
using Architecte.Core.Generation;
using Architecte.Core.Preview;
using Architecte.Core.Textures;
using Colossal.UI;

namespace Architecte.Mod.Assets
{
    /// <summary>PNG previews of designs, drawn on the CPU by the core renderer and served to the UI at
    /// coui://architecte/thumbs/... (UI host registered in <see cref="RegisterHost"/>).
    ///   {id}.png       L1 / L3 / L5 side by side (library cards)
    ///   {id}_icon.png  top level, square (prefab icon: info panel, asset menus)
    /// Files are tiny (~20-60 KB) and live in ModsData/Architecte/thumbs; nothing is uploaded to the GPU by us.</summary>
    public static class DesignThumbnails
    {
        public const string Host = "architecte";
        public static string Dir => Path.Combine(ArchitecteDatabase.ModsDataPath, "thumbs");

        private static readonly Dictionary<string, TextureImage> s_Albedo = new Dictionary<string, TextureImage>(StringComparer.Ordinal);
        private static readonly ProceduralTextureThemes s_Themes = new ProceduralTextureThemes();
        private static readonly Dictionary<string, int> s_Versions = new Dictionary<string, int>(StringComparer.Ordinal);
        private static bool s_HostAdded;

        public static void RegisterHost()
        {
            if (s_HostAdded) return;
            try
            {
                Directory.CreateDirectory(ArchitecteDatabase.ModsDataPath);
                UIManager.defaultUISystem.AddHostLocation(Host, ArchitecteDatabase.ModsDataPath);
                s_HostAdded = true;
            }
            catch (Exception e) { Mod.Log.Warn($"[Architecte] Could not register UI host for thumbnails: {e.Message}"); }
        }

        /// <summary>URL for the library card; the version query busts Gameface's image cache after a re-render.</summary>
        public static string CardUrl(string id) => File.Exists(Path.Combine(Dir, id + ".png")) ? $"coui://{Host}/thumbs/{id}.png?v={Version(id)}" : "";
        public static string IconUrl(string id) => $"coui://{Host}/thumbs/{id}_icon.png";

        private static int Version(string key) => s_Versions.TryGetValue(key, out var v) ? v : 0;

        /// <summary>Card + icon for a registered design (needs a generation with meshes). Never throws.</summary>
        public static void Write(BuildingConfig cfg, GeneratedBuilding gen)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var albedo = Albedo(gen.TextureThemeId);
                if (ColorMasks.Enabled && HasOwnColours(cfg))
                {
                    // the design's own wall / trim / roof colours on the neutral albedo, as the game shows them
                    var set = ColorSet(gen.TextureThemeId);
                    albedo = ColorVariation.Apply(set.Albedo, set.Control, Architecte.Core.Styles.DesignColors.ForDesign(cfg, set.DefaultTints));
                }
                var levels = new List<int>(gen.Geometries.Keys);
                PngWriter.WriteFile(ThumbnailRenderer.Render(gen, albedo, levels, 132 * Math.Max(1, levels.Count), 160), Path.Combine(Dir, cfg.Id + ".png"));
                PngWriter.WriteFile(ThumbnailRenderer.Render(gen, albedo, new[] { levels[levels.Count - 1] }, 128, 128), Path.Combine(Dir, cfg.Id + "_icon.png"));
                Bump(cfg.Id);
            }
            catch (Exception e) { Mod.Log.Warn($"[Architecte] Thumbnail for '{cfg.Id}' failed: {e.Message}"); }
        }

        public static void Delete(string id)
        {
            try
            {
                File.Delete(Path.Combine(Dir, id + ".png"));
                File.Delete(Path.Combine(Dir, id + "_icon.png"));
            }
            catch { /* best effort */ }
        }

        /// <summary>Bumped whenever a card image is (re)written; the UI republishes the library when it changes.</summary>
        public static int Generation { get; private set; }

        private static void Bump(string key)
        {
            s_Versions[key] = Version(key) + 1;
            Generation++;
        }

        private static readonly Dictionary<string, TextureSet> s_ColorSets = new Dictionary<string, TextureSet>(StringComparer.Ordinal);

        private static bool HasOwnColours(BuildingConfig cfg)
        {
            for (var ch = 0; ch < 3; ch++) if (Architecte.Core.Styles.DesignColors.Override(cfg, ch).HasValue) return true;
            return false;
        }

        /// <summary>Colour-variation form of a theme (neutral albedo + control), only for designs with their own colours.</summary>
        private static TextureSet ColorSet(string themeId)
        {
            if (!s_ColorSets.TryGetValue(themeId, out var s))
            {
                s = s_Themes.Generate(themeId, ThemeAssets.TileSize, true);
                s.LegacyAlbedo = null; s.Normal = null; s.Mask = null; // keep only what the thumbnails need
                s_ColorSets[themeId] = s;
            }
            return s;
        }

        // One CPU copy of each theme's albedo (1024² RGBA = 4 MB) for texturing previews.
        private static TextureImage Albedo(string themeId)
        {
            if (!s_Albedo.TryGetValue(themeId, out var a))
            {
                a = s_Themes.Generate(themeId, ThemeAssets.TileSize).Albedo;
                s_Albedo[themeId] = a;
            }
            return a;
        }
    }
}
