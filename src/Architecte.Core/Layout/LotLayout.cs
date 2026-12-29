using System;
using System.Collections.Generic;
using Architecte.Core.Math;

namespace Architecte.Core.Layout
{
    /// <summary>A lot of Width x Depth zone cells with one <see cref="CellFunction"/> per cell.
    /// Cell (x, z): x in [0, Width) along the road frontage, z in [0, Depth) with z = 0 touching the road.
    /// Local metre space: the lot spans X in [0, Width*8], Z in [0, Depth*8], origin at the front-left corner.
    /// (The game layer re-centres to the prefab pivot.)</summary>
    public sealed class LotLayout
    {
        public const float CellSize = 8f;
        public const int MinSize = 1;
        /// <summary>Widest lot (cells). Lots wider than <see cref="VanillaMaxWidth"/> or deeper than
        /// <see cref="VanillaMaxDepth"/> only exist as plopped (protected) growables or services: vanilla zone
        /// blocks are at most 6 cells deep.</summary>
        public const int MaxWidth = 16;
        public const int MaxDepth = 12;
        /// <summary>The old limits (vanilla-sized lots). Generators keep their exact pre-16x12 behaviour (same rng use)
        /// for lots within these, so existing designs regenerate identically.</summary>
        public const int VanillaMaxWidth = 8;
        public const int VanillaMaxDepth = 6;

        /// <summary>True for a lot larger than the vanilla 8x6 limits in either direction.</summary>
        public static bool IsLarge(int width, int depth) => width > VanillaMaxWidth || depth > VanillaMaxDepth;

        private readonly CellFunction[] _cells;

        public int Width { get; }
        public int Depth { get; }

        public LotLayout(int width, int depth)
        {
            if (width < MinSize || width > MaxWidth) throw new ArgumentOutOfRangeException(nameof(width), width, $"Lot width must be {MinSize}..{MaxWidth}");
            if (depth < MinSize || depth > MaxDepth) throw new ArgumentOutOfRangeException(nameof(depth), depth, $"Lot depth must be {MinSize}..{MaxDepth}");
            Width = width;
            Depth = depth;
            _cells = new CellFunction[width * depth];
        }

        public LotLayout(int width, int depth, IReadOnlyList<CellFunction> cells) : this(width, depth)
        {
            if (cells.Count != width * depth) throw new ArgumentException($"Expected {width * depth} cells, got {cells.Count}", nameof(cells));
            for (var i = 0; i < cells.Count; i++) _cells[i] = cells[i];
        }

        public CellFunction this[int x, int z]
        {
            get => _cells[Index(x, z)];
            set => _cells[Index(x, z)] = value;
        }

        public bool InBounds(int x, int z) => x >= 0 && z >= 0 && x < Width && z < Depth;

        public int Index(int x, int z)
        {
            if (!InBounds(x, z)) throw new ArgumentOutOfRangeException($"Cell ({x},{z}) outside {Width}x{Depth} lot");
            return z * Width + x;
        }

        /// <summary>Row-major copy (index = z * Width + x).</summary>
        public CellFunction[] ToArray() => (CellFunction[])_cells.Clone();

        public int Count(CellFunction f) { var n = 0; foreach (var c in _cells) if (c == f) n++; return n; }

        public LotLayout Clone() => new LotLayout(Width, Depth, _cells);

        public static RectXZ CellRect(int x, int z) => new RectXZ(x * CellSize, z * CellSize, (x + 1) * CellSize, (z + 1) * CellSize);

        public RectXZ Bounds => new RectXZ(0, 0, Width * CellSize, Depth * CellSize);
    }
}
