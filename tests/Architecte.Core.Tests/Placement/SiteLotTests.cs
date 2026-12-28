using System.Collections.Generic;
using Architecte.Core.Placement;

namespace Architecte.Core.Tests.Placement
{
    /// <summary>"Build without zoning": site lots ignore the zone, BuildPlan picks the zone and the name.</summary>
    public class SiteLotTests
    {
        private const int Res = 7, Com = 9;

        private static LotGrid Unzoned(int w, int d)
        {
            var g = new LotGrid(w, d);
            for (var x = 0; x < w; x++)
                for (var y = 0; y < d; y++)
                    g[x, y] = LotCellInfo.Free(0);
            return g;
        }

        [Fact]
        public void EvaluateSite_UnzonedFreeCells_AreOk()
        {
            var s = LotPicker.EvaluateSite(Unzoned(10, 6), 2, 3, 4, false);
            Assert.Equal(LotStatus.Ok, s.Status);
            Assert.Equal(4, s.Depth);
            Assert.Equal(6, s.AvailableDepth);
            Assert.Equal(0, s.Zone);
            Assert.True(s.CanBuild);
        }

        [Fact]
        public void EvaluateSite_MixedZones_AreAllowed_ZoneReportedOnlyWhenUniform()
        {
            var g = Unzoned(6, 6);
            for (var x = 0; x < 6; x++) for (var y = 0; y < 6; y++) g[x, y] = LotCellInfo.Free(Res);
            Assert.Equal(Res, LotPicker.EvaluateSite(g, 0, 3, 3, false).Zone);
            g[1, 2] = LotCellInfo.Free(Com);
            var s = LotPicker.EvaluateSite(g, 0, 3, 3, false);
            Assert.Equal(LotStatus.Ok, s.Status);
            Assert.Equal(0, s.Zone);
            // The other-zone cell is behind the lot: it doesn't count.
            Assert.Equal(Res, LotPicker.EvaluateSite(g, 0, 3, 2, false).Zone);
        }

        [Fact]
        public void EvaluateSite_BlockedRoadsideCell_IsBlocked()
        {
            var g = Unzoned(6, 6);
            g[2, 0] = new LotCellInfo { Usable = false };
            var s = LotPicker.EvaluateSite(g, 1, 3, 2, false);
            Assert.Equal(LotStatus.Blocked, s.Status);
            Assert.False(s.CanBuild);
        }

        [Fact]
        public void EvaluateSite_ShallowBlock_IsTooShallow()
        {
            var g = Unzoned(6, 3);
            var s = LotPicker.EvaluateSite(g, 0, 2, 4, false);
            Assert.Equal(LotStatus.TooShallow, s.Status);
            Assert.Equal(3, s.AvailableDepth);
            Assert.True(LotPicker.EvaluateSite(g, 0, 2, 3, false).CanBuild);

            var h = Unzoned(6, 6);
            h[1, 3] = new LotCellInfo { Usable = false }; // water 3 cells back in one column
            Assert.Equal(LotStatus.TooShallow, LotPicker.EvaluateSite(h, 0, 2, 4, false).Status);
            Assert.Equal(LotStatus.Ok, LotPicker.EvaluateSite(h, 0, 2, 3, false).Status);
        }

        [Fact]
        public void EvaluateSite_Occupied_ReplaceOrRefuse()
        {
            var g = Unzoned(6, 6);
            g[1, 1] = new LotCellInfo { Usable = true, Occupied = true, MaxHeight = short.MaxValue };
            Assert.Equal(LotStatus.Replace, LotPicker.EvaluateSite(g, 0, 3, 3, true).Status);
            Assert.Equal(LotStatus.Occupied, LotPicker.EvaluateSite(g, 0, 3, 3, false).Status);
            Assert.Equal(1, LotPicker.EvaluateSite(g, 0, 3, 3, true).OccupiedCells);
            // Occupied cell behind the lot depth doesn't matter.
            Assert.Equal(LotStatus.Ok, LotPicker.EvaluateSite(g, 0, 3, 1, false).Status);
        }

