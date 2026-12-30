using System.Collections.Generic;
using Architecte.Core.Config;
using Architecte.Core.Textures;

namespace Architecte.Core.Styles
{
    /// <summary>A design's colours for the game's colour variation (see <see cref="ColorVariation"/>), from its
    /// StyleOptions (so share codes and saves carry them):
    /// <list type="bullet">
    /// <item><see cref="VarietyOptionKey"/>: "off" (default), "subtle" or "varied": how much the colours of the
    /// design's buildings vary from one building to the next.</item>
    /// <item><see cref="WallOptionKey"/>, <see cref="TrimOptionKey"/>, <see cref="RoofOptionKey"/>: "#rrggbb", replaces
    /// the theme's default colour of that channel for this design (absent = the theme's colour).</item>
    /// </list>
    /// Absent options keep a design exactly as it looked before colour variation existed.</summary>
    public static class DesignColors
    {
        public const string VarietyOptionKey = "color.variety";
        public const string VarietyOff = "off", VarietySubtle = "subtle", VarietyVaried = "varied";
        public static readonly string[] Varieties = { VarietyOff, VarietySubtle, VarietyVaried };

        public const string WallOptionKey = "color.wall";
        public const string TrimOptionKey = "color.trim";
        public const string RoofOptionKey = "color.roof";
        /// <summary>Option key of each channel, in channel order (0 walls, 1 trim, 2 roof).</summary>
        public static readonly string[] ChannelKeys = { WallOptionKey, TrimOptionKey, RoofOptionKey };

        /// <summary>Developer option: "rgb" paints channel 0 pure red, 1 pure green, 2 pure blue (in-game check of the
        /// control mask semantics).</summary>
        public const string DebugOptionKey = "dev.tint";

        public static readonly TintSet DebugRgb = new TintSet(new TintColor(1f, 0f, 0f), new TintColor(0f, 1f, 0f), new TintColor(0f, 0f, 1f));

        public static ColorVariety VarietyOf(BuildingConfig config)
        {
            if (config.StyleOptions == null || !config.StyleOptions.TryGetValue(VarietyOptionKey, out var v)) return ColorVariety.Off;
            return v == VarietySubtle ? ColorVariety.Subtle : v == VarietyVaried ? ColorVariety.Varied : ColorVariety.Off;
        }

        public static string VarietyId(ColorVariety v) => v == ColorVariety.Subtle ? VarietySubtle : v == ColorVariety.Varied ? VarietyVaried : VarietyOff;

        /// <summary>Sets (or with Off, removes) the variety option.</summary>
        public static void SetVariety(BuildingConfig config, string? variety)
        {
            if (variety == VarietySubtle || variety == VarietyVaried) config.StyleOptions[VarietyOptionKey] = variety!;
            else config.StyleOptions.Remove(VarietyOptionKey);
        }

        /// <summary>The design's own colour for a channel, or null (the theme's colour).</summary>
        public static TintColor? Override(BuildingConfig config, int channel)
        {
            if (config.StyleOptions == null || !config.StyleOptions.TryGetValue(ChannelKeys[channel], out var hex)) return null;
            return TintColor.TryParseHex(hex, out var c) ? c : (TintColor?)null;
        }

        /// <summary>Sets a channel's colour ("#rrggbb"); null, empty or unparsable removes it (theme colour).</summary>
        public static void SetOverride(BuildingConfig config, int channel, string? hex)
        {
            if (TintColor.TryParseHex(hex, out var c)) config.StyleOptions[ChannelKeys[channel]] = c.ToHex();
            else config.StyleOptions.Remove(ChannelKeys[channel]);
        }

        /// <summary>The design's colour set: the theme's defaults with the design's own colours applied.</summary>
        public static TintSet ForDesign(BuildingConfig config, TintSet themeDefaults)
        {
            if (config.StyleOptions != null && config.StyleOptions.TryGetValue(DebugOptionKey, out var dbg) && dbg == "rgb") return DebugRgb;
            var set = themeDefaults;
            for (int ch = 0; ch < TintSet.Channels; ch++)
            {
                var o = Override(config, ch);
                if (o.HasValue) set = set.With(ch, o.Value);
            }
            return set;
        }

        /// <summary>Every variation set the game picks from for this design's buildings (first = the design's colours).</summary>
        public static IReadOnlyList<TintSet> VariationSets(BuildingConfig config, string themeId, TintSet themeDefaults)
        {
            var design = ForDesign(config, themeDefaults);
            if (ReferenceEquals(design, DebugRgb)) return new[] { design };
            return ColorVariation.VariationSets(design, VarietyOf(config), themeId);
        }

        /// <summary>Hue/saturation/value jitter of this design (none for the debug colours).</summary>
        public static (int Hue, int Saturation, int Value) Ranges(BuildingConfig config)
        {
            if (config.StyleOptions != null && config.StyleOptions.TryGetValue(DebugOptionKey, out var dbg) && dbg == "rgb") return (0, 0, 0);
            return ColorVariation.Ranges(VarietyOf(config));
        }
    }
}
