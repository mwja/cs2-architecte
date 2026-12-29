using System.Collections.Generic;
using Architecte.Core.Config;
using Architecte.Core.Geometry;
using Architecte.Core.Layout;
using Architecte.Core.Massing;
using Architecte.Core.Math;
using Architecte.Core.Styles;
using Architecte.Core.Textures;

namespace Architecte.Core.Props
{
    /// <summary>What a boundary segment is drawn with. The game maps each to vanilla fence-type net lanes
    /// (hedge lanes, residential fences, industrial fences) in the building's ObjectSubLanes.</summary>
    public enum BoundaryKind : byte
    {
        Hedge = 0,
        FenceResidential = 1,
        FenceIndustrial = 2,
    }

    /// <summary>A straight hedge / fence run in core lot space (y = 0). Segments sharing a node id meet at that
    /// node (a joined corner or a continuous run); node ids are unique per position and never equal within a
    /// segment.</summary>
    public readonly struct BoundarySegment
    {
        public readonly BoundaryKind Kind;
        public readonly Vec3 Start, End;
        public readonly int StartNode, EndNode;
        public readonly int MinLevel;
        /// <summary>One value per design and kind (every run of a design uses the same model).</summary>
        public readonly byte Variant;

        public BoundarySegment(BoundaryKind kind, Vec3 start, Vec3 end, int startNode, int endNode, int minLevel, byte variant)
        {
            Kind = kind; Start = start; End = end; StartNode = startNode; EndNode = endNode; MinLevel = minLevel; Variant = variant;
        }

        public float Length => (End - Start).Length;
        public override string ToString() => $"{Kind} {Start}->{End} n{StartNode}->{EndNode} L{MinLevel}";
    }

    /// <summary>Hedges and fences along the lot boundary (vanilla growables draw these as fence-type net lanes,
    /// not props). Pure and deterministic.
    /// <list type="bullet">
    /// <item>Residential: hedges (30% of designs: a residential fence) on the lot sides and back of Garden and
    /// Courtyard cells (level 1). Along the street only on Garden cells, from level 2, with a 2.4 m gap in front
    /// of a building entrance. Mixed use: sides and back only.</item>
    /// <item>Industrial: fences on the sides and back of every open cell except road cells (yards, parking,
    /// walkways, gardens), and along the street only on Garden / Empty cells.</item>
    /// <item>Commercial / office: none.</item>
    /// <item>Lines run <see cref="Inset"/> inside the lot edge; runs of neighbouring cells share their joint node,
    /// lot corners join the side and back runs, open ends stop <see cref="EndGap"/> short (clear of walls).
    /// Never on Building or Road cells, so never across a driveway or a parking access.</item>
    /// </list></summary>
    public static class BoundaryPlanner
    {
        public const float Inset = 0.4f;
        public const float EndGap = 0.6f;
        public const float EntranceGap = 2.4f;
        public const int MaxSegments = 64;
        /// <summary>Segment cap on lots larger than the vanilla 8x6 (their perimeter is up to twice as long).</summary>
        public const int MaxSegmentsLarge = 128;

        public static int MaxSegmentsFor(int width, int depth) => LotLayout.IsLarge(width, depth) ? MaxSegmentsLarge : MaxSegments;

        private const ulong SaltBoundary = 0x48454447UL; // "HEDG"

        private enum Side { Left, Right, Front, Back }

