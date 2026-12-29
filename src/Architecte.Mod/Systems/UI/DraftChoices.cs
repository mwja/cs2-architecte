using System.Collections.Generic;
using Architecte.Core.Config;
using Architecte.Core.Styles;

namespace Architecte.Mod.Systems.UI
{
    /// <summary>The player's last zone / density / style choices in the panel (growable designs only), so a new plot's
    /// draft starts from them instead of fixed defaults. Session only; until the player chooses anything the defaults
    /// of a new design apply (residential, medium, vanilla). Main thread.</summary>
    public static class DraftChoices
    {
        public static ZoneKind Zone { get; private set; } = ZoneKind.Residential;
        public static Density Density { get; private set; } = Density.Medium;
        public static string StyleId { get; private set; } = "vanilla";
        /// <summary>The style's massing option (stepped / vertical), null = the style default.</summary>
        public static string Massing { get; private set; }
        public static int[] GeometryLevels { get; private set; } = { 1, 3, 5 };
        public static bool Recorded { get; private set; }

        public static void Record(BuildingConfig c)
        {
            if (c == null || c.IsService) return;
            Zone = c.Zone;
            Density = c.Density;
            if (!string.IsNullOrEmpty(c.StyleId)) StyleId = c.StyleId;
            Massing = c.StyleOptions != null && c.StyleOptions.TryGetValue(StyleBase.MassingOptionKey, out var m) ? m : null;
            if (c.GeometryLevels != null && c.GeometryLevels.Length > 0) GeometryLevels = (int[])c.GeometryLevels.Clone();
            Recorded = true;
        }

        /// <summary>Applies the remembered choices to a fresh growable config (zone, density, style, massing, levels,
        /// the zone's default parking).</summary>
        public static void ApplyTo(BuildingConfig c)
        {
            c.Zone = Zone;
            c.Density = Density;
            c.StyleId = StyleId;
            c.StyleOptions = c.StyleOptions ?? new Dictionary<string, string>();
            if (Massing != null) c.StyleOptions[StyleBase.MassingOptionKey] = Massing;
            else c.StyleOptions.Remove(StyleBase.MassingOptionKey);
            c.GeometryLevels = (int[])GeometryLevels.Clone();
            Architecte.Core.Layout.ParkingModes.Set(c, Architecte.Core.Layout.ParkingModes.DefaultFor(c.Zone, c.Density));
        }
    }
}
