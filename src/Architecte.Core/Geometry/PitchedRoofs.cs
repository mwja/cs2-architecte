using System.Collections.Generic;
using Architecte.Core.Math;
using Architecte.Core.Textures;

namespace Architecte.Core.Geometry
{
    /// <summary>Pitched roofs over an arbitrary rectilinear footprint (union of rectangles,
    /// L / U / O shapes with courtyards) without a straight skeleton: the footprint is covered by its maximal
    /// rectangles, each gets a hip (or gable-ended) roof of the SAME pitch and eaves height, and the visible roof is
    /// the upper envelope of those (z-buffer union). With equal pitch that envelope is exactly what a carpenter builds
    /// for wings that meet: hips on outer corners, valleys on inner corners. Overlapping faces are coplanar and use
    /// identical world-anchored UVs, so they do not flicker visibly. Each roof face is clipped convexly (min of planes)
    /// and cut on a world tile grid so atlas UVs never wrap. Ridges are capped at maxRise (flat deck above, like a
    /// truncated hip / mansard deck on very deep blocks).</summary>
    public static class PitchedRoofs
    {
        public sealed class Options
        {
            /// <summary>tan(pitch). 0.7 ~ 35 degrees.</summary>
            public float Slope = 0.7f;
            public float MaxRise = 5.5f;
            /// <summary>Eaves overhang beyond the walls (clipped to the lot).</summary>
            public float Overhang = 0.6f;
            /// <summary>Gable walls at free wing ends instead of hips.</summary>
            public bool Gables;
            public SurfaceKind Slopes = SurfaceKind.RoofPitched;
            public SurfaceKind Deck = SurfaceKind.Roof;
            public SurfaceKind GableWall = SurfaceKind.WallPlain;
            public SurfaceKind Soffit = SurfaceKind.Trim;
            /// <summary>Sides lying on the lot's left / right edge get a gable (party) wall instead of a slope, so the roof
            /// runs on into the neighbour's (Paris / Berlin street rows).</summary>
            public bool GableOnLotSides;
            /// <summary>Upper roof over the deck (mansard terrasson): tan(pitch), 0 = flat deck.</summary>
            public float UpperSlope;
            public float UpperMaxRise = 2f;
            /// <summary>Dormers on the slopes of free (non-party) faces, one per facade bay (MassingMesher).</summary>
            public bool Dormers;
            /// <summary>Most dormers per roof group (about 12 triangles each; LOD0 budget on very long lots).</summary>
            public int MaxDormers = 40;
            /// <summary>Chimney stacks on the party walls (lot sides) at the ridge line (MassingMesher).</summary>
            public bool Chimneys;

            public Options Clone() => (Options)MemberwiseClone();
        }

        private const float Eps = 1e-3f;

        private readonly struct Lin
        {
            public readonly float A, B, C; // h = A x + B z + C
            public Lin(float a, float b, float c) { A = a; B = b; C = c; }
            public float At(float x, float z) => A * x + B * z + C;
        }

        public static void Build(MeshBuilder mb, IReadOnlyList<RectXZ> footprint, float eaveY, RectXZ lot, Options o)
        {
            var max = MaximalRects(footprint);
            foreach (var r in max) BuildOne(mb, r, max, eaveY, lot, o);
            if (o.UpperSlope > 0f && o.Slope > 0f)
            {
                // the deck is the footprint eroded by the run of the lower slopes (per maximal rectangle); party sides
                // (gables) are not eroded
                var d = o.MaxRise / o.Slope;
                var upper = new List<RectXZ>();
                foreach (var r in max)
                {
                    bool l = o.GableOnLotSides && System.Math.Abs(r.MinX - lot.MinX) < 0.05f, rr = o.GableOnLotSides && System.Math.Abs(r.MaxX - lot.MaxX) < 0.05f;
                    var e = new RectXZ(r.MinX + (l ? 0f : d), r.MinZ + d, r.MaxX - (rr ? 0f : d), r.MaxZ - d);
                    if (e.Width > 0.3f && e.Depth > 0.3f) upper.Add(e);
                }
                if (upper.Count > 0)
                {
                    var uo = o.Clone();
                    uo.Slope = o.UpperSlope; uo.MaxRise = o.UpperMaxRise; uo.Overhang = 0f; uo.UpperSlope = 0f; uo.Gables = false;
                    Build(mb, upper, eaveY + o.MaxRise, lot, uo);
                }
            }
        }

