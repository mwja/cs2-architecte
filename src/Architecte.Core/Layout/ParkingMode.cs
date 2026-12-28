using System;
using System.Collections.Generic;
using Architecte.Core.Config;
using Architecte.Core.Generation;

namespace Architecte.Core.Layout
{
    /// <summary>One explicit parking choice per design. Stored in <see cref="BuildingConfig.StyleOptions"/>
    /// ("parking" = "surface" | "underground"); never renumber.</summary>
    public enum ParkingMode : byte
    {
        /// <summary>Surface lots only: Parking / Road cells work as painted, no basement garage.</summary>
        Surface = 0,
        /// <summary>Basement garage only (levels: <see cref="BasementParking.GetSetting"/>, Auto or 1..3). Parking cells
        /// are not allowed: the generator treats them as <see cref="ParkingModes.ReplacementFor"/>.</summary>
        Underground = 1,
    }

    /// <summary>The Surface / Underground parking choice: storage, legacy mapping, defaults and the Parking-cell
    /// conversion. Pure and deterministic.
    /// <para><b>Storage</b>: StyleOptions "parking" = "surface" or "underground" (no format or generator version bump:
    /// style options are free-form). Surface also writes "basementParking" = "off", so an older Architecte reading a
    /// shared design builds the same thing; Underground keeps "basementParking" as the level count (absent = Auto).</para>
    /// <para><b>Legacy designs</b> (no "parking" key) are resolved, not rewritten, by <see cref="LegacyMode"/>:
    /// basementParking "off" -> Surface; the (generated) layout has Parking cells -> Surface (existing copies keep their
    /// surface lots; an old Auto/explicit basement next to them is dropped, the one visible change); explicit "1".."3"
    /// -> Underground with that count; Auto -> Underground (Auto levels) when the old Auto rule would have built a
    /// basement (<see cref="BasementParking.AutoEnabled"/> and a building footprint), else Surface. Because a legacy
    /// design only resolves to Underground when it has no Parking cell, its layout is generated exactly as before.</para></summary>
    public static class ParkingModes
    {
        public const string OptionKey = "parking";
        public const string SurfaceValue = "surface";
        public const string UndergroundValue = "underground";

        public const string IgnoredParkingMessage =
            "Underground parking: Parking cells are not used (built as open space instead). Repaint them or switch parking to Surface.";

        /// <summary>The stored choice, or null for a legacy design without one.</summary>
        public static ParkingMode? GetExplicit(BuildingConfig? config)
        {
            if (config?.StyleOptions == null || !config.StyleOptions.TryGetValue(OptionKey, out var v) || v == null) return null;
            v = v.Trim();
            if (string.Equals(v, UndergroundValue, StringComparison.OrdinalIgnoreCase)) return ParkingMode.Underground;
            if (string.Equals(v, SurfaceValue, StringComparison.OrdinalIgnoreCase)) return ParkingMode.Surface;
            return null; // unknown value: treat as legacy
        }

        /// <summary>The design's mode: the stored choice, else the legacy mapping (generates the layout when the design
        /// uses auto layout or has Empty cells; an ungeneratable config resolves to Surface).</summary>
        public static ParkingMode Resolve(BuildingConfig config)
        {
            var e = GetExplicit(config);
            if (e.HasValue) return e.Value;
            LotLayout layout;
            try { layout = BuildingGenerator.LayoutFor(config); }
            catch (Exception) { return ParkingMode.Surface; }
            return LegacyMode(config, layout);
        }

        /// <summary>Same as <see cref="Resolve(BuildingConfig)"/> with the design's already generated layout.</summary>
        public static ParkingMode Resolve(BuildingConfig config, LotLayout generatedLayout)
            => GetExplicit(config) ?? LegacyMode(config, generatedLayout);

