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
    /// <c>kind[:pattern][+wrap][+partywin]</c>, e.g. "shop:altcols2+wrap", "res:altfloors", "curtain", "mech".
    /// +wrap: ground-floor shopfronts wrap around onto the side faces (corner emphasis).
    /// +partywin: walls on the lot sides get windows too (default: blank party walls).</summary>
    public sealed class FacadeSpec
    {
        public FacadeKind Kind { get; set; }
        public FacadePattern Pattern { get; set; }
        public bool Wrap { get; set; }
        public bool PartyWindows { get; set; }

        public FacadeSpec() { }
        public FacadeSpec(FacadeKind kind, FacadePattern pattern = FacadePattern.Windowed, bool wrap = false, bool partyWindows = false)
        { Kind = kind; Pattern = pattern; Wrap = wrap; PartyWindows = partyWindows; }

        private static readonly string[] KindIds = { "res", "shop", "office", "curtain", "ind", "plain", "mech" };
        private static readonly string[] PatternIds = { "win", "altcols2", "altcols3", "altfloors", "altends", "altall" };

        public string ToId()
        {
            var sb = new StringBuilder(KindIds[(int)Kind]);
            if (Pattern != FacadePattern.Windowed) sb.Append(':').Append(PatternIds[(int)Pattern]);
            if (Wrap) sb.Append("+wrap");
            if (PartyWindows) sb.Append("+partywin");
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
                else if (parts[i] == "partywin") spec.PartyWindows = true;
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
        /// front: the face looks at the road side (-Z). party: the face lies on a lot side shared with neighbours.</summary>
        public SurfaceKind Tile(int storey, int bay, int bayCount, bool groundStorey, bool front, bool party)
        {
            if (Kind == FacadeKind.Mechanical) return SurfaceKind.Mechanical;
            if (party && !PartyWindows) return SurfaceKind.WallPlain;
            if (Kind == FacadeKind.Plain) return SurfaceKind.WallPlain;
            var entrance = bay == bayCount / 2;
            if (groundStorey)
            {
                var shopFace = front || (Wrap && !party);
                switch (Kind)
                {
                    case FacadeKind.Shop:
                        if (front && entrance) return SurfaceKind.Entrance;
                        return shopFace ? SurfaceKind.Shopfront : SurfaceKind.WallWindowed;
                    case FacadeKind.Office:
                        if (front && entrance) return SurfaceKind.Entrance;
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
    }
}
