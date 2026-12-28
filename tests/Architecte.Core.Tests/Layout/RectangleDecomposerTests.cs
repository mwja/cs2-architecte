using System.Collections.Generic;
using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Layout;
using Architecte.Core.Math;

namespace Architecte.Core.Tests.Layout
{
    public class RectangleDecomposerTests
    {
        private static void AssertExactCover(LotLayout l, List<CellRect> rects, CellFunction f = CellFunction.Building)
        {
            var count = new int[l.Width, l.Depth];
            foreach (var r in rects)
            {
                Assert.True(r.Width > 0 && r.Depth > 0);
                for (var z = r.Z; z < r.MaxZ; z++)
                    for (var x = r.X; x < r.MaxX; x++)
                    {
                        Assert.True(l.InBounds(x, z));
                        count[x, z]++;
                    }
            }
            for (var z = 0; z < l.Depth; z++)
                for (var x = 0; x < l.Width; x++)
                    Assert.Equal(l[x, z] == f ? 1 : 0, count[x, z]);
        }

        [Fact]
        public void FullLot_IsOneRect()
        {
            var l = LayoutValidatorTests.L("111/111");
            var r = Assert.Single(RectangleDecomposer.Decompose(l));
            Assert.Equal(new CellRect(0, 0, 3, 2), r);
            Assert.Equal(new RectXZ(0, 0, 24, 16), r.ToMetres());
        }

        [Fact]
        public void Ring_IsFourRects()
        {
            var l = LayoutValidatorTests.L("1111/1441/1441/1111");
            var rects = RectangleDecomposer.Decompose(l);
            Assert.Equal(4, rects.Count);
            AssertExactCover(l, rects);
            Assert.Equal(new CellRect(0, 0, 4, 1), rects[0]); // ties → front first
        }

        [Fact]
        public void LShape_IsTwoRects()
        {
            var l = LayoutValidatorTests.L("111/155/155");
            var rects = RectangleDecomposer.Decompose(l);
            Assert.Equal(2, rects.Count);
            AssertExactCover(l, rects);
        }

        [Fact]
        public void TShape_LargestFirst()
        {
            var l = LayoutValidatorTests.L("11111/55155/55155");
            var rects = RectangleDecomposer.Decompose(l);
            Assert.Equal(new CellRect(0, 0, 5, 1), rects[0]);
            Assert.Equal(2, rects.Count);
            AssertExactCover(l, rects);
        }

        [Fact]
        public void Empty_GivesNoRects()
        {
            Assert.Empty(RectangleDecomposer.Decompose(LayoutValidatorTests.L("55/55")));
        }

        [Fact]
        public void Metres_MatchCells()
        {
            var l = LayoutValidatorTests.L("511/511");
            var m = RectangleDecomposer.DecomposeMetres(l);
            Assert.Equal(new RectXZ(8, 0, 24, 16), Assert.Single(m));
        }

        [Fact]
        public void OtherFunction_CanBeDecomposed()
        {
            var l = LayoutValidatorTests.L("113/333");
            var rects = RectangleDecomposer.Decompose(l, CellFunction.Parking);
            AssertExactCover(l, rects, CellFunction.Parking);
        }

        [Fact]
        public void AllAutoLayouts_AndRandomMasks_AreCoveredExactly_Deterministically()
        {
            var gen = new AutoLayoutGenerator();
            for (var w = 1; w <= 8; w++)
                for (var d = 1; d <= 6; d++)
                    for (ulong s = 0; s < 6; s++)
                    {
                        var c = AutoLayoutGeneratorTests.Cfg(w, d, (ZoneKind)(s % 5), (Density)(s % 3), s);
                        var l = gen.Generate(c, new DeterministicRandom(s));
                        var rects = RectangleDecomposer.Decompose(l);
                        AssertExactCover(l, rects);
                        Assert.Equal(rects, RectangleDecomposer.Decompose(l));
                        Assert.True(rects.Count <= l.Count(CellFunction.Building));

                        // random masks too
                        var r = new DeterministicRandom(s * 31 + (ulong)(w * 7 + d));
                        var m = new LotLayout(w, d);
                        for (var z = 0; z < d; z++) for (var x = 0; x < w; x++) if (r.Chance(0.6f)) m[x, z] = CellFunction.Building;
                        AssertExactCover(m, RectangleDecomposer.Decompose(m));
                    }
        }

        [Fact]
        public void RectsAreSortedByNonIncreasingArea()
        {
            var l = LayoutValidatorTests.L("11111111/11011011/11111111");
            var rects = RectangleDecomposer.Decompose(l);
            AssertExactCover(l, rects);
            for (var i = 1; i < rects.Count; i++) Assert.True(rects[i - 1].Area >= rects[i].Area);
        }
    }
}
