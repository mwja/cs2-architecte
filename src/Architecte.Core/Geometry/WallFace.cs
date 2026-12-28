using System.Collections.Generic;
using Architecte.Core.Math;

namespace Architecte.Core.Geometry
{
    /// <summary>Side of an axis-aligned footprint. Front faces the road (-Z).</summary>
    public enum FaceSide : byte { Front = 0, Right = 1, Back = 2, Left = 3 }

    /// <summary>One vertical side of an axis-aligned footprint. Local coordinates: u runs left to right as seen
    /// from outside (0..Length), y is world height, "outset" moves along the outward normal.</summary>
    public readonly struct WallFace
    {
        public readonly FaceSide Side;
        /// <summary>World point at u = 0 on the ground plane (y = 0).</summary>
        public readonly Vec3 Origin;
        /// <summary>Unit horizontal direction of increasing u.</summary>
        public readonly Vec3 U;
        /// <summary>Unit outward normal.</summary>
        public readonly Vec3 Normal;
        public readonly float Length;

        public WallFace(FaceSide side, Vec3 origin, Vec3 u, Vec3 normal, float length)
        {
            Side = side; Origin = origin; U = u; Normal = normal; Length = length;
        }

        /// <summary>Face of a rectangle. Seen from outside, u runs: Front +X, Right +Z, Back -X, Left -Z
        /// (left-handed, Y up), which makes Cross(up, U) the outward normal.</summary>
        public static WallFace Of(RectXZ r, FaceSide side)
        {
            switch (side)
            {
                case FaceSide.Front: return new WallFace(side, new Vec3(r.MinX, 0, r.MinZ), new Vec3(1, 0, 0), new Vec3(0, 0, -1), r.Width);
                case FaceSide.Right: return new WallFace(side, new Vec3(r.MaxX, 0, r.MinZ), new Vec3(0, 0, 1), new Vec3(1, 0, 0), r.Depth);
                case FaceSide.Back: return new WallFace(side, new Vec3(r.MaxX, 0, r.MaxZ), new Vec3(-1, 0, 0), new Vec3(0, 0, 1), r.Width);
                default: return new WallFace(side, new Vec3(r.MinX, 0, r.MaxZ), new Vec3(0, 0, -1), new Vec3(-1, 0, 0), r.Depth);
            }
        }

        public Vec3 Point(float u, float y, float outset = 0f)
            => new Vec3(Origin.X + U.X * u + Normal.X * outset, y, Origin.Z + U.Z * u + Normal.Z * outset);

        /// <summary>Plane coordinate (x for Left/Right, z for Front/Back).</summary>
        public float PlaneCoord => Side == FaceSide.Left || Side == FaceSide.Right ? Origin.X : Origin.Z;

        public float ProjectU(float x, float z) => (x - Origin.X) * U.X + (z - Origin.Z) * U.Z;
        public float ProjectN(float x, float z) => (x - Origin.X) * Normal.X + (z - Origin.Z) * Normal.Z;

        /// <summary>u-range and normal-range of a rectangle relative to this face.</summary>
        public void Project(RectXZ r, out float u0, out float u1, out float n0, out float n1)
        {
            float a = ProjectU(r.MinX, r.MinZ), b = ProjectU(r.MaxX, r.MaxZ);
            float c = ProjectN(r.MinX, r.MinZ), d = ProjectN(r.MaxX, r.MaxZ);
            u0 = System.Math.Min(a, b); u1 = System.Math.Max(a, b);
            n0 = System.Math.Min(c, d); n1 = System.Math.Max(c, d);
        }

        /// <summary>True if the face lies on the boundary of the given rectangle (e.g. the lot).</summary>
        public bool OnBoundaryOf(RectXZ lot, float eps = 1e-3f)
        {
            switch (Side)
            {
                case FaceSide.Front: return System.Math.Abs(Origin.Z - lot.MinZ) < eps;
                case FaceSide.Back: return System.Math.Abs(Origin.Z - lot.MaxZ) < eps;
                case FaceSide.Left: return System.Math.Abs(Origin.X - lot.MinX) < eps;
                default: return System.Math.Abs(Origin.X - lot.MaxX) < eps;
            }
        }
    }

