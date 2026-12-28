using System;
using Architecte.Core.Massing;
using Architecte.Core.Math;

namespace Architecte.Core.Lod
{
    /// <summary>Axis-aligned box used by the LOD generator (a simplified <see cref="MassVolume"/>).
    /// Metres, Y up. <see cref="StoreyHeight"/> drives how FarFacade tiles line up with storeys.</summary>
    public readonly struct LodBox : IEquatable<LodBox>
    {
        public readonly float MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
        public readonly float StoreyHeight;

        public LodBox(float minX, float minY, float minZ, float maxX, float maxY, float maxZ, float storeyHeight = 3.2f)
        {
            MinX = minX; MinY = minY; MinZ = minZ; MaxX = maxX; MaxY = maxY; MaxZ = maxZ;
            StoreyHeight = storeyHeight > 0.5f ? storeyHeight : 3.2f;
        }

        public float Width => MaxX - MinX;
        public float Height => MaxY - MinY;
        public float Depth => MaxZ - MinZ;
        public float Volume => System.Math.Max(0, Width) * System.Math.Max(0, Height) * System.Math.Max(0, Depth);
        public RectXZ Footprint => new RectXZ(MinX, MinZ, MaxX, MaxZ);
        public Vec3 Min => new Vec3(MinX, MinY, MinZ);
        public Vec3 Max => new Vec3(MaxX, MaxY, MaxZ);
        public bool IsEmpty(float eps) => Width <= eps || Height <= eps || Depth <= eps;

        /// <summary>Min (axis 0=X, 1=Y, 2=Z).</summary>
        public float MinAxis(int axis) => axis == 0 ? MinX : axis == 1 ? MinY : MinZ;
        public float MaxAxis(int axis) => axis == 0 ? MaxX : axis == 1 ? MaxY : MaxZ;

        public static LodBox FromVolume(MassVolume v)
        {
            var fp = v.Footprint;
            var h = v.TopY - v.BaseY;
            float storey = v.Floors > 0 && h > 0 ? h / v.Floors : v.FloorHeight;
            return new LodBox(System.Math.Min(fp.MinX, fp.MaxX), System.Math.Min(v.BaseY, v.TopY), System.Math.Min(fp.MinZ, fp.MaxZ),
                              System.Math.Max(fp.MinX, fp.MaxX), System.Math.Max(v.BaseY, v.TopY), System.Math.Max(fp.MinZ, fp.MaxZ), storey);
        }

        /// <summary>Bounding box of both (storey height of the larger one).</summary>
        public static LodBox Union(LodBox a, LodBox b)
        {
            var s = a.Volume >= b.Volume ? a.StoreyHeight : b.StoreyHeight;
            return new LodBox(System.Math.Min(a.MinX, b.MinX), System.Math.Min(a.MinY, b.MinY), System.Math.Min(a.MinZ, b.MinZ),
                              System.Math.Max(a.MaxX, b.MaxX), System.Math.Max(a.MaxY, b.MaxY), System.Math.Max(a.MaxZ, b.MaxZ), s);
        }

        /// <summary>Intersection with an AABB (may be empty: check <see cref="IsEmpty"/>).</summary>
        public LodBox Clamp(Vec3 min, Vec3 max) =>
            new LodBox(System.Math.Max(MinX, min.X), System.Math.Max(MinY, min.Y), System.Math.Max(MinZ, min.Z),
                       System.Math.Min(MaxX, max.X), System.Math.Min(MaxY, max.Y), System.Math.Min(MaxZ, max.Z), StoreyHeight);

        public bool Equals(LodBox o) => MinX == o.MinX && MinY == o.MinY && MinZ == o.MinZ && MaxX == o.MaxX && MaxY == o.MaxY && MaxZ == o.MaxZ && StoreyHeight == o.StoreyHeight;
        public override bool Equals(object? obj) => obj is LodBox b && Equals(b);
        public override int GetHashCode() => ((MinX.GetHashCode() * 397 ^ MinY.GetHashCode()) * 397 ^ MinZ.GetHashCode()) * 397 ^ (MaxX.GetHashCode() * 31 + MaxY.GetHashCode() * 17 + MaxZ.GetHashCode());
        public override string ToString() => $"[{MinX:0.##},{MinY:0.##},{MinZ:0.##} .. {MaxX:0.##},{MaxY:0.##},{MaxZ:0.##}]";
    }
}