        /// <summary>True if side s of r (0 front, 1 right, 2 back, 3 left) gets a slope.</summary>
        public static bool IsSloped(RectXZ r, int s, IReadOnlyList<RectXZ> all, RectXZ lot, Options o)
        {
            if (o.GableOnLotSides && ((s == 3 && System.Math.Abs(r.MinX - lot.MinX) < 0.05f) || (s == 1 && System.Math.Abs(r.MaxX - lot.MaxX) < 0.05f))) return false;
            var alongX = r.Width >= r.Depth;
            var end = alongX ? (s == 1 || s == 3) : (s == 0 || s == 2);
            return !(o.Gables && end && !EdgeCovered(r, s, all));
        }

        // ------------------------------------------------------------ one rectangle

        private static void BuildOne(MeshBuilder mb, RectXZ r, List<RectXZ> all, float y, RectXZ lot, Options o)
        {
            // sides: 0 front (-Z edge, inward +Z), 1 right (+X edge, inward -X), 2 back (+Z edge, inward -Z), 3 left (-X edge, inward +X)
            var sloped = new bool[4];
            for (var s = 0; s < 4; s++) sloped[s] = IsSloped(r, s, all, lot, o);
            var k = o.Slope;
            var planes = new List<Lin>();
            var sideOf = new List<int>();
            for (var s = 0; s < 4; s++)
            {
                if (!sloped[s]) continue;
                planes.Add(SidePlane(r, s, y, k));
                sideOf.Add(s);
            }
            var cap = new Lin(0, 0, y + o.MaxRise);
            var e = new RectXZ(System.Math.Max(lot.MinX, r.MinX - o.Overhang), System.Math.Max(lot.MinZ, r.MinZ - o.Overhang),
                               System.Math.Min(lot.MaxX, r.MaxX + o.Overhang), System.Math.Min(lot.MaxZ, r.MaxZ + o.Overhang));
            var tile = mb.Atlas.TileWorldSize(o.Slopes);
            var overhang = new List<RectXZ>();
            foreach (var band in new[]
            {
                new RectXZ(e.MinX, e.MinZ, e.MaxX, r.MinZ), new RectXZ(e.MinX, r.MaxZ, e.MaxX, e.MaxZ),
                new RectXZ(e.MinX, r.MinZ, r.MinX, r.MaxZ), new RectXZ(r.MaxX, r.MinZ, e.MaxX, r.MaxZ),
            })
            {
                if (band.Width <= Eps || band.Depth <= Eps) continue;
                foreach (var p in RectOps.Subtract(band, all)) if (p.Width > Eps && p.Depth > Eps) overhang.Add(p);
            }
            for (var i = 0; i < planes.Count; i++)
            {
                var poly = RectPoly(e);
                for (var j = 0; j < planes.Count && poly.Count >= 3; j++)
                    if (j != i) poly = Clip(poly, Diff(planes[i], planes[j]));
                if (poly.Count >= 3) poly = Clip(poly, Diff(planes[i], cap));
                if (poly.Count < 3) continue;
                // over the rectangle itself, then the eaves overhang only where it lies outside the whole footprint (an
                // overhang over a neighbouring wing would hang inside that wing, below its roof)
                var inner = ClipRect(poly, r);
                if (inner.Count >= 3) EmitSlope(mb, inner, planes[i], r, sideOf[i], y, k, tile, o.Slopes);
                foreach (var piece in overhang)
                {
                    var c = ClipRect(poly, piece);
                    if (c.Count < 3) continue;
                    EmitSlope(mb, c, planes[i], r, sideOf[i], y, k, tile, o.Slopes);
                    // soffit, seen from below; kept 6 cm off the wall line (it faces down towards the wall)
                    var sc = ClipRect(c, new RectXZ(piece.MinX + (Near(piece.MinX, r.MaxX) ? 0.06f : 0f), piece.MinZ + (Near(piece.MinZ, r.MaxZ) ? 0.06f : 0f),
                        piece.MaxX - (Near(piece.MaxX, r.MinX) ? 0.06f : 0f), piece.MaxZ - (Near(piece.MaxZ, r.MinZ) ? 0.06f : 0f)));
                    if (sc.Count >= 3) EmitFlat(mb, sc, planes[i], o.Soffit, down: true, lift: -0.02f);
                }
            }
            // flat deck where every slope is above the cap
            var deck = RectPoly(e);
            foreach (var p in planes) { if (deck.Count < 3) break; deck = Clip(deck, Diff(cap, p)); }
            if (deck.Count >= 3 && o.UpperSlope <= 0f) EmitDeck(mb, deck, y + o.MaxRise, o.Deck);
            // gable walls
            for (var s = 0; s < 4; s++)
                if (!sloped[s]) EmitGable(mb, r, s, y, planes, cap, o);
        }

