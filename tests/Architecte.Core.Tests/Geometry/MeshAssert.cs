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
                Assert.True(System.Math.Abs(n.Length - 1f) < 1e-3f, $"{ctx} normal {i} not unit: {n}");
                var t = m.Tangents[i];
                var tv = new Vec3(t.X, t.Y, t.Z);
                Assert.True(System.Math.Abs(tv.Length - 1f) < 1e-3f, $"{ctx} tangent {i} not unit");
                Assert.True(System.Math.Abs(Vec3.Dot(tv, n)) < 1e-3f, $"{ctx} tangent {i} not perpendicular to normal");
                Assert.True(t.W == 1f || t.W == -1f, $"{ctx} tangent w {t.W}");
            }
            foreach (var sub in m.SubMeshes)
                for (var k = 0; k < sub.Count; k += 3)
                {
                    int a = sub[k], b = sub[k + 1], c = sub[k + 2];
                    var g = Vec3.Cross(m.Positions[b] - m.Positions[a], m.Positions[c] - m.Positions[a]);
                    if (g.Length < 1e-6f) continue; // degenerate (none expected, but harmless)
                    var d = Vec3.Dot(g.Normalized, m.Normals[a]);
                    Assert.True(d > 0.99f, $"{ctx} triangle {k / 3} winding disagrees with its normal (dot {d})");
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
                Assert.True(ok, $"{ctx} uv {uv} outside every atlas tile");
            }
            // All three corners of a triangle must sample the same tile (no seams across tiles).
            foreach (var sub in m.SubMeshes)
                for (var k = 0; k < sub.Count; k += 3)
                {
                    var ta = TileOf(regions, m.Uv0[sub[k]]);
                    var tb = TileOf(regions, m.Uv0[sub[k + 1]]);
                    var tc = TileOf(regions, m.Uv0[sub[k + 2]]);
                    Assert.True(ta.Exists(t => tb.Contains(t) && tc.Contains(t)), $"{ctx} triangle {k / 3} spans atlas tiles");
                }
        }

        private static List<int> TileOf(List<AtlasRegion> regions, Vec2 uv)
        {
            var l = new List<int>();
            for (var i = 0; i < regions.Count; i++)
            {
                var r = regions[i];
                if (uv.X >= r.U0 - 1e-5f && uv.X <= r.U1 + 1e-5f && uv.Y >= r.V0 - 1e-5f && uv.Y <= r.V1 + 1e-5f) l.Add(i);
            }
            return l;
        }

        public static void InsideLot(MeshData m, RectXZ lot, float maxHeight, string ctx = "")
        {
            foreach (var p in m.Positions)
            {
                Assert.True(p.X >= lot.MinX - 0.01f && p.X <= lot.MaxX + 0.01f && p.Z >= lot.MinZ - 0.01f && p.Z <= lot.MaxZ + 0.01f, $"{ctx} vertex {p} outside lot {lot}");
                Assert.True(p.Y >= -1e-4f, $"{ctx} vertex {p} below ground");
                Assert.True(p.Y <= maxHeight, $"{ctx} vertex {p} above max height {maxHeight}");
            }
        }

        /// <summary>No surface faces into a massing volume: a point just in front of every triangle is outside all volumes.</summary>
        public static void FacesPointOutOfVolumes(MeshData m, BuildingMassing massing, string ctx = "")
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
                        Assert.False(inside, $"{ctx} triangle at {(a + b + c) / 3f} n={n} faces into volume {f} [{v.BaseY}..{v.TopY}] ({v.Role})");
                    }
                }
        }
    }
}
