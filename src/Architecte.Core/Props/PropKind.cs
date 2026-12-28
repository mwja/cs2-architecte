using Architecte.Core.Math;

namespace Architecte.Core.Props
{
    /// <summary>Abstract prop kinds the planner places. The game layer maps each kind to real vanilla prefabs
    /// (PropCatalog). Stored nowhere persistent (props are re-planned from the config on every load), so the
    /// numbering may change, but keep appending anyway.</summary>
    public enum PropKind : byte
    {
        TreeDeciduous = 0,
        TreeConifer = 1,
        Shrub = 2,
        /// <summary>Not planned any more (hedges are lane segments: <see cref="BoundaryPlanner"/>); kept for numbering.</summary>
        Hedge = 3,
        Bench = 4,
        Swing = 5,
        PlaygroundSet = 6,
        Slide = 7,
        PicnicTable = 8,
        StreetLamp = 9,
        Bollard = 10,
        Planter = 11,
        BikeRack = 12,
        TrashBin = 13,
        RoofAC = 14,
        RoofVent = 15,
        RoofAntenna = 16,
        RoofWaterTank = 17,
        Awning = 18,
        ShopSign = 19,
        EntranceLamp = 20,
        Fountain = 21,
    }

    /// <summary>What a placement stands on. Ground props follow the terrain (game: parent mesh -1); roof and
    /// facade props are fixed to the building mesh at <see cref="PropPlacement.Position"/>.Y (parent mesh 0).</summary>
    public enum PropAnchor : byte
    {
        Ground = 0,
        Roof = 1,
        Facade = 2,
    }

    /// <summary>One planned prop, in core lot space (metres, X along the frontage, Z from the street at z = 0,
    /// Y up; see <see cref="Layout.LotLayout"/>).</summary>
    public readonly struct PropPlacement
    {
        public readonly PropKind Kind;
        public readonly PropAnchor Anchor;
        /// <summary>Ground: y = 0. Roof: the roof level. Facade: mounting height on the wall.</summary>
        public readonly Vec3 Position;
        /// <summary>Direction the prop's front faces, as a yaw in degrees about +Y: facing = (sin yaw, 0, cos yaw)
        /// in lot space (0 = +Z = away from the street, 180 = towards the street).</summary>
        public readonly float Yaw;
        /// <summary>Lowest building level (1..5) that shows this prop.</summary>
        public readonly int MinLevel;
        /// <summary>Picks one of the kind's vanilla prefabs (game: candidates[Variant % count]).</summary>
        public readonly byte Variant;
        /// <summary>Trees: growth age 0..1 (game ObjectSubObjectInfo.m_Age; 0.25-0.6 = adult). 0 for other kinds.</summary>
        public readonly float Age;

        public PropPlacement(PropKind kind, PropAnchor anchor, Vec3 position, float yaw, int minLevel, byte variant, float age = 0f)
        {
            Kind = kind; Anchor = anchor; Position = position; Yaw = yaw; MinLevel = minLevel; Variant = variant; Age = age;
        }

        public float Radius => PropKinds.Radius(Kind);

        public override string ToString() => $"{Kind}@{Anchor} {Position} yaw {Yaw:0} L{MinLevel} v{Variant}";
    }

    /// <summary>Per-kind sizes and classes used by the planner (and by the game layer to reject vanilla
    /// candidates that are much bigger than planned).</summary>
    public static class PropKinds
    {
        public const int Count = 22;

        /// <summary>Planning radius, metres: the clear circle the prop needs (crown radius for trees).</summary>
        public static float Radius(PropKind k)
        {
            switch (k)
            {
                case PropKind.TreeDeciduous: return 2.5f;
                case PropKind.TreeConifer: return 2.0f;
                case PropKind.Shrub: return 0.8f;
                case PropKind.Hedge: return 1.0f;
                case PropKind.Bench: return 1.0f;
                case PropKind.Swing: return 2.5f;
                case PropKind.PlaygroundSet: return 3.0f;
                case PropKind.Slide: return 2.0f;
                case PropKind.PicnicTable: return 1.5f;
                case PropKind.StreetLamp: return 0.4f;
                case PropKind.Bollard: return 0.3f;
                case PropKind.Planter: return 0.7f;
                case PropKind.BikeRack: return 1.0f;
                case PropKind.TrashBin: return 0.4f;
                case PropKind.RoofAC: return 1.1f;
                case PropKind.RoofVent: return 0.6f;
                case PropKind.RoofAntenna: return 0.6f;
                case PropKind.RoofWaterTank: return 1.6f;
                case PropKind.Awning: return 1.8f;
                case PropKind.ShopSign: return 0.6f;
                case PropKind.EntranceLamp: return 0.3f;
                case PropKind.Fountain: return 2.5f;
                default: return 1f;
            }
        }

        /// <summary>Largest horizontal extent (metres) a vanilla prefab may have to stand in for this kind.
        /// Trees: no limit (crowns are allowed to spread).</summary>
        public static float MaxExtent(PropKind k) => IsTree(k) ? float.MaxValue : System.Math.Max(1.2f, Radius(k) * 2.6f);

        public static bool IsTree(PropKind k) => k == PropKind.TreeDeciduous || k == PropKind.TreeConifer;

        /// <summary>Tall props: kept clear of every volume (also upper floors and canopies overhanging the ground).</summary>
        public static bool IsTall(PropKind k) => IsTree(k) || k == PropKind.StreetLamp || k == PropKind.Swing || k == PropKind.PlaygroundSet;

        /// <summary>Radius used against non-tree neighbours: a tree's trunk, not its crown.</summary>
        public static float TrunkRadius(PropKind k) => IsTree(k) ? 0.8f : Radius(k);

        public static bool IsRoof(PropKind k) => k == PropKind.RoofAC || k == PropKind.RoofVent || k == PropKind.RoofAntenna || k == PropKind.RoofWaterTank;
        public static bool IsFacade(PropKind k) => k == PropKind.Awning || k == PropKind.ShopSign || k == PropKind.EntranceLamp;
    }
}
