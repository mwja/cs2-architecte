#nullable enable
// Plain DTOs exchanged with the TS UI (src/Architecte.Mod/UI/src/domain.ts). Property names are the JSON
// keys: keep both sides in sync. Only int/bool/float/string/arrays/nested DTOs: GenericUIWriter/Reader do not
// handle byte, ulong or enums safely (enums are sent as ints, ulong as a decimal string).
namespace Architecte.Mod.Systems.UI
{
    public sealed class DraftDto
    {
        public int Revision { get; set; }
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public int Width { get; set; }
        public int Depth { get; set; }
        public int Zone { get; set; }
        public int Density { get; set; }
        public string StyleId { get; set; } = "";
        public string Seed { get; set; } = "0";
        /// <summary>Row-major painted cells, 0 = Empty (auto-fill).</summary>
        public int[] Cells { get; set; } = new int[0];
        public int[] GeometryLevels { get; set; } = new int[0];
        /// <summary>True = podium/towers/setbacks (style default); false = purely vertical growth.</summary>
        public bool Stepped { get; set; } = true;
        /// <summary>Colour variant of the style (e.g. brick tone "red"); "" = automatic (picked from the seed). Only
        /// styles with variants (StyleDto.Variants) read it.</summary>
        public string Variant { get; set; } = "";
        /// <summary>Decorated lot sides of party-wall styles (StyleDto.PartyWalls): "" = none (blank party walls),
        /// "left", "right" or "both" (seen from the street). Null = leave the design's choice alone.</summary>
        public string? Sides { get; set; } = "";
        /// <summary>StyleOptions growth=natural: the zone spawner may also pick it. False = place-only (default).</summary>
        public bool GrowNaturally { get; set; }
        /// <summary>Basement level count when ParkingMode is Underground: -1 Auto (default), 1..3 (StyleOptions
        /// basementParking). 0 (Off) is what a Surface design reports.</summary>
        public int BasementParking { get; set; } = -1;
        /// <summary>Core ParkingMode: 0 Surface, 1 Underground (StyleOptions parking; legacy designs report their
        /// mapped mode). -1 = not sent: keep the base config's choice.</summary>
        public int ParkingMode { get; set; } = -1;
        /// <summary>Core BuildingKind: 0 growable, 1 service. -1 = not sent (keep).</summary>
        public int Kind { get; set; } = -1;
        /// <summary>Service designs: core ServiceType id ("police", "fire", "clinic", "power-solar", "power-gas"); "" otherwise.</summary>
        public string ServiceType { get; set; } = "";
        /// <summary>Growables: floors at L1 / L5 (core BuildingConfig.MinFloors/MaxFloors); 0 / 0 = automatic.</summary>
        public int MinFloors { get; set; }
        public int MaxFloors { get; set; }
        /// <summary>Colour variety between the design's buildings (core DesignColors): "off", "subtle", "varied";
        /// "?" = not sent (keep).</summary>
        public string ColorVariety { get; set; } = "?";
        /// <summary>The design's own wall / trim / roof colour "#rrggbb", "" = the style's colour, "?" = not sent (keep).</summary>
        public string WallColor { get; set; } = "?";
        public string TrimColor { get; set; } = "?";
        public string RoofColor { get; set; } = "?";
    }

    /// <summary>One line of a service design's stats (Key = localization suffix "Service.Stat.{Key}").</summary>
    public sealed class ServiceStatDto
    {
        public string Key { get; set; } = "";
        public string Text { get; set; } = "";
    }

