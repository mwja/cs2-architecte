using System;
using Architecte.Core.Layout;

namespace Architecte.Core.Placement
{
    /// <summary>One zone cell as the "Build in city" tool sees it. The game layer fills it from a zone block's
    /// cell buffer (Game.Zones.Cell).</summary>
    public struct LotCellInfo
    {
        /// <summary>Visible, inside the block's valid area and not shared with another block.</summary>
        public bool Usable;
        /// <summary>Zone type index (Game.Zones.ZoneType.m_Index); 0 = unzoned.</summary>
        public int Zone;
        /// <summary>Something already stands on the cell (CellFlags.Occupied).</summary>
        public bool Occupied;
        /// <summary>Height limit in metres (Cell.m_Height); short.MaxValue = no limit.</summary>
        public int MaxHeight;

        public static LotCellInfo Free(int zone, int maxHeight = short.MaxValue) => new LotCellInfo { Usable = true, Zone = zone, MaxHeight = maxHeight };
    }

    /// <summary>The cells of one zone block. x runs along the road (0..Width-1) and y is the depth from the road
    /// (0 = the roadside row, up to 5).</summary>
    public sealed class LotGrid
    {
        public int Width { get; }
        public int Depth { get; }
        private readonly LotCellInfo[] m_Cells;

        public LotGrid(int width, int depth)
        {
            if (width < 1) throw new ArgumentOutOfRangeException(nameof(width));
            if (depth < 1) throw new ArgumentOutOfRangeException(nameof(depth));
            Width = width;
            Depth = depth;
            m_Cells = new LotCellInfo[width * depth];
        }

        public LotCellInfo this[int x, int y]
        {
            get => InBounds(x, y) ? m_Cells[y * Width + x] : default;
            set { if (InBounds(x, y)) m_Cells[y * Width + x] = value; }
        }

        public bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Depth;
    }

    public enum LotStatus
    {
        /// <summary>Nothing under the cursor.</summary>
        None = 0,
        /// <summary>Zoned for one type, empty: shown green.</summary>
        Ok = 1,
        /// <summary>Zoned, but growables stand on it. Building here replaces them: shown yellow.</summary>
        Replace = 2,
        /// <summary>Not zoned, or the cells don't all share the anchor cell's zone: shown red.</summary>
        NotZoned = 3,
        /// <summary>Something that isn't a growable (or can't be identified) occupies it: shown red.</summary>
        Occupied = 4,
        /// <summary>Site lot (zone-agnostic): the block's usable cells don't reach the lot's depth.</summary>
        TooShallow = 5,
        /// <summary>Site lot: the roadside row isn't buildable (water, steep slope, a road or network over it, or
        /// a cell shared with another block).</summary>
        Blocked = 6,
        /// <summary>Placing a saved design: the block is narrower than the design.</summary>
        TooNarrow = 7,
    }

    public enum LotFit
    {
        Fits = 0,
        WrongWidth = 1,
        /// <summary>The design is deeper than the zoned depth of the lot.</summary>
        TooShallow = 2,
        /// <summary>The design's L1 is taller than the zone cells' height limit.</summary>
        TooTall = 3,
        WrongZone = 4,
    }

    public struct LotSelection
    {
        public int X0;
        public int Width;
        /// <summary>Depth of the lot itself, from the road. Zoned lots (<see cref="LotPicker.Evaluate"/>): the
        /// zoned depth. Site lots (<see cref="LotPicker.EvaluateSite"/>): the requested depth.</summary>
        public int Depth;
        /// <summary>Zoned lots: zoned depth common to every column. Site lots: usable depth common to every
        /// column (zone ignored). From the road, 0..6.</summary>
        public int AvailableDepth;
        /// <summary>Zoned lots: the zone evaluated. Site lots: the zone every lot cell already has, 0 when the
        /// cells are unzoned or mixed.</summary>
        public int Zone;
        public int OccupiedCells;
        public LotStatus Status;

        public bool CanBuild => Status == LotStatus.Ok || Status == LotStatus.Replace;
        public override string ToString() => $"x{X0}+{Width} depth {Depth}/{AvailableDepth} zone {Zone} {Status} occupied {OccupiedCells}";
    }

    /// <summary>Pure lot-selection rules for the "Build in city" tool. Lots always start at the road (row 0),
    /// like ZoneSpawnSystem's lots, and cover whole 8 m cells.</summary>
    public static class LotPicker
    {
        /// <summary>Widest lot a drag along a block may mark: the design limit (<see cref="LotLayout.MaxWidth"/>).</summary>
        public const int MaxLotWidth = LotLayout.MaxWidth;
        /// <summary>Deepest lot picked against a zone block: vanilla zone blocks are at most 6 cells deep, so this stays
        /// at the vanilla depth even though designs may be up to <see cref="LotLayout.MaxDepth"/> deep (deeper designs
        /// need a plopped lot, not a zone block).</summary>
        public const int MaxLotDepth = LotLayout.VanillaMaxDepth;

