using System;
using System.Collections.Generic;
using Architecte.Core.Math;

namespace Architecte.Core.Layout
{
    /// <summary>Axis-aligned rectangle of whole lot cells: columns [X, X+Width), rows [Z, Z+Depth).</summary>
    public readonly struct CellRect : IEquatable<CellRect>
    {
        public readonly int X, Z, Width, Depth;
        public CellRect(int x, int z, int width, int depth) { X = x; Z = z; Width = width; Depth = depth; }
        public int MaxX => X + Width;   // exclusive
        public int MaxZ => Z + Depth;   // exclusive
        public int Area => Width * Depth;
        public bool Contains(int cx, int cz) => cx >= X && cx < MaxX && cz >= Z && cz < MaxZ;
        /// <summary>Metre-space rectangle in the lot's local frame (see <see cref="LotLayout"/>).</summary>
        public RectXZ ToMetres() => new RectXZ(X * LotLayout.CellSize, Z * LotLayout.CellSize, MaxX * LotLayout.CellSize, MaxZ * LotLayout.CellSize);
        public bool Equals(CellRect o) => X == o.X && Z == o.Z && Width == o.Width && Depth == o.Depth;
        public override bool Equals(object? obj) => obj is CellRect r && Equals(r);
        public override int GetHashCode() => ((X * 31 + Z) * 31 + Width) * 31 + Depth;
        public override string ToString() => $"cells[{X},{Z} {Width}x{Depth}]";
    }

    /// <summary>Splits a set of lot cells (by default the Building cells) into a small set of non-overlapping
    /// axis-aligned rectangles that cover the set exactly. Used for building footprints.
    /// Algorithm (greedy, deterministic): repeatedly take the largest rectangle that fits entirely inside the
    /// still-uncovered cells. Ties go to the more square rectangle (larger min side), then the one nearest the
    /// front (smaller Z), then the leftmost (smaller X), then the wider one. Lots are at most 16x12 cells, so
    /// brute force is cheap. Not always the theoretical minimum count, but it is close and stable.
    /// Output order = selection order (largest first).</summary>
    public static class RectangleDecomposer
    {
        public static List<CellRect> Decompose(LotLayout layout) => Decompose(layout, CellFunction.Building);

        public static List<CellRect> Decompose(LotLayout layout, CellFunction function)
        {
            if (layout == null) throw new ArgumentNullException(nameof(layout));
            return Decompose(layout.Width, layout.Depth, (x, z) => layout[x, z] == function);
        }

        /// <summary>Decompose the cells (x, z) of a width x depth grid for which include(x, z) is true.</summary>
        public static List<CellRect> Decompose(int width, int depth, Func<int, int, bool> include)
        {
            if (width <= 0 || depth <= 0) return new List<CellRect>();
            var free = new bool[width, depth];
            var remaining = 0;
            for (var z = 0; z < depth; z++)
                for (var x = 0; x < width; x++)
                    if (include(x, z)) { free[x, z] = true; remaining++; }

            var result = new List<CellRect>();
            while (remaining > 0)
            {
                var best = default(CellRect);
                var found = false;
                for (var z0 = 0; z0 < depth; z0++)
                    for (var x0 = 0; x0 < width; x0++)
                    {
                        if (!free[x0, z0]) continue;
                        // Grow widths row by row: maxW shrinks as rows are added.
                        var maxW = 0;
                        while (x0 + maxW < width && free[x0 + maxW, z0]) maxW++;
                        for (var z1 = z0; z1 < depth && maxW > 0; z1++)
                        {
                            if (z1 > z0)
                            {
                                var rowW = 0;
                                while (rowW < maxW && free[x0 + rowW, z1]) rowW++;
                                maxW = rowW;
                                if (maxW == 0) break;
                            }
                            var cand = new CellRect(x0, z0, maxW, z1 - z0 + 1);
                            if (!found || Better(cand, best)) { best = cand; found = true; }
                        }
                    }
                result.Add(best);
                for (var z = best.Z; z < best.MaxZ; z++)
                    for (var x = best.X; x < best.MaxX; x++) { free[x, z] = false; remaining--; }
            }
            return result;
        }

        /// <summary>Decompose and convert to metre rectangles in the lot's local frame.</summary>
        public static List<RectXZ> DecomposeMetres(LotLayout layout)
        {
            var cells = Decompose(layout);
            var list = new List<RectXZ>(cells.Count);
            foreach (var r in cells) list.Add(r.ToMetres());
            return list;
        }

        // Per (x0, z0, row span) only the widest rectangle is a candidate: a narrower one has a smaller area,
        // and area is the primary key, so the global best is always among the candidates.
        private static bool Better(CellRect a, CellRect b)
        {
            if (a.Area != b.Area) return a.Area > b.Area;
            int amin = System.Math.Min(a.Width, a.Depth), bmin = System.Math.Min(b.Width, b.Depth);
            if (amin != bmin) return amin > bmin;
            if (a.Z != b.Z) return a.Z < b.Z;
            if (a.X != b.X) return a.X < b.X;
            return a.Width > b.Width;
        }
    }
}