        private static Lin SidePlane(RectXZ r, int s, float y, float k)
        {
            switch (s)
            {
                case 0: return new Lin(0, k, y - k * r.MinZ);   // d = z - minZ
                case 1: return new Lin(-k, 0, y + k * r.MaxX);  // d = maxX - x
                case 2: return new Lin(0, -k, y + k * r.MaxZ);  // d = maxZ - z
                default: return new Lin(k, 0, y - k * r.MinX);  // d = x - minX
            }
        }

        /// <summary>Linear function whose sign is -(inward distance) to side s (so f <= 0 keeps the inside).</summary>
        private static Lin SideDist(RectXZ r, int s, float sign)
        {
            // returns f = sign * d ; Clip keeps f <= 0
            switch (s)
            {
                case 0: return new Lin(0, sign, -sign * r.MinZ);
                case 1: return new Lin(-sign, 0, sign * r.MaxX);
                case 2: return new Lin(0, -sign, sign * r.MaxZ);
                default: return new Lin(sign, 0, -sign * r.MinX);
            }
        }

        private static Lin Diff(Lin a, Lin b) => new Lin(a.A - b.A, a.B - b.B, a.C - b.C);

        private static bool EdgeCovered(RectXZ r, int s, IReadOnlyList<RectXZ> all)
        {
            float x0, x1, z0, z1;
            switch (s)
            {
                case 0: x0 = r.MinX; x1 = r.MaxX; z0 = z1 = r.MinZ; break;
                case 2: x0 = r.MinX; x1 = r.MaxX; z0 = z1 = r.MaxZ; break;
                case 1: x0 = x1 = r.MaxX; z0 = r.MinZ; z1 = r.MaxZ; break;
                default: x0 = x1 = r.MinX; z0 = r.MinZ; z1 = r.MaxZ; break;
            }
            foreach (var o in all)
            {
                if (o.Equals(r) || !RectOps.Overlaps(o, r)) continue;
                if (In(x0, o.MinX, o.MaxX) && In(x1, o.MinX, o.MaxX) && In(z0, o.MinZ, o.MaxZ) && In(z1, o.MinZ, o.MaxZ)) return true;
            }
            return false;
        }

        private static bool In(float v, float a, float b) => v >= a - Eps && v <= b + Eps;

        // ------------------------------------------------------------ emitters