        /// <summary>Hover preview: <paramref name="preferredWidth"/> columns starting at the hovered column, shifted
        /// back so the lot stays inside the block.</summary>
        public static (int x0, int width) HoverSpan(int blockWidth, int anchorX, int preferredWidth)
        {
            var w = Clamp(preferredWidth, 1, System.Math.Min(MaxLotWidth, System.Math.Max(1, blockWidth)));
            var x0 = Clamp(anchorX, 0, System.Math.Max(0, blockWidth - 1));
            if (x0 + w > blockWidth) x0 = System.Math.Max(0, blockWidth - w);
            return (x0, w);
        }

        /// <summary>Drag: from the anchor column to the current column (either direction), at most
        /// <see cref="MaxLotWidth"/> wide. The anchor column is always included.</summary>
        public static (int x0, int width) DragSpan(int blockWidth, int anchorX, int currentX)
        {
            var a = Clamp(anchorX, 0, System.Math.Max(0, blockWidth - 1));
            var c = Clamp(currentX, 0, System.Math.Max(0, blockWidth - 1));
            if (c >= a) return (a, System.Math.Min(c - a + 1, MaxLotWidth));
            var w = System.Math.Min(a - c + 1, MaxLotWidth);
            return (a - w + 1, w);
        }

        /// <summary>Cell index for an offset in metres measured from the centre of cell 0 along one block axis
        /// (8 m cells; negative = before cell 0, e.g. over the road for the depth axis).</summary>
        public static int CellFromOffset(float metres) => (int)System.Math.Floor(metres / 8f + 0.5f);

        /// <summary>Drag depth: the anchor row is where the press landed, <paramref name="currentRow"/> the cursor's
        /// row (from the road, may be negative over the road or past the block). Depth only follows the cursor once
        /// it has left the press row (<paramref name="engaged"/> latches), so a drag straight along the road keeps
        /// <paramref name="fallbackDepth"/> (the stepper's). Following, it is the cursor row + 1, clamped to
        /// 1..<paramref name="blockDepth"/> (capped at <see cref="MaxLotDepth"/>): lots never reach past the zone
        /// block.</summary>
        public static int DragDepth(int anchorRow, int currentRow, int blockDepth, int fallbackDepth, ref bool engaged)
        {
            if (currentRow != anchorRow) engaged = true;
            if (!engaged) return ClampDepth(fallbackDepth);
            return Clamp(currentRow + 1, 1, Clamp(blockDepth, 1, MaxLotDepth));
        }

        /// <summary>Drag rectangle on a block: width from the anchor column to the cursor column (<see cref="DragSpan"/>;
        /// while the cursor is still in the anchor column the hover width <paramref name="preferredWidth"/> is kept, so
        /// a plain click or a drag straight away from the road doesn't collapse to 1 cell), depth from
        /// <see cref="DragDepth"/>. The road side is always the anchor (lots start at row 0).</summary>
        public static (int x0, int width, int depth) DragRect(int blockWidth, int blockDepth, int anchorX, int anchorRow,
            int currentX, int currentRow, int preferredWidth, int fallbackDepth, ref bool engaged)
        {
            var cx = Clamp(currentX, 0, System.Math.Max(0, blockWidth - 1));
            var ax = Clamp(anchorX, 0, System.Math.Max(0, blockWidth - 1));
            var span = cx == ax ? HoverSpan(blockWidth, ax, preferredWidth) : DragSpan(blockWidth, ax, cx);
            var depth = DragDepth(anchorRow, currentRow, blockDepth, fallbackDepth, ref engaged);
            return (span.x0, span.width, depth);
        }

        /// <summary>Contiguous usable cells of <paramref name="zone"/> from the road in column x (capped at 6).</summary>
        public static int DepthAt(LotGrid grid, int x, int zone)
        {
            if (zone == 0) return 0;
            var d = 0;
            while (d < grid.Depth && d < MaxLotDepth)
            {
                var c = grid[x, d];
                if (!c.Usable || c.Zone != zone) break;
                d++;
            }
            return d;
        }

        /// <summary>Lowest height limit over the first <paramref name="depth"/> rows of the span.</summary>
        public static int MinHeight(LotGrid grid, int x0, int width, int depth)
        {
            var h = int.MaxValue;
            for (var x = x0; x < x0 + width; x++)
                for (var y = 0; y < depth; y++)
                    if (grid.InBounds(x, y)) h = System.Math.Min(h, grid[x, y].MaxHeight);
            return h;
        }