    /// <summary>A pickable service type and whether this game has its template.</summary>
    public sealed class ServiceTypeDto
    {
        public string Id { get; set; } = "";
        public string Template { get; set; } = "";
        public bool Available { get; set; }
        /// <summary>Vanilla toolbar category the design (and its shortcut tile) appears in.</summary>
        public string Category { get; set; } = "";
        /// <summary>The type parks ground vehicles in Service bay cells (the UI shows that brush).</summary>
        public bool Vehicles { get; set; }
        /// <summary>Schools: vanilla SchoolLevel 1..4; 0 otherwise.</summary>
        public int EducationLevel { get; set; }
        /// <summary>Most floors the editor offers for the type (core ServiceType.MaxFloors).</summary>
        public int MaxFloors { get; set; }
    }

    public sealed class LevelPreviewDto
    {
        public int Level { get; set; }
        public float HeightMeters { get; set; }
        public int Floors { get; set; }
        public int Households { get; set; }
        public int Jobs { get; set; }
        public int Triangles { get; set; }
        /// <summary>Basement garage spaces at this level.</summary>
        public int BasementParking { get; set; }
        /// <summary>Massing volumes for the schematic drawing (lot metres, z = 0 road side).</summary>
        public MassBoxDto[] Boxes { get; set; } = new MassBoxDto[0];
    }

    public sealed class MassBoxDto
    {
        public float X0 { get; set; }
        public float Z0 { get; set; }
        public float X1 { get; set; }
        public float Z1 { get; set; }
        public float Base { get; set; }
        public float Top { get; set; }
        public int Floors { get; set; }
    }

    public sealed class PreviewDto
    {
        public int Width { get; set; }
        public int Depth { get; set; }
        public int[] Cells { get; set; } = new int[0];
        public LevelPreviewDto[] Levels { get; set; } = new LevelPreviewDto[0];
        public string[] Warnings { get; set; } = new string[0];
        public string Error { get; set; } = "";
        /// <summary>Parking spots from Road + Parking cells (two per parking cell next to a road).</summary>
        public int ParkingSpots { get; set; }
        /// <summary>Of ParkingSpots: spots reached only from the back / a side edge (need a road there in game).</summary>
        public int RearParkingSpots { get; set; }
        /// <summary>Basement levels (setting or Auto), 0 = none.</summary>
        public int BasementLevels { get; set; }
        /// <summary>Service designs: scaled figures of the template (empty for growables).</summary>
        public ServiceStatDto[] ServiceStats { get; set; } = new ServiceStatDto[0];
        /// <summary>Service designs: vanilla template name and the scale ratio applied to it.</summary>
        public string ServiceTemplate { get; set; } = "";
        public float ServiceRatio { get; set; }
        /// <summary>Floors the design gets at L1 / L5 (its range, or the automatic pick) and the editor's maximum.</summary>
        public int FloorsMin { get; set; }
        public int FloorsMax { get; set; }
        public int FloorsCap { get; set; }
    }

    public sealed class DesignSummaryDto
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public int Width { get; set; }
        public int Depth { get; set; }
        public int Zone { get; set; }
        public int Density { get; set; }
        /// <summary>coui:// URL of the card image (L1/L3/L5), "" until the design has been registered once.</summary>
        public string Thumb { get; set; } = "";
        public string StyleId { get; set; } = "";
        /// <summary>Service type id for service designs, "" for growables.</summary>
        public string ServiceType { get; set; } = "";
    }

    public sealed class StyleDto
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        /// <summary>The style has podium/tower/setback massing the "Stepped" toggle can switch off.</summary>
        public bool MassingToggle { get; set; }
        /// <summary>Colour variant ids the editor offers ("" Auto is always first in the UI); empty = none.</summary>
        public string[] Variants { get; set; } = new string[0];
        /// <summary>The style builds blank party walls on the lot sides and offers the "decorate sides" choice.</summary>
        public bool PartyWalls { get; set; }
    }

    public sealed class StatusDto
    {
        public int Seq { get; set; }
        public bool IsError { get; set; }
        /// <summary>Localization key suffix: the UI shows "Architecte.UI.{Key}" (en-US fallback bundled).</summary>
        public string Key { get; set; } = "";
        public string Detail { get; set; } = "";
    }
}
