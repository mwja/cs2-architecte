using System.Collections.Generic;
using Architecte.Core.Config;
using Architecte.Core.Placement;

namespace Architecte.Core.Tests.Placement
{
    public class LotPickerTests
    {
        private const int Res = 7, Com = 9;

        private static LotGrid Block(int w, int d, int zone)
        {
            var g = new LotGrid(w, d);
            for (var x = 0; x < w; x++)
                for (var y = 0; y < d; y++)
                    g[x, y] = LotCellInfo.Free(zone);
            return g;
        }

        [Fact]
        public void HoverSpan_ShiftsBackInsideBlock()
        {
            Assert.Equal((0, 2), LotPicker.HoverSpan(10, 0, 2));
            Assert.Equal((8, 2), LotPicker.HoverSpan(10, 9, 2));
            Assert.Equal((0, 3), LotPicker.HoverSpan(3, 2, 5)); // capped to block width
            Assert.Equal((0, 12), LotPicker.HoverSpan(12, 0, 20)); // capped to block width
            Assert.Equal((0, 16), LotPicker.HoverSpan(24, 0, 20)); // capped to max lot width
        }

        [Fact]
        public void DragSpan_BothDirections_KeepsAnchor()
        {
            Assert.Equal((2, 4), LotPicker.DragSpan(10, 2, 5));
            Assert.Equal((3, 3), LotPicker.DragSpan(10, 5, 3));
            Assert.Equal((4, 1), LotPicker.DragSpan(10, 4, 4));
            Assert.Equal((0, 12), LotPicker.DragSpan(12, 0, 11));
            Assert.Equal((0, 16), LotPicker.DragSpan(24, 0, 23)); // max 16 wide
            Assert.Equal((8, 16), LotPicker.DragSpan(24, 23, 0)); // max 16, still ends at the anchor
        }

        [Fact]
        public void CellFromOffset_RoundsToNearestCellCentre()
        {
            Assert.Equal(0, LotPicker.CellFromOffset(0f));
            Assert.Equal(0, LotPicker.CellFromOffset(3.9f));
            Assert.Equal(1, LotPicker.CellFromOffset(4.1f));
            Assert.Equal(2, LotPicker.CellFromOffset(16f));
            Assert.Equal(-1, LotPicker.CellFromOffset(-4.1f)); // over the road
            Assert.Equal(0, LotPicker.CellFromOffset(-3.9f));
        }

        [Fact]
        public void DragDepth_FollowsCursorOnlyAfterLeavingThePressRow()
        {
            var engaged = false;
            Assert.Equal(4, LotPicker.DragDepth(0, 0, 6, 4, ref engaged)); // along the road: the stepper's depth
            Assert.False(engaged);
            Assert.Equal(3, LotPicker.DragDepth(0, 2, 6, 4, ref engaged)); // row 2 -> 3 deep
            Assert.True(engaged);
            Assert.Equal(1, LotPicker.DragDepth(0, 0, 6, 4, ref engaged)); // back on the road row: latched, 1 deep
            Assert.Equal(1, LotPicker.DragDepth(0, -3, 6, 4, ref engaged)); // over the road
            Assert.Equal(6, LotPicker.DragDepth(0, 9, 6, 4, ref engaged)); // past the block: its depth
            Assert.Equal(5, LotPicker.DragDepth(0, 9, 5, 4, ref engaged)); // shallower block
            Assert.Equal(6, LotPicker.DragDepth(0, 20, 12, 4, ref engaged)); // never past the vanilla 6
            var e2 = false;
            Assert.Equal(6, LotPicker.DragDepth(3, 3, 6, 9, ref e2)); // fallback clamped to 1..6
            Assert.Equal(3, LotPicker.DragDepth(3, 2, 6, 6, ref e2)); // pressed deep, moved one row closer
        }

        [Fact]
        public void DragRect_WidthAlongRoad_DepthAwayFromIt()
        {
            var e = false;
            Assert.Equal((2, 3, 4), LotPicker.DragRect(10, 6, 2, 0, 2, 0, 3, 4, ref e)); // click: hover width, stepper depth
            Assert.Equal((2, 4, 4), LotPicker.DragRect(10, 6, 2, 0, 5, 0, 3, 4, ref e)); // along the road
            Assert.False(e);
            Assert.Equal((2, 4, 6), LotPicker.DragRect(10, 6, 2, 0, 5, 5, 3, 4, ref e)); // diagonal
            Assert.Equal((0, 3, 2), LotPicker.DragRect(10, 6, 2, 0, -4, 1, 3, 4, ref e)); // left past the block end
            Assert.Equal((2, 3, 6), LotPicker.DragRect(10, 6, 2, 0, 2, 8, 3, 4, ref e)); // straight back: hover width kept
            Assert.Equal((8, 2, 6), LotPicker.DragRect(10, 6, 9, 0, 9, 8, 2, 4, ref e)); // hover width shifted inside
            Assert.Equal((0, 16, 6), LotPicker.DragRect(24, 6, 0, 0, 23, 7, 2, 4, ref e)); // max 16 wide
        }