        public static int OccupiedCells(LotGrid grid, int x0, int width, int depth)
        {
            var n = 0;
            for (var x = x0; x < x0 + width; x++)
                for (var y = 0; y < depth; y++)
                    if (grid.InBounds(x, y) && grid[x, y].Occupied) n++;
            return n;
        }

        /// <summary>Evaluates the span for the zone of its anchor cell. <paramref name="occupantsReplaceable"/>:
        /// the game layer found only growables on the lot (it scans the buildings; cell flags can't tell).</summary>
        public static LotSelection Evaluate(LotGrid grid, int x0, int width, int zone, bool occupantsReplaceable)
        {
            var s = new LotSelection { X0 = x0, Width = width, Zone = zone, Status = LotStatus.NotZoned };
            if (grid == null || width < 1 || width > MaxLotWidth || x0 < 0 || x0 + width > grid.Width || zone == 0) return s;
            var depth = MaxLotDepth;
            for (var x = x0; x < x0 + width; x++) depth = System.Math.Min(depth, DepthAt(grid, x, zone));
            s.AvailableDepth = depth;
            s.Depth = depth;
            if (depth == 0) return s;
            s.OccupiedCells = OccupiedCells(grid, x0, width, depth);
            s.Status = s.OccupiedCells == 0 ? LotStatus.Ok : occupantsReplaceable ? LotStatus.Replace : LotStatus.Occupied;
            return s;
        }

        /// <summary>Contiguous usable cells from the road in column x, whatever their zone (capped at 6).</summary>
        public static int UsableDepthAt(LotGrid grid, int x)
        {
            var d = 0;
            while (d < grid.Depth && d < MaxLotDepth && grid[x, d].Usable) d++;
            return d;
        }

        /// <summary>Zone shared by every cell of the span's first <paramref name="depth"/> rows; 0 when they are
        /// unzoned or mixed.</summary>
        public static int CommonZone(LotGrid grid, int x0, int width, int depth)
        {
            var zone = -1;
            for (var x = x0; x < x0 + width; x++)
                for (var y = 0; y < depth; y++)
                {
                    var z = grid[x, y].Zone;
                    if (zone == -1) zone = z;
                    else if (zone != z) return 0;
                }
            return zone < 0 ? 0 : zone;
        }

        /// <summary>Site lot for "build without zoning": <paramref name="width"/> x <paramref name="depth"/> cells
        /// from the road, on any usable cells whatever their zone (the build zones them). Blocked when a column has
        /// no usable roadside cell, TooShallow when the usable cells don't reach the depth, then Ok / Replace /
        /// Occupied like <see cref="Evaluate"/>.</summary>
        public static LotSelection EvaluateSite(LotGrid grid, int x0, int width, int depth, bool occupantsReplaceable)
        {
            var s = new LotSelection { X0 = x0, Width = width, Depth = depth, Status = LotStatus.Blocked };
            if (grid == null || width < 1 || width > MaxLotWidth || depth < 1 || depth > MaxLotDepth || x0 < 0 || x0 + width > grid.Width) return s;
            var avail = MaxLotDepth;
            for (var x = x0; x < x0 + width; x++) avail = System.Math.Min(avail, UsableDepthAt(grid, x));
            s.AvailableDepth = avail;
            if (avail == 0) return s;
            if (avail < depth) { s.Status = LotStatus.TooShallow; return s; }
            s.Zone = CommonZone(grid, x0, width, depth);
            s.OccupiedCells = OccupiedCells(grid, x0, width, depth);
            s.Status = s.OccupiedCells == 0 ? LotStatus.Ok : occupantsReplaceable ? LotStatus.Replace : LotStatus.Occupied;
            return s;
        }

        /// <summary>Lot depth setting clamped to 1..6.</summary>
        public static int ClampDepth(int depth) => Clamp(depth, 1, MaxLotDepth);

        /// <summary>Does a design of the given lot size and L1 height fit the selection? Width must match exactly
        /// (lots are cut to the building like ZoneSpawnSystem does); a shallower design is fine.</summary>
        public static LotFit Fits(LotGrid grid, LotSelection sel, int designWidth, int designDepth, float l1HeightMeters)
        {
            if (designWidth != sel.Width) return LotFit.WrongWidth;
            if (designDepth > sel.AvailableDepth) return LotFit.TooShallow;
            if (grid != null && l1HeightMeters > MinHeight(grid, sel.X0, sel.Width, designDepth)) return LotFit.TooTall;
            return LotFit.Fits;
        }

        private static int Clamp(int v, int min, int max) => v < min ? min : v > max ? max : v;
    }
}
