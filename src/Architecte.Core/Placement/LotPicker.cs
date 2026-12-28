using System;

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
        /// <summary>Zoned depth common to every column, from the road (0..6).</summary>
        public int AvailableDepth;
        public int Zone;
        public int OccupiedCells;
        public LotStatus Status;

        public bool CanBuild => Status == LotStatus.Ok || Status == LotStatus.Replace;
        public override string ToString() => $"x{X0}+{Width} depth {AvailableDepth} zone {Zone} {Status} occupied {OccupiedCells}";
    }

    /// <summary>Pure lot-selection rules for the "Build in city" tool. Lots always start at the road (row 0),
    /// like ZoneSpawnSystem's lots, and cover whole 8 m cells.</summary>
    public static class LotPicker
    {
        public const int MaxLotWidth = 8;
        public const int MaxLotDepth = 6;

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
            if (depth == 0) return s;
            s.OccupiedCells = OccupiedCells(grid, x0, width, depth);
            s.Status = s.OccupiedCells == 0 ? LotStatus.Ok : occupantsReplaceable ? LotStatus.Replace : LotStatus.Occupied;
            return s;
        }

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