        private static void EmitSlope(MeshBuilder mb, List<Vec2> poly, Lin pl, RectXZ r, int side, float y, float k, Vec2 tile, SurfaceKind kind)
        {
            // u: world coordinate along the eave (right-hand seen from outside), v: slope distance from the wall line
            var slopeLen = (float)System.Math.Sqrt(1 + k * k);
            Vec2 uDir; Lin dist;
            switch (side)
            {
                case 0: uDir = new Vec2(1, 0); dist = new Lin(0, 1, -r.MinZ); break;
                case 1: uDir = new Vec2(0, 1); dist = new Lin(-1, 0, r.MaxX); break;
                case 2: uDir = new Vec2(-1, 0); dist = new Lin(0, -1, r.MaxZ); break;
                default: uDir = new Vec2(0, -1); dist = new Lin(1, 0, -r.MinX); break;
            }
            float umin = float.MaxValue, umax = float.MinValue, vmin = float.MaxValue, vmax = float.MinValue;
            foreach (var p in poly)
            {
                var u = p.X * uDir.X + p.Y * uDir.Y; var v = dist.At(p.X, p.Y) * slopeLen;
                if (u < umin) umin = u; if (u > umax) umax = u; if (v < vmin) vmin = v; if (v > vmax) vmax = v;
            }
            int i0 = (int)System.Math.Floor(umin / tile.X + Eps), i1 = (int)System.Math.Ceiling(umax / tile.X - Eps);
            int j0 = (int)System.Math.Floor(vmin / tile.Y + Eps), j1 = (int)System.Math.Ceiling(vmax / tile.Y - Eps);
            for (var i = i0; i < i1; i++)
                for (var j = j0; j < j1; j++)
                {
                    var c = poly;
                    // u >= i*tx  ->  -(u) + i*tx <= 0
                    c = Clip(c, new Lin(-uDir.X, -uDir.Y, i * tile.X));
                    c = Clip(c, new Lin(uDir.X, uDir.Y, -(i + 1) * tile.X));
                    c = Clip(c, new Lin(-dist.A * slopeLen, -dist.B * slopeLen, -dist.C * slopeLen + j * tile.Y));
                    c = Clip(c, new Lin(dist.A * slopeLen, dist.B * slopeLen, dist.C * slopeLen - (j + 1) * tile.Y));
                    if (c.Count < 3) continue;
                    var pts = new Vec3[c.Count]; var st = new Vec2[c.Count];
                    for (var n = 0; n < c.Count; n++)
                    {
                        var p = c[n];
                        pts[n] = new Vec3(p.X, pl.At(p.X, p.Y), p.Y);
                        st[n] = new Vec2((p.X * uDir.X + p.Y * uDir.Y) / tile.X - i, dist.At(p.X, p.Y) * slopeLen / tile.Y - j);
                    }
                    Fan(mb, pts, st, kind, up: true);
                }
        }

        private static void EmitDeck(MeshBuilder mb, List<Vec2> poly, float y, SurfaceKind kind)
        {
            var tile = mb.Atlas.TileWorldSize(kind);
            float xmin = float.MaxValue, xmax = float.MinValue, zmin = float.MaxValue, zmax = float.MinValue;
            foreach (var p in poly) { xmin = System.Math.Min(xmin, p.X); xmax = System.Math.Max(xmax, p.X); zmin = System.Math.Min(zmin, p.Y); zmax = System.Math.Max(zmax, p.Y); }
            for (var i = (int)System.Math.Floor(xmin / tile.X + Eps); i < (int)System.Math.Ceiling(xmax / tile.X - Eps); i++)
                for (var j = (int)System.Math.Floor(zmin / tile.Y + Eps); j < (int)System.Math.Ceiling(zmax / tile.Y - Eps); j++)
                {
                    var c = Clip(poly, new Lin(-1, 0, i * tile.X));
                    c = Clip(c, new Lin(1, 0, -(i + 1) * tile.X));
                    c = Clip(c, new Lin(0, -1, j * tile.Y));
                    c = Clip(c, new Lin(0, 1, -(j + 1) * tile.Y));
                    if (c.Count < 3) continue;
                    var pts = new Vec3[c.Count]; var st = new Vec2[c.Count];
                    for (var n = 0; n < c.Count; n++) { pts[n] = new Vec3(c[n].X, y, c[n].Y); st[n] = new Vec2(c[n].X / tile.X - i, c[n].Y / tile.Y - j); }
                    Fan(mb, pts, st, kind, up: true);
                }
        }

        private static void EmitFlat(MeshBuilder mb, List<Vec2> poly, Lin pl, SurfaceKind kind, bool down, float lift)
        {
            var pts = new Vec3[poly.Count]; var st = new Vec2[poly.Count];
            for (var n = 0; n < poly.Count; n++) { pts[n] = new Vec3(poly[n].X, pl.At(poly[n].X, poly[n].Y) + lift, poly[n].Y); st[n] = new Vec2(0.5f, 0.5f); }
            Fan(mb, pts, st, kind, up: !down);
        }

