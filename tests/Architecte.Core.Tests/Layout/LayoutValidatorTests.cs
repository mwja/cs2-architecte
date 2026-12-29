using System.Linq;
using Architecte.Core.Layout;

namespace Architecte.Core.Tests.Layout
{
    public class LayoutValidatorTests
    {
        /// <summary>Parse "rows/rows" of digits (front row first).</summary>
        internal static LotLayout L(string s)
        {
            var rows = s.Split('/');
            var l = new LotLayout(rows[0].Length, rows.Length);
            for (var z = 0; z < rows.Length; z++)
                for (var x = 0; x < rows[z].Length; x++)
                    l[x, z] = (CellFunction)(rows[z][x] - '0');
            return l;
        }

        private static LayoutIssueKind[] Kinds(string s) => LayoutValidator.Validate(L(s)).Select(i => i.Kind).ToArray();

        [Fact] public void ValidBlock_NoIssues() => Assert.Empty(Kinds("11/55"));
        [Fact] public void NoBuilding() => Assert.Contains(LayoutIssueKind.NoBuilding, Kinds("55/55"));
        [Fact] public void NotAtFront() => Assert.Contains(LayoutIssueKind.BuildingNotAtFront, Kinds("55/11"));
        [Fact] public void Disconnected() => Assert.Contains(LayoutIssueKind.BuildingDisconnected, Kinds("151/555"));
        [Fact] public void DiagonalIsDisconnected() => Assert.Contains(LayoutIssueKind.BuildingDisconnected, Kinds("15/51"));

        [Fact]
        public void ParkingBehindFullWidthBlock_IsError()
        {
            var issues = LayoutValidator.Validate(L("111/333")).Where(i => i.Kind != LayoutIssueKind.ParkingWithoutRoad);
            var p = Assert.Single(issues);
            Assert.Equal(LayoutIssueKind.ParkingUnreachable, p.Kind);
            Assert.Equal(LayoutIssueSeverity.Error, p.Severity);
            Assert.True(p.HasCell);
            Assert.Equal(1, p.CellZ);
        }

        [Fact] public void ParkingWithDriveway_IsFine() => Assert.Equal(new[] { LayoutIssueKind.ParkingWithoutRoad }, Kinds("113/333"));

        // ---- road cells (7) ----
        [Fact] public void ParkingWithoutRoad_IsOnlyAWarning()
        {
            var issues = LayoutValidator.Validate(L("113/333"));
            var w = Assert.Single(issues);
            Assert.Equal(LayoutIssueSeverity.Warning, w.Severity);
            Assert.Equal(2, w.CellX);
        }
        [Fact] public void RoadToTheStreetWithParkingBeside_IsFine() => Assert.Empty(Kinds("1173/1173"));
        [Fact] public void RoadOnly_IsFine() => Assert.Empty(Kinds("17/15"));
        [Fact] public void RoadReachingNoLotEdge_IsError()
        {
            var issues = LayoutValidator.Validate(L("11111/17371/11111"));
            Assert.Contains(issues, i => i.Kind == LayoutIssueKind.RoadNotConnected && i.Severity == LayoutIssueSeverity.Error && i.CellZ == 1);
        }
        [Fact] public void RoadReachingOnlyTheBack_IsRearAccessWarning()
        {
            var issues = LayoutValidator.Validate(L("111/737"));
            Assert.DoesNotContain(issues, i => i.Kind == LayoutIssueKind.RoadNotConnected);
            Assert.Contains(issues, i => i.Kind == LayoutIssueKind.RoadRearAccess && i.Severity == LayoutIssueSeverity.Warning && i.CellZ == 1);
            Assert.False(LayoutValidator.HasErrors(issues));
        }
        [Fact] public void RoadReachingFrontAndBack_HasNoRearAccessWarning() => Assert.DoesNotContain(LayoutIssueKind.RoadRearAccess, Kinds("17/17/17"));
        [Fact] public void RearLotFromTheReport_OnlyFlagsTheUnservedParkingCorner()
        {
            var issues = LayoutValidator.Validate(L("11111/44111/54111/33333/77773/73333"));
            Assert.Contains(issues, i => i.Kind == LayoutIssueKind.RoadRearAccess);
            Assert.DoesNotContain(issues, i => i.Kind == LayoutIssueKind.RoadNotConnected);
            Assert.Contains(issues, i => i.Kind == LayoutIssueKind.ParkingNotAdjacentToRoad); // (4,3)/(4,5) touch no road
            Assert.DoesNotContain(issues, i => i.Kind == LayoutIssueKind.ParkingUnreachable); // replaced by the road rules
        }
        [Fact] public void ParkingNotTouchingRoad_IsError_OncePerGroup()
        {
            // road column x=2; parking (0,1),(0,2) is a group not touching a road; (3,1) touches it.
            var issues = LayoutValidator.Validate(L("1171/3173/3155"));
            var e = Assert.Single(issues, i => i.Kind == LayoutIssueKind.ParkingNotAdjacentToRoad);
            Assert.Equal(LayoutIssueSeverity.Error, e.Severity);
            Assert.Equal(0, e.CellX);
        }
        [Fact] public void DiagonalRoadDoesNotServeParking() => Assert.Contains(LayoutIssueKind.ParkingNotAdjacentToRoad, Kinds("117/135"));
        [Fact] public void RoadIsAKnownCellValue() => Assert.True(LayoutValidator.IsDefined(CellFunction.Road));
        [Fact] public void RearGarden_IsFine() => Assert.Empty(Kinds("111/555"));
        [Fact] public void RearPlaza_Warns() => Assert.Equal(new[] { LayoutIssueKind.PlazaNotPublic }, Kinds("111/666"));

        [Fact] public void RingCourtyard_IsFine() => Assert.Empty(Kinds("1111/1441/1111"));
        [Fact] public void UCourtyard_IsFine() => Assert.Empty(Kinds("1111/1441/1441"));
        [Fact] public void StripCourtyardBehindBlock_Warns() => Assert.Equal(new[] { LayoutIssueKind.CourtyardNotEnclosed }, Kinds("1111/4444"));

        [Fact]
        public void Enclosure_Values()
        {
            var ring = L("111/141/111");
            Assert.Equal(1f, LayoutValidator.Enclosure(ring, new[] { 4 }));
            var strip = L("11/44");
            Assert.Equal(2f / 6f, LayoutValidator.Enclosure(strip, new[] { 2, 3 }), 5);
        }

        [Fact]
        public void EmptyCells_Warn()
        {
            var issues = LayoutValidator.Validate(L("11/05"));
            var e = Assert.Single(issues);
            Assert.Equal(LayoutIssueKind.EmptyCells, e.Kind);
            Assert.Equal(LayoutIssueSeverity.Warning, e.Severity);
            Assert.Equal((0, 1), (e.CellX, e.CellZ));
        }

        [Fact]
        public void RawArray_SizeAndCountChecks()
        {
            Assert.Equal(LayoutIssueKind.InvalidSize, LayoutValidator.Validate(17, 2, new CellFunction[34]).Single().Kind);
            Assert.Equal(LayoutIssueKind.CellCountMismatch, LayoutValidator.Validate(2, 2, new CellFunction[3]).Single().Kind);
            Assert.Equal(LayoutIssueKind.CellCountMismatch, LayoutValidator.Validate(2, 2, null).Single().Kind);
            Assert.Equal(LayoutIssueKind.UnknownCellFunction, LayoutValidator.Validate(1, 1, new[] { (CellFunction)42 }).Single().Kind);
            Assert.Empty(LayoutValidator.Validate(1, 1, new[] { CellFunction.Building }));
        }
    }
}