        [Fact]
        public void EvaluateSite_OutOfRange_IsBlocked()
        {
            var g = Unzoned(6, 6);
            Assert.Equal(LotStatus.Blocked, LotPicker.EvaluateSite(g, 4, 3, 2, false).Status);
            Assert.Equal(LotStatus.Blocked, LotPicker.EvaluateSite(g, 0, 9, 2, false).Status);
            Assert.Equal(LotStatus.Blocked, LotPicker.EvaluateSite(g, 0, 2, 0, false).Status);
            Assert.Equal(LotStatus.Blocked, LotPicker.EvaluateSite(g, 0, 2, 7, false).Status);
            Assert.Equal(LotStatus.Blocked, LotPicker.EvaluateSite(null, 0, 2, 2, false).Status);
        }

        [Fact]
        public void EvaluateSite_DesignFit_UsesSiteDepth()
        {
            var g = Unzoned(8, 6);
            var s = LotPicker.EvaluateSite(g, 0, 3, 4, false);
            Assert.Equal(LotFit.Fits, LotPicker.Fits(g, s, 3, 4, 20f));
            Assert.Equal(LotFit.WrongWidth, LotPicker.Fits(g, s, 2, 4, 20f));
        }

        [Fact]
        public void ZonedEvaluate_StillReportsDepth()
        {
            var g = Unzoned(6, 6);
            for (var x = 0; x < 6; x++) for (var y = 0; y < 3; y++) g[x, y] = LotCellInfo.Free(Res);
            var s = LotPicker.Evaluate(g, 0, 2, Res, false);
            Assert.Equal(3, s.Depth);
            Assert.Equal(3, s.AvailableDepth);
        }

        [Fact]
        public void ClampDepth_Limits()
        {
            Assert.Equal(1, LotPicker.ClampDepth(0));
            Assert.Equal(4, LotPicker.ClampDepth(4));
            Assert.Equal(6, LotPicker.ClampDepth(9));
        }

        [Fact]
        public void ChooseZone_PrefersCurrentZone_ThenCityTheme_ThenUnthemed()
        {
            var v = new List<ZoneVariant>
            {
                new ZoneVariant("EU Residential Medium", "European"),
                new ZoneVariant("NA Residential Medium", "North American"),
            };
            Assert.Equal(1, BuildPlan.ChooseZone(v, "NA Residential Medium", "European"));
            Assert.Equal(0, BuildPlan.ChooseZone(v, "", "European"));
            Assert.Equal(1, BuildPlan.ChooseZone(v, "Some other zone", "North American"));
            Assert.Equal(0, BuildPlan.ChooseZone(v, null, null));
            v.Add(new ZoneVariant("Residential Medium", ""));
            Assert.Equal(2, BuildPlan.ChooseZone(v, null, "Asian"));
            Assert.Equal(-1, BuildPlan.ChooseZone(new List<ZoneVariant>(), "x", "y"));
            Assert.Equal(-1, BuildPlan.ChooseZone(null, "x", "y"));
        }

        [Fact]
        public void DefaultName_IsUnique()
        {
            Assert.Equal("Building 1", BuildPlan.DefaultName(new string[0]));
            Assert.Equal("Building 3", BuildPlan.DefaultName(new[] { "A", "B" }));
            Assert.Equal("Building 4", BuildPlan.DefaultName(new[] { "Building 2", "building 3", null }));
            Assert.Equal("Tower 1", BuildPlan.DefaultName(null, "Tower"));
        }

        [Fact]
        public void ResizeCells_KeepsPositions()
        {
            var cells = new byte[] { 1, 2, 3, 4, 5, 6 }; // 3 wide, 2 deep
            Assert.Equal(new byte[] { 1, 2, 4, 5, 0, 0 }, BuildPlan.ResizeCells(cells, 3, 2, 2, 3));
            Assert.Equal(new byte[] { 1, 2, 3, 0, 4, 5, 6, 0 }, BuildPlan.ResizeCells(cells, 3, 2, 4, 2));
            Assert.Null(BuildPlan.ResizeCells<byte>(null, 3, 2, 2, 2));
        }
    }
}
