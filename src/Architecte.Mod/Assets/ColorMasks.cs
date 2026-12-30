using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Styles;
using Architecte.Core.Textures;
using Game.Prefabs;
using Unity.Mathematics;
using UnityEngine;

namespace Architecte.Mod.Assets
{
    /// <summary>The game's colour variation on our buildings (Core: Textures/ColorVariation, Styles/DesignColors).
    /// When <see cref="Enabled"/>: each theme atlas gets a neutral albedo and a real _ControlMask (R walls, G trim and
    /// frames, B roof), and every design RenderPrefab (LODs included) gets a ColorProperties with the design's
    /// variation sets. That gives the buildings MeshColor / CustomMeshColor buffers, so the vanilla "customize colours"
    /// panel and yenyang's Recolor work on them, and lets a design opt into per-building colour variety.
    ///
    /// <para>Single switch: <see cref="DefaultEnabled"/>, overridden at boot by the file
    /// ModsData/Architecte/color-variation.off (or .on). Off = exactly the 1.1.0 behaviour (painted albedo, black
    /// control mask, no ColorProperties).</para>
    ///
    /// <para>Channel bindings keep m_CanBeModifiedByExternal false: in Game.Rendering.MeshColorSystem an "external"
    /// channel takes its colour from the building's renter brand (ColorSourceType.Brand, the default; any building
    /// with renters falls back to the default brand), which would repaint our walls with company colours. Neither the
    /// vanilla panel nor Recolor needs it: both write CustomMeshColor, which ObjectGeometryPrefab adds to every object
    /// whose mesh has ColorProperties (Recolor reads the flag only to find a route-colour channel on vehicles).</para></summary>
    public static class ColorMasks
    {
        /// <summary>Compile-time default of the switch.</summary>
        public const bool DefaultEnabled = true;
        public const string OffFlagFile = "color-variation.off";
        public const string OnFlagFile = "color-variation.on";

        public static bool Enabled { get; private set; } = DefaultEnabled;
        /// <summary>Developer check (autotest.json "colorTest": true): every design gets the pure red / green / blue set.</summary>
        public static bool DebugRgbAll { get; private set; }

        /// <summary>Read the switch once at boot (before any theme or design is registered).</summary>
        public static void Init()
        {
            var source = "default";
            try
            {
                var dir = ArchitecteDatabase.ModsDataPath;
                if (File.Exists(Path.Combine(dir, OffFlagFile))) { Enabled = false; source = OffFlagFile; }
                else if (File.Exists(Path.Combine(dir, OnFlagFile))) { Enabled = true; source = OnFlagFile; }
                else Enabled = DefaultEnabled;
            }
            catch (Exception e) { Enabled = DefaultEnabled; Mod.Log.Warn(e, "[Architecte] Could not read the colour variation switch; using the default"); }
            try { DebugRgbAll = Mod.DevMode && Systems.AutoTest.AutoTestOptions.WantsColorTest(); }
            catch { DebugRgbAll = false; }
            Mod.Log.Info($"[Architecte] Colour variation (control mask + ColorProperties): {(Enabled ? "ON" : "off")} ({source}){(DebugRgbAll ? "; autotest colorTest: every design pure red/green/blue" : "")}");
        }

        /// <summary>Adds the design's ColorProperties to a RenderPrefab and its LOD meshes. Call before AddPrefab.</summary>
        public static void Apply(RenderPrefab render, BuildingConfig cfg, string themeId, TintSet themeDefaults)
        {
            var sets = DebugRgbAll ? new[] { DesignColors.DebugRgb } : DesignColors.VariationSets(cfg, themeId, themeDefaults);
            var ranges = DebugRgbAll ? (0, 0, 0) : DesignColors.Ranges(cfg);
            Add(render, sets, ranges);
            if (render.TryGet<LodProperties>(out var lp) && lp.m_LodMeshes != null)
                foreach (var lod in lp.m_LodMeshes)
                    if (lod is RenderPrefab r) Add(r, sets, ranges);
            Mod.LogVerbose($"[Architecte] ColorProperties on {render.name}: {sets.Count} set(s), ranges {ranges}, first {sets[0]}");
        }

        private static void Add(RenderPrefab render, IReadOnlyList<TintSet> sets, (int Hue, int Saturation, int Value) ranges)
        {
            if (render.Has<ColorProperties>()) return;
            var cp = render.AddComponent<ColorProperties>();
            cp.m_ColorVariations = sets.Select(s => new ColorProperties.VariationSet { m_Colors = new[] { ToColor(s.Wall), ToColor(s.Trim), ToColor(s.Roof) } }).ToList();
            cp.m_ChannelsBinding = new List<ColorProperties.ColorChannelBinding>
            {
                new ColorProperties.ColorChannelBinding { m_ChannelId = 0, m_CanBeModifiedByExternal = false },
                new ColorProperties.ColorChannelBinding { m_ChannelId = 1, m_CanBeModifiedByExternal = false },
                new ColorProperties.ColorChannelBinding { m_ChannelId = 2, m_CanBeModifiedByExternal = false },
            };
            cp.m_VariationGroups = null;
            cp.m_VariationRanges = new int3(ranges.Hue, ranges.Saturation, ranges.Value);
            cp.m_AlphaRanges = int3.zero;
        }

        /// <summary>sRGB colour as authored (the game converts to linear before the shader).</summary>
        public static Color ToColor(TintColor c) => new Color(c.R, c.G, c.B, 1f);
    }
}
