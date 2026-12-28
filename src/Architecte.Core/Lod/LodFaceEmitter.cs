using System;
using System.Collections.Generic;
using Architecte.Core.Geometry;
using Architecte.Core.Math;
using Architecte.Core.Textures;

namespace Architecte.Core.Lod
{
    /// <summary>How faces are cut into atlas-tile chunks.</summary>
    internal enum FaceTiling
    {
        /// <summary>LOD1: FarFacade chunks of 4 bays x 4 storeys (partial tiles at the end), roof tiles.</summary>
        Detailed,
        /// <summary>LOD2: fewest whole tiles stretched evenly within the stretch tolerance (window size stays
        /// roughly real), capped per axis; faces smaller than a squeezed tile get one partial tile.</summary>
        Fitted,
        /// <summary>LOD3 (and fallbacks): one tile stretched over each face.</summary>
        OneTilePerFace,
    }

    /// <summary>A span [A, B] along a face axis mapped to tile coordinates [S0, S1] (0..1, never wraps).</summary>
    internal readonly struct TileSegment
    {
        public readonly float A, B, S0, S1;
        public TileSegment(float a, float b, float s0, float s1) { A = a; B = b; S0 = s0; S1 = s1; }
    }

    /// <summary>Private quad/box emitter for LODs (deliberately independent of the mesh kit).
    /// Face frames: n = outward normal; t = cross(n, up) for walls (screen-right for a viewer outside, in
    /// Unity's left-handed space), b = up; roof: t = +X, b = +Z. Triangles are clockwise seen from outside.</summary>
    internal static class LodFaceEmitter
    {
        // Directions: 0 +X, 1 -X, 2 +Z, 3 -Z, 4 +Y. Each: (axis, sign) for n, t, b.
        private static readonly int[,] Frames =
        {
            // nAxis nSign tAxis tSign bAxis bSign
            { 0, +1, 2, +1, 1, +1 },
            { 0, -1, 2, -1, 1, +1 },
            { 2, +1, 0, -1, 1, +1 },
            { 2, -1, 0, +1, 1, +1 },
            { 1, +1, 0, +1, 2, +1 },
        };

        public const int DirCount = 5;

        private static Vec3 AxisVec(int axis, int sign) =>
            axis == 0 ? new Vec3(sign, 0, 0) : axis == 1 ? new Vec3(0, sign, 0) : new Vec3(0, 0, sign);

