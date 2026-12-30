using System;
using System.Text;
using Architecte.Core.Textures;

namespace Architecte.Core.Styles
{
    /// <summary>Base facade treatment of a volume.</summary>
    public enum FacadeKind : byte
    {
        Residential = 0, // punched windows, entrance on the front ground floor
        Shop = 1,        // shopfronts + entrance on the front ground floor, windows above
        Office = 2,      // lobby glazing on the ground floor, punched windows / curtain wall above
        Curtain = 3,     // all-glass curtain wall (towers)
        Industrial = 4,  // mostly blank walls with sparse windows
        Plain = 5,       // blank walls
        Mechanical = 6,  // rooftop plant: louvres
    }

    /// <summary>How the alternate bay tile (WallWindowedAlt: balconies / feature windows) is distributed.</summary>
    public enum FacadePattern : byte
    {
        Windowed = 0,    // all WallWindowed
        AltColumns2 = 1, // every 2nd bay
        AltColumns3 = 2, // every 3rd bay
        AltFloors = 3,   // every 2nd storey
        AltEnds = 4,     // first and last bay (corner balconies)
        AltAll = 5,      // all alternate tiles
    }

    /// <summary>Parsed form of <see cref="Massing.MassVolume.Facade"/>. Id grammar:
    /// <c>kind[:pattern][+wrap][+blankparty]</c>, e.g. "shop:altcols2+wrap", "res:altfloors", "curtain", "mech".
    /// Every exterior wall gets windows by default: front, sides, back and courtyard faces (a lot side may face a
    /// side street on a corner, the back a rear street).
    /// +wrap: ground-floor shopfronts on every face, courtyard / inner faces too (default: front and lot-edge faces).
    /// +blankparty: opt-in blank walls on the lot sides / back (old default; "+partywin" is accepted and ignored).
    /// +streetl / +streetr: the left / right face standing near that lot side (within <see cref="SideStreetReach"/>) is a
    /// side-street face of a corner building: ground floor like a lot-edge face (shopfronts and an entrance for shops),
    /// never blank (the "decorate sides" option of street-row styles).</summary>
    public sealed class FacadeSpec
    {
        public FacadeKind Kind { get; set; }
        public FacadePattern Pattern { get; set; }
        public bool Wrap { get; set; }
        public bool BlankParty { get; set; }
        public bool StreetLeft { get; set; }
        public bool StreetRight { get; set; }

        /// <summary>How far from the lot side a face may stand and still count as the side-street face (+streetl/r).</summary>
        public const float SideStreetReach = 1f;

        public FacadeSpec() { }
        public FacadeSpec(FacadeKind kind, FacadePattern pattern = FacadePattern.Windowed, bool wrap = false, bool blankParty = false)
        { Kind = kind; Pattern = pattern; Wrap = wrap; BlankParty = blankParty; }

        private static readonly string[] KindIds = { "res", "shop", "office", "curtain", "ind", "plain", "mech" };
        private static readonly string[] PatternIds = { "win", "altcols2", "altcols3", "altfloors", "altends", "altall" };

        public string ToId()
        {
            var sb = new StringBuilder(KindIds[(int)Kind]);
            if (Pattern != FacadePattern.Windowed) sb.Append(':').Append(PatternIds[(int)Pattern]);
            if (Wrap) sb.Append("+wrap");
            if (BlankParty) sb.Append("+blankparty");
            if (StreetLeft) sb.Append("+streetl");
            if (StreetRight) sb.Append("+streetr");
            return sb.ToString();
        }

        public override string ToString() => ToId();

        /// <summary>Lenient parse: unknown parts fall back to Residential / Windowed.</summary>
        public static FacadeSpec Parse(string? id)
        {
            var spec = new FacadeSpec(FacadeKind.Residential);
            if (string.IsNullOrEmpty(id)) return spec;
            var parts = id!.Split('+');
            var head = parts[0].Split(':');
            var k = Array.IndexOf(KindIds, head[0]);
            if (k >= 0) spec.Kind = (FacadeKind)k;
            if (head.Length > 1)
            {
                var p = Array.IndexOf(PatternIds, head[1]);
                if (p >= 0) spec.Pattern = (FacadePattern)p;
            }
            for (var i = 1; i < parts.Length; i++)
            {
                if (parts[i] == "wrap") spec.Wrap = true;
                else if (parts[i] == "blankparty") spec.BlankParty = true;
                else if (parts[i] == "streetl") spec.StreetLeft = true;
                else if (parts[i] == "streetr") spec.StreetRight = true;
                // "partywin": windows on party walls, the default now
            }
            return spec;
        }