        private static void EmitGable(MeshBuilder mb, RectXZ r, int s, float y, List<Lin> planes, Lin cap, Options o)
        {
            Vec2 a, b; // a -> b runs left to right seen from outside
            switch (s)
            {
                case 0: a = new Vec2(r.MinX, r.MinZ); b = new Vec2(r.MaxX, r.MinZ); break;
                case 1: a = new Vec2(r.MaxX, r.MinZ); b = new Vec2(r.MaxX, r.MaxZ); break;
                case 2: a = new Vec2(r.MaxX, r.MaxZ); b = new Vec2(r.MinX, r.MaxZ); break;
                default: a = new Vec2(r.MinX, r.MaxZ); b = new Vec2(r.MinX, r.MinZ); break;
            }
            var fns = new List<Lin>(planes) { cap };
            var ts = new List<float> { 0f, 1f };
            for (var i = 0; i < fns.Count; i++)
                for (var j = i + 1; j < fns.Count; j++)
                {
                    float fa = fns[i].At(a.X, a.Y) - fns[j].At(a.X, a.Y), fb = fns[i].At(b.X, b.Y) - fns[j].At(b.X, b.Y);
                    if (System.Math.Abs(fa - fb) > 1e-6f) { var t = fa / (fa - fb); if (t > Eps && t < 1 - Eps) ts.Add(t); }
                }
            ts.Sort();
            float H(float t) { var x = a.X + (b.X - a.X) * t; var z = a.Y + (b.Y - a.Y) * t; var h = float.MaxValue; foreach (var f in fns) h = System.Math.Min(h, f.At(x, z)); return System.Math.Max(h, y); }
            var top = new List<Vec3>(); var tst = new List<Vec2>();
            foreach (var t in ts)
            {
                var h = H(t);
                top.Add(new Vec3(a.X + (b.X - a.X) * t, h, a.Y + (b.Y - a.Y) * t));
                tst.Add(new Vec2(t, (h - y) / System.Math.Max(0.1f, o.MaxRise)));
            }
            // polygon: a@eave, profile..., b@eave (profile starts/ends at eave height)
            var pts = new List<Vec3> { new Vec3(a.X, y, a.Y) }; var st = new List<Vec2> { new Vec2(0, 0) };
            pts.AddRange(top); st.AddRange(tst);
            pts.Add(new Vec3(b.X, y, b.Y)); st.Add(new Vec2(1, 0));
            // fan from the bottom midpoint (polygon is star-shaped from there)
            var mid = new Vec3((a.X + b.X) * 0.5f, y, (a.Y + b.Y) * 0.5f);
            var outward = s == 0 ? new Vec3(0, 0, -1) : s == 1 ? new Vec3(1, 0, 0) : s == 2 ? new Vec3(0, 0, 1) : new Vec3(-1, 0, 0);
            for (var n = 0; n + 1 < pts.Count; n++)
            {
                if (System.Math.Abs(pts[n].Y - y) < Eps && System.Math.Abs(pts[n + 1].Y - y) < Eps) continue;
                Tri(mb, mid, pts[n], pts[n + 1], new Vec2(0.5f, 0), st[n], st[n + 1], o.GableWall, outward);
            }
        }

        private static void Fan(MeshBuilder mb, Vec3[] p, Vec2[] st, SurfaceKind kind, bool up)
        {
            for (var n = 1; n + 1 < p.Length; n++)
                Tri(mb, p[0], p[n], p[n + 1], st[0], st[n], st[n + 1], kind, up ? Vec3.Up : -Vec3.Up);
        }

        private static void Tri(MeshBuilder mb, Vec3 a, Vec3 b, Vec3 c, Vec2 sa, Vec2 sb, Vec2 sc, SurfaceKind kind, Vec3 facing)
        {
            var n = Vec3.Cross(b - a, c - a);
            if (n.Length < 1e-6f) return;
            if (Vec3.Dot(n, facing) >= 0) mb.AddTriangle(a, b, c, kind, sa, sb, sc);
            else mb.AddTriangle(a, c, b, kind, sa, sc, sb);
        }