        private static float Comp(Vec3 v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;

        /// <summary>Emit all boxes' faces (no bottoms). With <paramref name="removeHidden"/>, face regions
        /// touching or inside another box (coplanar-adjacent walls, covered roofs, overlaps) are cut away.</summary>
        public static void EmitBoxes(MeshData mesh, IReadOnlyList<LodBox> boxes, IAtlasLayout atlas, FaceTiling tiling,
                                     MassingLodOptions opt, bool removeHidden)
        {
            var covers = new List<(float u0, float v0, float u1, float v1)>();
            for (var i = 0; i < boxes.Count; i++)
            {
                var box = boxes[i];
                if (box.IsEmpty(opt.Epsilon)) continue;
                for (var dir = 0; dir < DirCount; dir++)
                {
                    int na = Frames[dir, 0], ns = Frames[dir, 1], ta = Frames[dir, 2], ts = Frames[dir, 3], ba = Frames[dir, 4], bs = Frames[dir, 5];
                    // Face origin: on the face plane, at the minimum of t and b.
                    float ox = Pick(box, 0, na, ns, ta, ts, ba, bs), oy = Pick(box, 1, na, ns, ta, ts, ba, bs), oz = Pick(box, 2, na, ns, ta, ts, ba, bs);
                    var origin = new Vec3(ox, oy, oz);
                    float w = box.MaxAxis(ta) - box.MinAxis(ta);
                    float h = box.MaxAxis(ba) - box.MinAxis(ba);
                    if (w <= opt.Epsilon || h <= opt.Epsilon) continue;

                    covers.Clear();
                    if (removeHidden)
                    {
                        for (var j = 0; j < boxes.Count; j++)
                        {
                            if (j == i) continue;
                            var o = boxes[j];
                            if (o.IsEmpty(opt.Epsilon)) continue;
                            Project(o, origin, na, ns, out var n0, out var n1);
                            bool covering = n0 <= opt.Epsilon && n1 > opt.Epsilon;
                            // Coplanar same-facing duplicate (overlapping volumes): the lower index keeps its face.
                            bool duplicate = System.Math.Abs(n1) <= opt.Epsilon && n0 < -opt.Epsilon && j < i;
                            if (!covering && !duplicate) continue;
                            Project(o, origin, ta, ts, out var u0, out var u1);
                            Project(o, origin, ba, bs, out var v0, out var v1);
                            u0 = System.Math.Max(u0, 0); v0 = System.Math.Max(v0, 0);
                            u1 = System.Math.Min(u1, w); v1 = System.Math.Min(v1, h);
                            if (u1 - u0 <= opt.Epsilon || v1 - v0 <= opt.Epsilon) continue;
                            covers.Add((u0, v0, u1, v1));
                        }
                    }

                    var kind = dir == 4 ? SurfaceKind.Roof : SurfaceKind.FarFacade;
                    List<TileSegment> us, vs;
                    if (tiling == FaceTiling.OneTilePerFace)
                    {
                        us = new List<TileSegment> { new TileSegment(0, w, 0, 1) };
                        vs = new List<TileSegment> { new TileSegment(0, h, 0, 1) };
                    }
                    else if (tiling == FaceTiling.Fitted)
                    {
                        var tile = dir == 4 ? atlas.TileWorldSize(SurfaceKind.Roof) * opt.Lod1RoofTileScale : atlas.TileWorldSize(SurfaceKind.FarFacade);
                        us = DivideFit(w, tile.X, opt.Lod2StretchTolerance, opt.Lod2MaxTilesPerAxis);
                        vs = DivideFit(h, tile.Y, opt.Lod2StretchTolerance, opt.Lod2MaxTilesPerAxis);
                    }
                    else if (dir == 4)
                    {
                        var tile = atlas.TileWorldSize(SurfaceKind.Roof);
                        us = DivideStretch(w, tile.X * opt.Lod1RoofTileScale, opt.StretchTolerance);
                        vs = DivideStretch(h, tile.Y * opt.Lod1RoofTileScale, opt.StretchTolerance);
                    }
                    else
                    {
                        var tile = atlas.TileWorldSize(SurfaceKind.FarFacade);
                        // FarFacade = 4 bays x 4 storeys; bay width snapped so whole bays fill the face.
                        float bayNominal = tile.X / 4f;
                        int bays = System.Math.Max(1, (int)System.Math.Round(w / bayNominal));
                        us = DivideUnits(w, bays, 4);
                        int storeys = System.Math.Max(1, (int)System.Math.Round(h / box.StoreyHeight));
                        vs = DivideUnits(h, storeys, 4);
                    }

                    var frame = new Frame(origin, AxisVec(na, ns), AxisVec(ta, ts), AxisVec(ba, bs), atlas[kind]);
                    foreach (var vseg in vs)
                        foreach (var useg in us)
                            EmitChunk(mesh, frame, useg, vseg, covers, opt.Epsilon);
                }
            }
        }

        private static float Pick(LodBox b, int axis, int na, int ns, int ta, int ts, int ba, int bs)
        {
            if (axis == na) return ns > 0 ? b.MaxAxis(axis) : b.MinAxis(axis);
            if (axis == ta) return ts > 0 ? b.MinAxis(axis) : b.MaxAxis(axis);
            return bs > 0 ? b.MinAxis(axis) : b.MaxAxis(axis);
        }

        /// <summary>Extent of box o along a signed axis, relative to origin.</summary>
        private static void Project(LodBox o, Vec3 origin, int axis, int sign, out float lo, out float hi)
        {
            float c = Comp(origin, axis);
            if (sign > 0) { lo = o.MinAxis(axis) - c; hi = o.MaxAxis(axis) - c; }
            else { lo = c - o.MaxAxis(axis); hi = c - o.MinAxis(axis); }
        }

        /// <summary><paramref name="units"/> equal units (bays/storeys) grouped <paramref name="perTile"/> per
        /// tile; a trailing partial group maps to a partial tile (no wrapping, exact unit alignment).</summary>
        internal static List<TileSegment> DivideUnits(float length, int units, int perTile)
        {
            var list = new List<TileSegment>();
            float unit = length / units;
            for (var start = 0; start < units; start += perTile)
            {
                int n = System.Math.Min(perTile, units - start);
                float a = start * unit, b = start + n >= units ? length : (start + n) * unit;
                list.Add(new TileSegment(a, b, 0, n / (float)perTile));
            }
            return list;
        }

        /// <summary>Fewest whole tiles whose stretch stays &lt;= 1 + tolerance (so squeeze stays &gt;= ~1 - tolerance),
        /// capped at <paramref name="maxTiles"/> (the cap wins on huge faces). If even one tile would be squeezed
        /// below 1 - tolerance, one partial tile at true scale is used instead.</summary>
        internal static List<TileSegment> DivideFit(float length, float tile, float tolerance, int maxTiles)
        {
            var list = new List<TileSegment>();
            if (length < tile * (1f - tolerance)) { list.Add(new TileSegment(0, length, 0, length / tile)); return list; }
            int n = (int)System.Math.Ceiling(length / (tile * (1f + tolerance)) - 1e-4f);
            n = System.Math.Max(1, System.Math.Min(System.Math.Max(1, maxTiles), n));
            for (var i = 0; i < n; i++) list.Add(new TileSegment(length * i / n, i == n - 1 ? length : length * (i + 1) / n, 0, 1));
            return list;
        }

        /// <summary>Evenly stretched whole tiles if within tolerance, else whole tiles plus one partial tile.</summary>
        internal static List<TileSegment> DivideStretch(float length, float tile, float tolerance)
        {
            var list = new List<TileSegment>();
            int n = (int)System.Math.Round(length / tile);
            if (n >= 1 && System.Math.Abs(length / n / tile - 1f) <= tolerance)
            {
                for (var i = 0; i < n; i++) list.Add(new TileSegment(length * i / n, i == n - 1 ? length : length * (i + 1) / n, 0, 1));
                return list;
            }
            int full = (int)System.Math.Floor(length / tile);
            for (var i = 0; i < full; i++) list.Add(new TileSegment(i * tile, (i + 1) * tile, 0, 1));
            float rem = length - full * tile;
            if (rem > 1e-4f) list.Add(new TileSegment(full * tile, length, 0, System.Math.Min(1f, rem / tile)));
            else if (list.Count > 0) { var l = list[list.Count - 1]; list[list.Count - 1] = new TileSegment(l.A, length, l.S0, l.S1); }
            return list;
        }

        private readonly struct Frame
        {
            public readonly Vec3 Origin, N, T, B;
            public readonly AtlasRegion Region;
            public readonly Vec4 Tangent;
            public Frame(Vec3 origin, Vec3 n, Vec3 t, Vec3 b, AtlasRegion region)
            {
                Origin = origin; N = n; T = t; B = b; Region = region;
                // Unity: bitangent = cross(normal, tangent) * w; we want bitangent = direction of +v (= B).
                float w = Vec3.Dot(Vec3.Cross(n, t), b) >= 0 ? 1f : -1f;
                Tangent = new Vec4(t.X, t.Y, t.Z, w);
            }
        }

        private static void EmitChunk(MeshData mesh, Frame f, TileSegment us, TileSegment vs,
                                      List<(float u0, float v0, float u1, float v1)> covers, float eps)
        {
            // Covers overlapping this chunk's interior.
            List<(float u0, float v0, float u1, float v1)>? hits = null;
            foreach (var c in covers)
            {
                if (c.u1 <= us.A + eps || c.u0 >= us.B - eps || c.v1 <= vs.A + eps || c.v0 >= vs.B - eps) continue;
                (hits ??= new List<(float, float, float, float)>()).Add(c);
            }
            if (hits == null) { EmitQuad(mesh, f, us, vs, us.A, vs.A, us.B, vs.B); return; }

            // Compressed grid over the chunk; keep uncovered cells, greedily merged into rectangles.
            var ub = Breaks(us.A, us.B, hits, true, eps);
            var vb = Breaks(vs.A, vs.B, hits, false, eps);
            var open = new List<(float u0, float u1, float v0, float v1)>();
            var next = new List<(float u0, float u1, float v0, float v1)>();
            for (var r = 0; r + 1 < vb.Count; r++)
            {
                float v0 = vb[r], v1 = vb[r + 1], vc = (v0 + v1) * 0.5f;
                next.Clear();
                var c = 0;
                while (c + 1 < ub.Count)
                {
                    if (Covered(hits, (ub[c] + ub[c + 1]) * 0.5f, vc)) { c++; continue; }
                    var start = c;
                    while (c + 1 < ub.Count && !Covered(hits, (ub[c] + ub[c + 1]) * 0.5f, vc)) c++;
                    float ru0 = ub[start], ru1 = ub[c];
                    var idx = open.FindIndex(o => o.u0 == ru0 && o.u1 == ru1 && o.v1 == v0);
                    if (idx >= 0) { var o = open[idx]; open.RemoveAt(idx); next.Add((ru0, ru1, o.v0, v1)); }
                    else next.Add((ru0, ru1, v0, v1));
                }
                foreach (var o in open) EmitQuad(mesh, f, us, vs, o.u0, o.v0, o.u1, o.v1);
                open.Clear(); open.AddRange(next);
            }
            foreach (var o in open) EmitQuad(mesh, f, us, vs, o.u0, o.v0, o.u1, o.v1);
        }

        private static List<float> Breaks(float a, float b, List<(float u0, float v0, float u1, float v1)> hits, bool u, float eps)
        {
            var list = new List<float> { a, b };
            foreach (var h in hits)
            {
                float lo = u ? h.u0 : h.v0, hi = u ? h.u1 : h.v1;
                if (lo > a + eps && lo < b - eps) list.Add(lo);
                if (hi > a + eps && hi < b - eps) list.Add(hi);
            }
            list.Sort();
            var outList = new List<float>();
            foreach (var x in list) if (outList.Count == 0 || x - outList[outList.Count - 1] > eps) outList.Add(x);
            outList[outList.Count - 1] = b;
            return outList;
        }

        private static bool Covered(List<(float u0, float v0, float u1, float v1)> hits, float u, float v)
        {
            foreach (var h in hits) if (u > h.u0 && u < h.u1 && v > h.v0 && v < h.v1) return true;
            return false;
        }

        private static void EmitQuad(MeshData mesh, Frame f, TileSegment us, TileSegment vs, float u0, float v0, float u1, float v1)
        {
            int bl = Vert(mesh, f, us, vs, u0, v0);
            int br = Vert(mesh, f, us, vs, u1, v0);
            int tr = Vert(mesh, f, us, vs, u1, v1);
            int tl = Vert(mesh, f, us, vs, u0, v1);
            // t = screen-right and b = screen-up for a viewer outside, so BL -> TL -> TR is clockwise.
            mesh.AddTriangle(bl, tl, tr);
            mesh.AddTriangle(bl, tr, br);
        }

        private static int Vert(MeshData mesh, Frame f, TileSegment us, TileSegment vs, float u, float v)
        {
            var p = f.Origin + f.T * u + f.B * v;
            float s = us.S0 + (us.S1 - us.S0) * ((u - us.A) / (us.B - us.A));
            float t = vs.S0 + (vs.S1 - vs.S0) * ((v - vs.A) / (vs.B - vs.A));
            s = s < 0 ? 0 : s > 1 ? 1 : s;
            t = t < 0 ? 0 : t > 1 ? 1 : t;
            return mesh.AddVertex(p, f.N, f.Tangent, f.Region.Map(s, t), Rgba32.White);
        }

        /// <summary>Upward ground quad over an XZ rect with one stretched tile.</summary>
        public static void EmitGround(MeshData mesh, RectXZ r, float y, AtlasRegion region)
        {
            var f = new Frame(new Vec3(r.MinX, y, r.MinZ), Vec3.Up, new Vec3(1, 0, 0), new Vec3(0, 0, 1), region);
            var us = new TileSegment(0, r.Width, 0, 1);
            var vs = new TileSegment(0, r.Depth, 0, 1);
            EmitQuad(mesh, f, us, vs, 0, 0, r.Width, r.Depth);
        }
    }
}