        /// <summary>Main tile of a storey (decides the bay width of that storey).</summary>
        public SurfaceKind StoreyKind(bool streetGround)
        {
            switch (Kind)
            {
                case FacadeKind.Shop: return streetGround ? SurfaceKind.Shopfront : SurfaceKind.WallWindowed;
                case FacadeKind.Office: return streetGround ? SurfaceKind.Shopfront : SurfaceKind.WallWindowed;
                case FacadeKind.Curtain: return SurfaceKind.CurtainWall;
                case FacadeKind.Plain: return SurfaceKind.WallPlain;
                case FacadeKind.Mechanical: return SurfaceKind.Mechanical;
                default: return SurfaceKind.WallWindowed;
            }
        }

        /// <summary>Tile for one bay. groundStorey: storey 0 of a volume standing on the ground.
        /// front: the face looks at the road side (-Z). party: the face lies on a lot side or the lot back (a neighbour,
        /// or a side / rear street when the lot sits on a corner or runs through the block).
        /// Ground floor: entrances in the middle of the front, and for shops / offices also of lot-edge faces;
        /// shopfronts on the front and lot-edge faces (all faces with +wrap); windows elsewhere.</summary>
        public SurfaceKind Tile(int storey, int bay, int bayCount, bool groundStorey, bool front, bool party)
        {
            if (Kind == FacadeKind.Mechanical) return SurfaceKind.Mechanical;
            if (party && BlankParty) return SurfaceKind.WallPlain;
            if (Kind == FacadeKind.Plain) return SurfaceKind.WallPlain;
            var entrance = bay == bayCount / 2;
            if (groundStorey)
            {
                var street = front || party;
                var shopFace = street || Wrap;
                switch (Kind)
                {
                    case FacadeKind.Shop:
                        if (street && entrance) return SurfaceKind.Entrance;
                        return shopFace ? SurfaceKind.Shopfront : SurfaceKind.WallWindowed;
                    case FacadeKind.Office:
                        if (street && entrance) return SurfaceKind.Entrance;
                        return shopFace ? SurfaceKind.Shopfront : SurfaceKind.CurtainWall;
                    case FacadeKind.Curtain:
                        return front && entrance ? SurfaceKind.Entrance : SurfaceKind.CurtainWall;
                    case FacadeKind.Industrial:
                        if (front && entrance) return SurfaceKind.Entrance;
                        return bay % 2 == 0 ? SurfaceKind.WallWindowed : SurfaceKind.WallPlain;
                    default:
                        if (front && entrance) return SurfaceKind.Entrance;
                        break; // residential ground floor: windows (pattern below, no balconies)
                }
                return SurfaceKind.WallWindowed;
            }
            switch (Kind)
            {
                case FacadeKind.Curtain: return SurfaceKind.CurtainWall;
                case FacadeKind.Industrial: return bay % 2 == 0 ? SurfaceKind.WallWindowed : SurfaceKind.WallPlain;
            }
            var alt = Kind == FacadeKind.Office ? SurfaceKind.CurtainWall : SurfaceKind.WallWindowedAlt;
            return IsAlt(storey, bay, bayCount) ? alt : SurfaceKind.WallWindowed;
        }

        private bool IsAlt(int storey, int bay, int n)
        {
            switch (Pattern)
            {
                case FacadePattern.AltColumns2: return bay % 2 == 1;
                case FacadePattern.AltColumns3: return n >= 3 && bay % 3 == 1;
                case FacadePattern.AltFloors: return storey % 2 == 0;
                case FacadePattern.AltEnds: return n >= 3 && (bay == 0 || bay == n - 1);
                case FacadePattern.AltAll: return true;
                default: return false;
            }
        }
    }

    /// <summary>Roof form ids for <see cref="Massing.MassVolume.Roof"/> understood by <see cref="MassingMesher"/>.</summary>
    public static class RoofIds
    {
        public const string Flat = "flat";        // membrane, no parapet
        public const string Parapet = "parapet";  // membrane + parapet wall
        public const string GableX = "gable-x";   // pitched, ridge along X (along the street)
        public const string GableZ = "gable-z";   // pitched, ridge along Z
        public const string Hip = "hip";          // pitched on all four sides
        public const string Terrace = "terrace";  // paved roof terrace with railing
        public const string None = "none";        // nothing: covered by a volume above (exposed parts still get a flat roof)
        /// <summary>One pitched roof over all touching volumes of equal eaves height (union of their footprints, hips on
        /// every free end; MesherOptions.Pitched gives pitch, cap, overhang: a steep pitch with a low cap is a mansard).</summary>
        public const string HipUnion = "hip-u";
        /// <summary>Same as <see cref="HipUnion"/> with gable walls on free wing ends.</summary>
        public const string GableUnion = "gable-u";
    }
}