        // ------------------------------------------------------------ polygon helpers

        private static bool Near(float a, float b) => System.Math.Abs(a - b) < Eps;

        private static List<Vec2> ClipRect(List<Vec2> poly, RectXZ q)
        {
            var c = Clip(poly, new Lin(-1, 0, q.MinX));
            c = Clip(c, new Lin(1, 0, -q.MaxX));
            c = Clip(c, new Lin(0, -1, q.MinZ));
            return Clip(c, new Lin(0, 1, -q.MaxZ));
        }

        private static List<Vec2> RectPoly(RectXZ r) => new List<Vec2> { new Vec2(r.MinX, r.MinZ), new Vec2(r.MaxX, r.MinZ), new Vec2(r.MaxX, r.MaxZ), new Vec2(r.MinX, r.MaxZ) };

        /// <summary>Sutherland-Hodgman: keeps f(x, z) <= 0.</summary>
        private static List<Vec2> Clip(List<Vec2> poly, Lin f)
        {
            var res = new List<Vec2>(poly.Count + 2);
            for (var i = 0; i < poly.Count; i++)
            {
                var p = poly[i]; var q = poly[(i + 1) % poly.Count];
                float fp = f.At(p.X, p.Y), fq = f.At(q.X, q.Y);
                bool ip = fp <= 1e-5f, iq = fq <= 1e-5f;
                if (ip) res.Add(p);
                if (ip != iq) { var t = fp / (fp - fq); res.Add(new Vec2(p.X + (q.X - p.X) * t, p.Y + (q.Y - p.Y) * t)); }
            }
            return res;
        }

        // ------------------------------------------------------------ maximal rectangles

        /// <summary>All maximal axis-aligned rectangles inside the union of the given rectangles (compressed grid).</summary>
        public static List<RectXZ> MaximalRects(IReadOnlyList<RectXZ> rects)
        {
            var xs = new List<float>(); var zs = new List<float>();
            foreach (var r in rects) { AddU(xs, r.MinX); AddU(xs, r.MaxX); AddU(zs, r.MinZ); AddU(zs, r.MaxZ); }
            xs.Sort(); zs.Sort();
            int nx = xs.Count - 1, nz = zs.Count - 1;
            var occ = new bool[nx, nz];
            for (var i = 0; i < nx; i++)
                for (var j = 0; j < nz; j++)
                {
                    float cx = (xs[i] + xs[i + 1]) * 0.5f, cz = (zs[j] + zs[j + 1]) * 0.5f;
                    foreach (var r in rects) if (cx > r.MinX && cx < r.MaxX && cz > r.MinZ && cz < r.MaxZ) { occ[i, j] = true; break; }
                }
            bool Full(int i0, int i1, int j0, int j1)
            {
                if (i0 < 0 || j0 < 0 || i1 > nx || j1 > nz) return false;
                for (var i = i0; i < i1; i++) for (var j = j0; j < j1; j++) if (!occ[i, j]) return false;
                return true;
            }
            var res = new List<RectXZ>();
            for (var i0 = 0; i0 < nx; i0++)
                for (var j0 = 0; j0 < nz; j0++)
                {
                    if (!occ[i0, j0]) continue;
                    for (var i1 = i0 + 1; i1 <= nx; i1++)
                    {
                        if (!Full(i0, i1, j0, j0 + 1)) break;
                        for (var j1 = j0 + 1; j1 <= nz; j1++)
                        {
                            if (!Full(i0, i1, j0, j1)) break;
                            if (Full(i0 - 1, i1, j0, j1) || Full(i0, i1 + 1, j0, j1) || Full(i0, i1, j0 - 1, j1) || Full(i0, i1, j0, j1 + 1)) continue;
                            res.Add(new RectXZ(xs[i0], zs[j0], xs[i1], zs[j1]));
                        }
                    }
                }
            return res;
        }

        private static void AddU(List<float> l, float v) { foreach (var e in l) if (System.Math.Abs(e - v) < Eps) return; l.Add(v); }
    }
}
