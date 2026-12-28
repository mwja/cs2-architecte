using System.Collections.Generic;
using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Geometry;
using Architecte.Core.Layout;
using Architecte.Core.Massing;
using Architecte.Core.Math;

namespace Architecte.Core.Tests.Styles
{
    internal static class StyleTestKit
    {
        public static readonly (int w, int d)[] Sizes = { (1, 1), (2, 2), (3, 4), (4, 6), (6, 4), (8, 6) };
        public static readonly int[] TestLevels = { 1, 3, 5 };
        public static readonly ulong[] Seeds = { 1, 42, 0xC0FFEE };

        /// <summary>Hand-made layout: front walkway/plaza row, building core (L-shaped on deep lots), garden and parking at the back.</summary>
        public static LotLayout MakeLayout(int w, int d)
        {
            var l = new LotLayout(w, d);
            for (var z = 0; z < d; z++)
                for (var x = 0; x < w; x++)
                    l[x, z] = CellFunction.Building;
            if (d >= 3)
                for (var x = 0; x < w; x++) l[x, 0] = w >= 6 && x == 0 ? CellFunction.Plaza : CellFunction.Walkway;
            if (d >= 4)
                for (var x = 0; x < w; x++) l[x, d - 1] = w >= 4 && x >= w / 2 ? CellFunction.Parking : CellFunction.Garden;
            if (d >= 5 && w >= 3) l[w - 1, d - 2] = CellFunction.Courtyard;
            return l;
        }

        public static BuildingConfig MakeConfig(string style, ZoneKind zone, Density density, int w, int d, ulong seed)
            => new BuildingConfig { Id = "test", StyleId = style, Zone = zone, Density = density, Width = w, Depth = d, Seed = seed };

        public static float MaxHeight(Density d) => d == Density.Low ? 25f : d == Density.Medium ? 50f : 200f;
        /// <summary>LOD0 budget: the flat-facade budget (2500 / 6000 / 10000) plus the facade relief cap
        /// (<see cref="ReliefCap"/>; FacadeReliefTests checks that relief never adds more than that).</summary>
        public static int TriangleBudget(Density d) => (d == Density.Low ? 2500 : d == Density.Medium ? 6000 : 10000) + ReliefCap;

        /// <summary>Most triangles relief may add to a mesh: both tier budgets plus one opening of overshoot each.</summary>
        public static int ReliefCap
        {
            get { var o = new Architecte.Core.Geometry.ReliefOptions(); return o.MaxReliefTriangles + o.MaxGlassTriangles + 200; }
        }

        public static float TotalGfa(BuildingMassing m) => m.Volumes.Sum(v => v.GrossFloorArea);

        public static List<RectXZ> BaseFootprints(BuildingMassing m)
            => m.Volumes.Where(v => v.BaseY < 1e-3f).Select(v => v.Footprint).Distinct()
                .OrderBy(r => r.MinX).ThenBy(r => r.MinZ).ThenBy(r => r.MaxX).ThenBy(r => r.MaxZ).ToList();

        public static LevelEnvelope TallEnvelope(int level) => new LevelEnvelope
        {
            Level = level, GeometryLevel = level,
            MinFloors = level == 1 ? 6 : level == 3 ? 12 : 24,
            MaxFloors = level == 1 ? 10 : level == 3 ? 20 : 40,
            Coverage = 0.8f, AllowPodium = true, AllowTower = level >= 3,
        };
    }
}