        /// <summary>Mapping for designs saved before the choice existed (see the class remarks).
        /// <paramref name="layout"/> = the layout the old generator produced (Parking cells untouched).</summary>
        public static ParkingMode LegacyMode(BuildingConfig config, LotLayout layout)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));
            if (layout == null) throw new ArgumentNullException(nameof(layout));
            var setting = BasementParking.GetSetting(config);
            if (setting == BasementParking.Off) return ParkingMode.Surface;
            if (layout.Count(CellFunction.Parking) > 0) return ParkingMode.Surface;
            if (setting > 0) return ParkingMode.Underground;
            return BasementParking.AutoEnabled(config) && BasementParking.SpacesPerLevel(layout) > 0 ? ParkingMode.Underground : ParkingMode.Surface;
        }

        /// <summary>Default for a new design: Underground for Medium/High residential, mixed use and office; Surface for
        /// Low density and for commercial and industrial (customers / trucks park on the lot).</summary>
        public static ParkingMode DefaultFor(ZoneKind zone, Density density)
        {
            if (density == Density.Low) return ParkingMode.Surface;
            switch (zone)
            {
                case ZoneKind.Residential:
                case ZoneKind.MixedUse:
                case ZoneKind.Office:
                    return ParkingMode.Underground;
                default:
                    return ParkingMode.Surface;
            }
        }

        /// <summary>Stores the choice. Surface: basementParking "off". Underground: basementParking = <paramref name="levels"/>
        /// (Auto / negative or 0 = no key = Auto, 1..3 explicit). Does not touch the cells (see <see cref="ConvertForUnderground"/>).</summary>
        public static void Set(BuildingConfig config, ParkingMode mode, int levels = BasementParking.Auto)
        {
            if (config == null) return;
            if (config.StyleOptions == null) config.StyleOptions = new Dictionary<string, string>();
            if (mode == ParkingMode.Surface)
            {
                config.StyleOptions[OptionKey] = SurfaceValue;
                BasementParking.SetSetting(config, BasementParking.Off);
            }
            else
            {
                config.StyleOptions[OptionKey] = UndergroundValue;
                BasementParking.SetSetting(config, levels > 0 ? levels : BasementParking.Auto);
            }
        }

        /// <summary>Basement levels setting as the UI shows it: Underground -> Auto (-1) or 1..3; Surface -> Off (0).</summary>
        public static int LevelsSetting(BuildingConfig config, ParkingMode mode)
        {
            if (mode == ParkingMode.Surface) return BasementParking.Off;
            var s = BasementParking.GetSetting(config);
            return s > 0 ? s : BasementParking.Auto;
        }

        /// <summary>What a Parking cell (or a pointless Road cell) becomes without surface parking: front-row cells become
        /// paving (Walkway); behind it the zone's yard: Walkway for commercial and industrial, Garden otherwise. This is
        /// exactly what the v2 auto layout already did with parking it could not serve with a driveway
        /// (AutoLayoutGenerator.BuildSiteRoads step 3), so an old auto-layout design without Parking cells generates the
        /// same layout in Underground as before.</summary>
        public static CellFunction ReplacementFor(ZoneKind zone, int z)
        {
            if (z == 0) return CellFunction.Walkway;
            return zone == ZoneKind.Commercial || zone == ZoneKind.Industrial ? CellFunction.Walkway : CellFunction.Garden;
        }

        /// <summary>Generation-time rule: Parking cells -> <see cref="ReplacementFor"/>; only where <paramref name="only"/>
        /// is null or true. Road cells are left alone (a front Road cell is the garage ramp). Returns cells changed.</summary>
        public static int ReplaceParking(LotLayout layout, ZoneKind zone, bool[]? only = null)
        {
            if (layout == null) throw new ArgumentNullException(nameof(layout));
            var changed = 0;
            for (var z = 0; z < layout.Depth; z++)
                for (var x = 0; x < layout.Width; x++)
                {
                    if (layout[x, z] != CellFunction.Parking) continue;
                    if (only != null && !only[z * layout.Width + x]) continue;
                    layout[x, z] = ReplacementFor(zone, z);
                    changed++;
                }
            return changed;
        }

        /// <summary>Editor rule when switching a draft to Underground (mirrored in the UI's cells.ts): every painted
        /// Parking cell and every Road cell behind the front row -> <see cref="ReplacementFor"/>. Front-row Road cells
        /// stay: they are the driveway / ramp the garage is anchored under. Empty (auto) cells are untouched.
        /// Row-major cells (index = z * width + x). Returns a new array.</summary>
        public static CellFunction[] ConvertForUnderground(IReadOnlyList<CellFunction> cells, int width, ZoneKind zone)
        {
            if (cells == null) throw new ArgumentNullException(nameof(cells));
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            var result = new CellFunction[cells.Count];
            for (var i = 0; i < cells.Count; i++)
            {
                var f = cells[i];
                var z = i / width;
                if (f == CellFunction.Parking || (f == CellFunction.Road && z > 0)) f = ReplacementFor(zone, z);
                result[i] = f;
            }
            return result;
        }

        /// <summary>Painted Parking cells the generator ignores (Underground designs only, e.g. loaded or shared JSON).</summary>
        public static int IgnoredParkingCells(BuildingConfig config)
        {
            if (config?.Cells == null || config.LayoutMode != LayoutMode.Manual || GetExplicit(config) != ParkingMode.Underground) return 0;
            var n = 0;
            foreach (var c in config.Cells) if (c == CellFunction.Parking) n++;
            return n;
        }

        /// <summary>The warning for <see cref="IgnoredParkingCells"/> (null when there is none).</summary>
        public static LayoutIssue? IgnoredParkingIssue(BuildingConfig config)
        {
            if (IgnoredParkingCells(config) == 0) return null;
            var w = config.Width;
            var first = Array.IndexOf(config.Cells!, CellFunction.Parking);
            return new LayoutIssue(LayoutIssueKind.ParkingIgnoredUnderground, LayoutIssueSeverity.Warning, IgnoredParkingMessage, first % w, first / w);
        }
    }
}
