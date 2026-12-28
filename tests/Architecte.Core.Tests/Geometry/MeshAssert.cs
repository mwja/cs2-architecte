using System;
using System.Collections.Generic;
using Architecte.Core.Geometry;
using Architecte.Core.Massing;
using Architecte.Core.Math;
using Architecte.Core.Textures;

namespace Architecte.Core.Tests.Geometry
{
    /// <summary>Shared mesh invariants for kit and style tests.</summary>
    public static class MeshAssert
    {
        /// <summary>Normals/tangents unit, tangent ⟂ normal, w = ±1, winding: Cross(b-a, c-a) along the stored normal.</summary>
        public static void FrameAndWinding(MeshData m, string ctx = "")
        {
            m.Validate();
            for (var i = 0; i < m.VertexCount; i++)
            {
                var n = m.Normals[i];
                if (!(System.Math.Abs(n.Length - 1f) < 1e-3f)) Assert.Fail($"{ctx} normal {i} not unit: {n}");
                var t = m.Tangents[i];
                var tv = new Vec3(t.X, t.Y, t.Z);
                if (!(System.Math.Abs(tv.Length - 1f) < 1e-3f)) Assert.Fail($"{ctx} tangent {i} not unit");
                if (!(System.Math.Abs(Vec3.Dot(tv, n)) < 1e-3f)) Assert.Fail($"{ctx} tangent {i} not perpendicular to normal");
                if (!(t.W == 1f || t.W == -1f)) Assert.Fail($"{ctx} tangent w {t.W}");
            }
            foreach (var sub in m.SubMeshes)
                for (var k = 0; k < sub.Count; k += 3)
                {
                    int a = sub[k], b = sub[k + 1], c = sub[k + 2];
                    var g = Vec3.Cross(m.Positions[b] - m.Positions[a], m.Positions[c] - m.Positions[a]);
                    if (g.Length < 1e-6f) continue; // degenerate (none expected, but harmless)
                    var d = Vec3.Dot(g.Normalized, m.Normals[a]);
                    if (!(d > 0.99f)) Assert.Fail($"{ctx} triangle {k / 3} winding disagrees with its normal (dot {d})");
                }
        }

        public static void UvsInTiles(MeshData m, IAtlasLayout atlas, string ctx = "")
        {
            var regions = new List<AtlasRegion>();
            foreach (SurfaceKind k in Enum.GetValues(typeof(SurfaceKind))) regions.Add(atlas[k]);
            foreach (var uv in m.Uv0)
            {
                var ok = false;
                foreach (var r in regions)
                    if (uv.X >= r.U0 - 1e-5f && uv.X <= r.U1 + 1e-5f && uv.Y >= r.V0 - 1e-5f && uv.Y <= r.V1 + 1e-5f) { ok = true; break; }
                if (!(ok)) Assert.Fail($"{ctx} uv {uv} outside every atlas tile");
            }
            // All three corners of a triangle must sample the same tile (no seams across tiles).
            foreach (var sub in m.SubMeshes)
                for (var k = 0; k < sub.Count; k += 3)
                {
                    var ta = TileMask(regions, m.Uv0[sub[k]]);
                    var tb = TileMask(regions, m.Uv0[sub[k + 1]]);
                    var tc = TileMask(regions, m.Uv0[sub[k + 2]]);
                    if ((ta & tb & tc) == 0) Assert.Fail($"{ctx} triangle {k / 3} spans atlas tiles");
                }
        }

        private static int TileMask(List<AtlasRegion> regions, Vec2 uv)
        {
            var mask = 0;
            for (var i = 0; i < regions.Count; i++)
            {
                var r = regions[i];
                if (uv.X >= r.U0 - 1e-5f && uv.X <= r.U1 + 1e-5f && uv.Y >= r.V0 - 1e-5f && uv.Y <= r.V1 + 1e-5f) mask |= 1 << i;
            }
            return mask;
        }

        public static void InsideLot(MeshData m, RectXZ lot, float maxHeight, string ctx = "")
        {
            foreach (var p in m.Positions)
            {
                if (!(p.X >= lot.MinX - 0.01f && p.X <= lot.MaxX + 0.01f && p.Z >= lot.MinZ - 0.01f && p.Z <= lot.MaxZ + 0.01f)) Assert.Fail($"{ctx} vertex {p} outside lot {lot}");
                if (!(p.Y >= -1e-4f)) Assert.Fail($"{ctx} vertex {p} below ground");
                if (!(p.Y <= maxHeight)) Assert.Fail($"{ctx} vertex {p} above max height {maxHeight}");
            }
        }

        /// <summary>No surface faces into a massing volume: a point just in front of every triangle is outside all
        /// volumes, except within <paramref name="recess"/> metres of a volume's side walls, where LOD0 facade
        /// relief legitimately recesses openings (frame planes, reveals; deepest: doors at 0.45 m).</summary>
        public static void FacesPointOutOfVolumes(MeshData m, BuildingMassing massing, string ctx = "", float recess = 0.5f)
        {
            foreach (var sub in m.SubMeshes)
                for (var k = 0; k < sub.Count; k += 3)
                {
                    Vec3 a = m.Positions[sub[k]], b = m.Positions[sub[k + 1]], c = m.Positions[sub[k + 2]];
                    var n = Vec3.Cross(b - a, c - a).Normalized;
                    var p = (a + b + c) / 3f + n * 0.05f;
                    foreach (var v in massing.Volumes)
                    {
                        var f = v.Footprint;
                        var inside = p.X > f.MinX + 0.01f && p.X < f.MaxX - 0.01f && p.Z > f.MinZ + 0.01f && p.Z < f.MaxZ - 0.01f && p.Y > v.BaseY + 0.01f && p.Y < v.TopY - 0.01f;
                        if (inside)
                        {
                            // A recessed relief face lies itself inside this volume, near its walls; a hidden wall between
                            // touching volumes lies ON the boundary (depth 0) and is still reported.
                            var q = (a + b + c) / 3f;
                            var depth = System.Math.Min(System.Math.Min(q.X - f.MinX, f.MaxX - q.X), System.Math.Min(q.Z - f.MinZ, f.MaxZ - q.Z));
                            if (depth > 0.005f && depth < recess) inside = false;
                        }
                        if (inside) Assert.Fail($"{ctx} triangle at {(a + b + c) / 3f} n={n} faces into volume {f} [{v.BaseY}..{v.TopY}] ({v.Role})");
                    }
                }
        }
    }
}