    /// <summary>Closed 1D interval helpers.</summary>
    public static class Intervals
    {
        public const float Eps = 1e-3f;

        /// <summary>[lo, hi] minus the given intervals; result sorted, pieces shorter than Eps dropped.</summary>
        public static List<(float a, float b)> Subtract(float lo, float hi, IEnumerable<(float a, float b)> remove)
        {
            var result = new List<(float a, float b)>();
            if (hi - lo > Eps) result.Add((lo, hi));
            foreach (var r in remove)
            {
                if (r.b - r.a <= 0f) continue;
                var next = new List<(float a, float b)>(result.Count + 1);
                foreach (var p in result)
                {
                    if (r.b <= p.a + Eps || r.a >= p.b - Eps) { next.Add(p); continue; }
                    if (r.a - p.a > Eps) next.Add((p.a, r.a));
                    if (p.b - r.b > Eps) next.Add((r.b, p.b));
                }
                result = next;
            }
            result.Sort((x, y) => x.a.CompareTo(y.a));
            return result;
        }
    }

    /// <summary>Axis-aligned rectangle set operations on the ground plane.</summary>
    public static class RectOps
    {
        public const float Eps = 1e-3f;

        public static bool Overlaps(RectXZ a, RectXZ b, float eps = Eps)
            => a.MinX < b.MaxX - eps && b.MinX < a.MaxX - eps && a.MinZ < b.MaxZ - eps && b.MinZ < a.MaxZ - eps;

        public static bool ContainsPoint(RectXZ r, float x, float z, float eps = 0f)
            => x > r.MinX + eps && x < r.MaxX - eps && z > r.MinZ + eps && z < r.MaxZ - eps;

        public static bool Contains(RectXZ outer, RectXZ inner, float eps = Eps)
            => inner.MinX >= outer.MinX - eps && inner.MaxX <= outer.MaxX + eps && inner.MinZ >= outer.MinZ - eps && inner.MaxZ <= outer.MaxZ + eps;

        public static RectXZ Intersect(RectXZ a, RectXZ b)
            => new RectXZ(System.Math.Max(a.MinX, b.MinX), System.Math.Max(a.MinZ, b.MinZ), System.Math.Min(a.MaxX, b.MaxX), System.Math.Min(a.MaxZ, b.MaxZ));

        /// <summary>r minus all holes, as disjoint rectangles (guillotine split, deterministic order).</summary>
        public static List<RectXZ> Subtract(RectXZ r, IEnumerable<RectXZ> holes)
        {
            var pieces = new List<RectXZ> { r };
            foreach (var h in holes)
            {
                var next = new List<RectXZ>(pieces.Count + 3);
                foreach (var p in pieces)
                {
                    if (!Overlaps(p, h)) { next.Add(p); continue; }
                    var i = Intersect(p, h);
                    if (i.MinZ - p.MinZ > Eps) next.Add(new RectXZ(p.MinX, p.MinZ, p.MaxX, i.MinZ));
                    if (p.MaxZ - i.MaxZ > Eps) next.Add(new RectXZ(p.MinX, i.MaxZ, p.MaxX, p.MaxZ));
                    if (i.MinX - p.MinX > Eps) next.Add(new RectXZ(p.MinX, i.MinZ, i.MinX, i.MaxZ));
                    if (p.MaxX - i.MaxX > Eps) next.Add(new RectXZ(i.MaxX, i.MinZ, p.MaxX, i.MaxZ));
                }
                pieces = next;
            }
            return pieces;
        }

        /// <summary>Inset per side (positive = shrink).</summary>
        public static RectXZ Inset(RectXZ r, float left, float front, float right, float back)
            => new RectXZ(r.MinX + left, r.MinZ + front, r.MaxX - right, r.MaxZ - back);
    }
}
