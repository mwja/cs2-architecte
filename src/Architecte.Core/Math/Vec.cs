using System;

namespace Architecte.Core.Math
{
    /// <summary>Minimal float vector types. The core deliberately avoids System.Numerics/Unity so it
    /// runs identically under Unity Mono (net48) and .NET 8 tests. Game layer converts to float3/Vector3.
    /// Coordinate convention (matches Unity/CS2): Y is up, X runs along the road frontage (lot width),
    /// Z runs from the road (z = 0, front) towards the back of the lot (lot depth). Units are metres.</summary>
    public readonly struct Vec2 : IEquatable<Vec2>
    {
        public readonly float X, Y;
        public Vec2(float x, float y) { X = x; Y = y; }
        public static Vec2 operator +(Vec2 a, Vec2 b) => new Vec2(a.X + b.X, a.Y + b.Y);
        public static Vec2 operator -(Vec2 a, Vec2 b) => new Vec2(a.X - b.X, a.Y - b.Y);
        public static Vec2 operator *(Vec2 a, float s) => new Vec2(a.X * s, a.Y * s);
        public bool Equals(Vec2 o) => X == o.X && Y == o.Y;
        public override bool Equals(object? obj) => obj is Vec2 v && Equals(v);
        public override int GetHashCode() => (X.GetHashCode() * 397) ^ Y.GetHashCode();
        public override string ToString() => $"({X:0.###}, {Y:0.###})";
    }

    public readonly struct Vec3 : IEquatable<Vec3>
    {
        public readonly float X, Y, Z;
        public Vec3(float x, float y, float z) { X = x; Y = y; Z = z; }
        public static readonly Vec3 Zero = new Vec3(0, 0, 0);
        public static readonly Vec3 Up = new Vec3(0, 1, 0);
        public static Vec3 operator +(Vec3 a, Vec3 b) => new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec3 operator -(Vec3 a, Vec3 b) => new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec3 operator -(Vec3 a) => new Vec3(-a.X, -a.Y, -a.Z);
        public static Vec3 operator *(Vec3 a, float s) => new Vec3(a.X * s, a.Y * s, a.Z * s);
        public static Vec3 operator /(Vec3 a, float s) => new Vec3(a.X / s, a.Y / s, a.Z / s);
        public static float Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static Vec3 Cross(Vec3 a, Vec3 b) => new Vec3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        public static Vec3 Min(Vec3 a, Vec3 b) => new Vec3(System.Math.Min(a.X, b.X), System.Math.Min(a.Y, b.Y), System.Math.Min(a.Z, b.Z));
        public static Vec3 Max(Vec3 a, Vec3 b) => new Vec3(System.Math.Max(a.X, b.X), System.Math.Max(a.Y, b.Y), System.Math.Max(a.Z, b.Z));
        public static Vec3 Lerp(Vec3 a, Vec3 b, float t) => a + (b - a) * t;
        public float Length => (float)System.Math.Sqrt(Dot(this, this));
        public Vec3 Normalized { get { var l = Length; return l > 1e-12f ? this / l : Zero; } }
        public bool Equals(Vec3 o) => X == o.X && Y == o.Y && Z == o.Z;
        public override bool Equals(object? obj) => obj is Vec3 v && Equals(v);
        public override int GetHashCode() => ((X.GetHashCode() * 397) ^ Y.GetHashCode()) * 397 ^ Z.GetHashCode();
        public override string ToString() => $"({X:0.###}, {Y:0.###}, {Z:0.###})";
    }

    public readonly struct Vec4 : IEquatable<Vec4>
    {
        public readonly float X, Y, Z, W;
        public Vec4(float x, float y, float z, float w) { X = x; Y = y; Z = z; W = w; }
        public bool Equals(Vec4 o) => X == o.X && Y == o.Y && Z == o.Z && W == o.W;
        public override bool Equals(object? obj) => obj is Vec4 v && Equals(v);
        public override int GetHashCode() => (((X.GetHashCode() * 397) ^ Y.GetHashCode()) * 397 ^ Z.GetHashCode()) * 397 ^ W.GetHashCode();
    }

    /// <summary>8-bit RGBA colour (vertex colours, texture pixels).</summary>
    public readonly struct Rgba32 : IEquatable<Rgba32>
    {
        public readonly byte R, G, B, A;
        public Rgba32(byte r, byte g, byte b, byte a = 255) { R = r; G = g; B = b; A = a; }
        public static readonly Rgba32 White = new Rgba32(255, 255, 255);
        public bool Equals(Rgba32 o) => R == o.R && G == o.G && B == o.B && A == o.A;
        public override bool Equals(object? obj) => obj is Rgba32 c && Equals(c);
        public override int GetHashCode() => (R << 24) | (G << 16) | (B << 8) | A;
        public override string ToString() => $"#{R:X2}{G:X2}{B:X2}{A:X2}";
    }

    /// <summary>Axis-aligned rectangle on the ground plane (X = width axis, Z = depth axis), metres.</summary>
    public readonly struct RectXZ : IEquatable<RectXZ>
    {
        public readonly float MinX, MinZ, MaxX, MaxZ;
        public RectXZ(float minX, float minZ, float maxX, float maxZ) { MinX = minX; MinZ = minZ; MaxX = maxX; MaxZ = maxZ; }
        public float Width => MaxX - MinX;
        public float Depth => MaxZ - MinZ;
        public float Area => Width * Depth;
        public RectXZ Inset(float d) => new RectXZ(MinX + d, MinZ + d, MaxX - d, MaxZ - d);
        public bool Equals(RectXZ o) => MinX == o.MinX && MinZ == o.MinZ && MaxX == o.MaxX && MaxZ == o.MaxZ;
        public override bool Equals(object? obj) => obj is RectXZ r && Equals(r);
        public override int GetHashCode() => (((MinX.GetHashCode() * 397) ^ MinZ.GetHashCode()) * 397 ^ MaxX.GetHashCode()) * 397 ^ MaxZ.GetHashCode();
        public override string ToString() => $"[{MinX:0.##},{MinZ:0.##} .. {MaxX:0.##},{MaxZ:0.##}]";
    }
}