        [Fact]
        public void Evaluate_EmptyZonedLot_IsOkWithCommonDepth()
        {
            var g = Block(6, 6, Res);
            g[3, 4] = new LotCellInfo { Usable = true, Zone = Com, MaxHeight = short.MaxValue }; // other zone at depth 4
            var s = LotPicker.Evaluate(g, 2, 3, Res, false);
            Assert.Equal(LotStatus.Ok, s.Status);
            Assert.Equal(4, s.AvailableDepth);
            Assert.True(s.CanBuild);
        }

        [Fact]
        public void Evaluate_UnzonedOrMixedRoadRow_IsNotZoned()
        {
            var g = Block(4, 3, Res);
            g[1, 0] = new LotCellInfo { Usable = true, Zone = 0, MaxHeight = short.MaxValue };
            Assert.Equal(LotStatus.NotZoned, LotPicker.Evaluate(g, 0, 2, Res, false).Status);
            Assert.Equal(LotStatus.NotZoned, LotPicker.Evaluate(g, 1, 1, 0, false).Status);
            Assert.Equal(LotStatus.Ok, LotPicker.Evaluate(g, 2, 2, Res, false).Status);
        }

        [Fact]
        public void Evaluate_UnusableCellsCutDepth()
        {
            var g = Block(2, 6, Res);
            g[0, 2] = new LotCellInfo { Usable = false, Zone = Res, MaxHeight = short.MaxValue };
            Assert.Equal(2, LotPicker.Evaluate(g, 0, 2, Res, false).AvailableDepth);
        }

        [Fact]
        public void Evaluate_Occupied_ReplaceOnlyWhenGrowables()
        {
            var g = Block(4, 4, Res);
            g[1, 1] = new LotCellInfo { Usable = true, Zone = Res, Occupied = true, MaxHeight = short.MaxValue };
            var replace = LotPicker.Evaluate(g, 0, 2, Res, occupantsReplaceable: true);
            Assert.Equal(LotStatus.Replace, replace.Status);
            Assert.Equal(1, replace.OccupiedCells);
            Assert.True(replace.CanBuild);
            var blocked = LotPicker.Evaluate(g, 0, 2, Res, occupantsReplaceable: false);
            Assert.Equal(LotStatus.Occupied, blocked.Status);
            Assert.False(blocked.CanBuild);
            Assert.Equal(LotStatus.Ok, LotPicker.Evaluate(g, 2, 2, Res, false).Status);
        }

        [Fact]
        public void Evaluate_OutOfBlockSpan_IsNotZoned()
        {
            var g = Block(4, 4, Res);
            Assert.Equal(LotStatus.NotZoned, LotPicker.Evaluate(g, 3, 2, Res, false).Status);
            Assert.Equal(LotStatus.NotZoned, LotPicker.Evaluate(g, -1, 2, Res, false).Status);
        }

        [Fact]
        public void Fits_WidthExact_DepthAtMost_HeightLimit()
        {
            var g = Block(6, 6, Res);
            for (var x = 0; x < 6; x++) g[x, 5] = new LotCellInfo { Usable = true, Zone = Res, MaxHeight = 20 };
            var s = LotPicker.Evaluate(g, 0, 3, Res, false);
            Assert.Equal(6, s.AvailableDepth);
            Assert.Equal(LotFit.Fits, LotPicker.Fits(g, s, 3, 4, 50f)); // the 20 m row is behind a 4-deep design
            Assert.Equal(LotFit.TooTall, LotPicker.Fits(g, s, 3, 6, 25f));
            Assert.Equal(LotFit.Fits, LotPicker.Fits(g, s, 3, 6, 19f));
            Assert.Equal(LotFit.WrongWidth, LotPicker.Fits(g, s, 2, 4, 10f));
            var shallow = LotPicker.Evaluate(Block(3, 2, Res), 0, 3, Res, false);
            Assert.Equal(LotFit.TooShallow, LotPicker.Fits(null, shallow, 3, 3, 10f));
        }

        [Fact]
        public void GrowthPolicy_DefaultIsPlaceOnly_RoundTrips()
        {
            var c = new BuildingConfig();
            Assert.False(GrowthPolicy.IsNatural(c));
            GrowthPolicy.Set(c, true);
            Assert.True(GrowthPolicy.IsNatural(c));
            Assert.Equal("natural", c.StyleOptions["growth"]);
            GrowthPolicy.Set(c, false);
            Assert.False(c.StyleOptions.ContainsKey("growth"));
            c.StyleOptions = null;
            Assert.False(GrowthPolicy.IsNatural(c));
            var json = BuildingConfigSerializer.ToJson(new BuildingConfig { Id = "x", StyleOptions = new Dictionary<string, string> { { "growth", "natural" } } }, pretty: false);
            Assert.True(GrowthPolicy.IsNatural(BuildingConfigSerializer.FromJson(json)));
        }
    }
}