        public static List<BoundarySegment> Plan(BuildingConfig cfg, LotLayout layout, IReadOnlyList<BuildingMassing> massingByLevel, IAtlasLayout? atlas = null)
        {
            var result = new List<BoundarySegment>();
            var zone = cfg.Zone;
            if (zone == ZoneKind.Commercial || zone == ZoneKind.Office) return result;
            var rng = new DeterministicRandom(cfg.Seed).Fork(SaltBoundary);
            var industrial = zone == ZoneKind.Industrial;
            var kind = industrial ? BoundaryKind.FenceIndustrial : (rng.Chance(0.3f) ? BoundaryKind.FenceResidential : BoundaryKind.Hedge);
            var variant = (byte)rng.Range(0, 256);

            bool Qualifies(CellFunction f, Side s)
            {
                if (f == CellFunction.Building || f == CellFunction.Road) return false;
                if (industrial) return s != Side.Front || f == CellFunction.Garden || f == CellFunction.Empty;
                if (s == Side.Front) return zone == ZoneKind.Residential && f == CellFunction.Garden;
                return f == CellFunction.Garden || f == CellFunction.Courtyard;
            }
            int LevelOf(Side s) => !industrial && s == Side.Front ? 2 : 1;

            float W = layout.Width * LotLayout.CellSize, D = layout.Depth * LotLayout.CellSize;
            float x0 = Inset, x1 = W - Inset, z0 = Inset, z1 = D - Inset;
            var entrances = Entrances(massingByLevel[4], atlas ?? new StandardAtlasLayout(256));

            var maxSegments = MaxSegmentsFor(layout.Width, layout.Depth);
            var nodes = new Dictionary<long, int>();
            int Node(float x, float z)
            {
                var key = ((long)System.Math.Round(x * 100f) << 32) ^ (long)System.Math.Round(z * 100f);
                if (!nodes.TryGetValue(key, out var id)) { id = nodes.Count; nodes[key] = id; }
                return id;
            }
            void Add(Vec3 a, Vec3 b, int level)
            {
                if (result.Count >= maxSegments || (b - a).Length < 0.5f) return;
                result.Add(new BoundarySegment(kind, a, b, Node(a.X, a.Z), Node(b.X, b.Z), level, variant));
            }

            // Each side: walk its cells in order, building runs of qualifying cells. A run's inner joints are shared
            // nodes; its ends either meet the perpendicular side's run (lot corner) or stop EndGap short.
            foreach (var side in new[] { Side.Left, Side.Back, Side.Right, Side.Front })
            {
                var alongX = side == Side.Front || side == Side.Back;
                var n = alongX ? layout.Width : layout.Depth;
                var fixedCoord = side == Side.Left ? x0 : side == Side.Right ? x1 : side == Side.Front ? z0 : z1;
                var lo = alongX ? x0 : z0; var hi = alongX ? x1 : z1;
                bool Q(int i)
                {
                    if (i < 0 || i >= n) return false;
                    int cx = alongX ? i : (side == Side.Left ? 0 : layout.Width - 1);
                    int cz = alongX ? (side == Side.Front ? 0 : layout.Depth - 1) : i;
                    return Qualifies(layout[cx, cz], side);
                }
                // Does the perpendicular side's run reach this corner? (then the run ends exactly on the corner)
                bool CornerJoined(int i)
                {
                    Side other; int cx, cz;
                    if (alongX) { other = i == 0 ? Side.Left : Side.Right; cx = i == 0 ? 0 : layout.Width - 1; cz = side == Side.Front ? 0 : layout.Depth - 1; }
                    else { other = i == 0 ? Side.Front : Side.Back; cx = side == Side.Left ? 0 : layout.Width - 1; cz = i == 0 ? 0 : layout.Depth - 1; }
                    return Qualifies(layout[cx, cz], other);
                }
                Vec3 P(float t) => alongX ? new Vec3(t, 0f, fixedCoord) : new Vec3(fixedCoord, 0f, t);

                var i0 = 0;
                while (i0 < n)
                {
                    if (!Q(i0)) { i0++; continue; }
                    var i1 = i0;
                    while (Q(i1 + 1)) i1++;
                    // run over cells i0..i1: breakpoints at cell joints
                    var pts = new List<float>();
                    float start = i0 * LotLayout.CellSize, end = (i1 + 1) * LotLayout.CellSize;
                    start = i0 == 0 ? (CornerJoined(0) ? lo : lo + EndGap) : start + EndGap;
                    end = i1 == n - 1 ? (CornerJoined(n - 1) ? hi : hi - EndGap) : end - EndGap;
                    pts.Add(start);
                    for (var j = i0 + 1; j <= i1; j++) pts.Add(j * LotLayout.CellSize);
                    pts.Add(end);
                    // street side: open a gap in front of entrances
                    var gaps = new List<(float a, float b)>();
                    if (side == Side.Front)
                        foreach (var ex in entrances)
                            if (ex > start && ex < end) gaps.Add((ex - EntranceGap * 0.5f, ex + EntranceGap * 0.5f));
                    var level = LevelOf(side);
                    for (var k = 0; k + 1 < pts.Count; k++)
                    {
                        float a = pts[k], b = pts[k + 1];
                        var pieces = Intervals.Subtract(a, b, gaps);
                        foreach (var (pa, pb) in pieces) Add(P(pa), P(pb), level);
                    }
                    i0 = i1 + 1;
                }
            }
            return result;
        }

        /// <summary>X of each front entrance of a ground-floor volume (the same bay maths as the mesher), for
        /// entrances that face the street across the front row.</summary>
        public static List<float> Entrances(BuildingMassing m, IAtlasLayout atlas)
        {
            var list = new List<float>();
            foreach (var v in m.Volumes)
            {
                if (v.BaseY >= 1e-3f || v.Floors < 1 || v.Role == VolumeRole.Canopy || v.Role == VolumeRole.Crown) continue;
                var spec = FacadeSpec.Parse(v.Facade);
                if (spec.Kind == FacadeKind.Plain || spec.Kind == FacadeKind.Mechanical) continue;
                var L = v.Footprint.Width;
                if (L < 3f) continue;
                var n = MeshBuilder.TileCount(L, atlas.TileWorldSize(spec.StoreyKind(true)).X);
                list.Add(v.Footprint.MinX + (n / 2 + 0.5f) * (L / n));
            }
            return list;
        }
    }
}
