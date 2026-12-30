using System.Collections.Generic;
using Architecte.Core.Geometry;
using Architecte.Core.Layout;
using Architecte.Core.Massing;
using Architecte.Core.Math;
using Architecte.Core.Textures;

namespace Architecte.Core.Styles
{
    /// <summary>Per-style knobs for turning massing into a mesh.</summary>
    public sealed class MesherOptions
    {
        public bool Cornice { get; set; } = true;
        public float CorniceHeight { get; set; } = 0.5f;
        public float CorniceOutset { get; set; } = 0.18f;
        /// <summary>Slab band above the ground storey of shop/office facades.</summary>
        public bool SlabBand { get; set; } = true;
        public float SlabBandHeight { get; set; } = 0.35f;
        public float SlabBandOutset { get; set; } = 0.12f;
        public float ParapetHeight { get; set; } = 0.9f;
        public float ParapetThickness { get; set; } = 0.25f;
        public float RailingHeight { get; set; } = 1.05f;
        public float RailingThickness { get; set; } = 0.08f;
        /// <summary>Ground surfaces are lifted this much above y = 0 (no z-fighting with terrain).</summary>
        public float GroundHeight { get; set; } = 0.05f;
        /// <summary>Surface under leftover parts of Building cells and Empty cells.</summary>
        public SurfaceKind LeftoverGround { get; set; } = SurfaceKind.Paving;
        /// <summary>Openings of the texture theme. Null = flat painted facades (no relief, no glass submesh).</summary>
        public FacadeOpenings? Openings { get; set; }
        /// <summary>The roof cornice crowns the parapet (its top level with the parapet top) instead of sitting under the
        /// roof line (historic main-street fronts). Only volumes with a parapet roof.</summary>
        public bool CorniceOnParapet { get; set; }
        /// <summary>Tile t-range (of the Trim tile) shown on the top faces of bands and parapet caps.</summary>
        public float TrimTopT0 { get; set; } = 0f;
        public float BandTopT1 { get; set; } = 0.25f;
        public float CapT1 { get; set; } = 0.5f;
        /// <summary>LOD0 facade relief (recessed openings, glass submesh, sills, extras).</summary>
        public ReliefOptions Relief { get; set; } = new ReliefOptions();
        /// <summary>Union pitched roofs (<see cref="RoofIds.HipUnion"/> / <see cref="RoofIds.GableUnion"/>): pitch, cap,
        /// overhang, mansard upper roof, dormers. Null = defaults (35 degrees, 5.5 m cap, 0.6 m overhang).</summary>
        public PitchedRoofs.Options? Pitched { get; set; }
    }

    /// <summary>Shared mesh code for all styles: walls (facade grid), trims, roofs and lot ground from a
    /// <see cref="BuildingMassing"/> whose volumes use <see cref="FacadeSpec"/> ids and <see cref="RoofIds"/>.
    /// Hidden surfaces are not emitted: wall parts touching neighbouring volumes and roof parts under
    /// volumes standing on them are cut away (so no internal faces, no coplanar overdraw).</summary>
    public static class MassingMesher
    {
        private const float Eps = 1e-3f;

        public static MeshData Build(BuildingMassing massing, LotLayout layout, IAtlasLayout atlas, MesherOptions? options = null)
        {
            var o = options ?? new MesherOptions();
            var mb = new MeshBuilder(atlas);
            var vols = massing.Volumes;
            var lot = layout.Bounds;
            var relief = o.Openings != null && o.Relief.Enabled ? new ReliefContext(o.Openings, o.Relief, lot) : null;
            if (relief != null) relief.InsideVolume = p => InsideAnyVolume(vols, p);
            // Walls in two passes so the relief / glass budgets go to street faces first (fronts and lot-edge faces,
            // base volumes first), then to courtyard and inner faces; roofs after.
            for (var pass = 0; pass < 2; pass++)
                for (var i = 0; i < vols.Count; i++)
                    if (!Degenerate(vols[i])) BuildWalls(mb, vols, i, lot, o, relief, streetPass: pass == 0);
            var union = BuildUnionRoofs(mb, vols, lot, o);
            for (var i = 0; i < vols.Count; i++)
                if (!Degenerate(vols[i]) && (union == null || !union.Contains(vols[i]))) BuildRoof(mb, vols, i, lot, o);
            BuildGround(mb, massing, layout, o);
            return mb.Mesh;
        }

        /// <summary>Volumes with a union roof id and nothing standing on them, grouped by eaves height: each group gets one
        /// pitched roof over the union of its footprints (<see cref="PitchedRoofs"/>), plus the cornice, dormers and
        /// chimneys. Returns the volumes done (null when there are none: older styles never get here).</summary>
        private static HashSet<MassVolume>? BuildUnionRoofs(MeshBuilder mb, List<MassVolume> vols, RectXZ lot, MesherOptions o)
        {
            HashSet<MassVolume>? done = null;
            foreach (var gable in new[] { false, true })
            {
                var id = gable ? RoofIds.GableUnion : RoofIds.HipUnion;
                var cand = new List<MassVolume>();
                foreach (var v in vols)
                {
                    if (v.Roof != id || Degenerate(v)) continue;
                    var covered = false;
                    foreach (var w in vols) if (!ReferenceEquals(w, v) && System.Math.Abs(w.BaseY - v.TopY) < Eps && RectOps.Overlaps(w.Footprint, v.Footprint)) covered = true;
                    if (!covered) cand.Add(v);
                }
                while (cand.Count > 0)
                {
                    var y = cand[0].TopY;
                    var group = new List<MassVolume>();
                    for (var i = cand.Count - 1; i >= 0; i--)
                        if (System.Math.Abs(cand[i].TopY - y) < 0.05f) { group.Add(cand[i]); cand.RemoveAt(i); }
                    group.Reverse();
                    done ??= new HashSet<MassVolume>();
                    foreach (var v in group) done.Add(v);
                    var po = (o.Pitched ?? new PitchedRoofs.Options()).Clone();
                    po.Gables = gable;
                    var rects = new List<RectXZ>();
                    foreach (var v in group) rects.Add(v.Footprint);
                    PitchedRoofs.Build(mb, rects, y, lot, po);
                    foreach (var v in group)
                        if (o.Cornice && v.Floors >= 1) AddBandsAround(mb, vols, vols.IndexOf(v), lot, v.TopY - o.CorniceHeight, v.TopY, o.CorniceOutset, o);
                    // dormers: street fronts first, then the other faces, up to the budget
                    var budget = po.MaxDormers;
                    if (po.Dormers && o.Openings != null)
                        foreach (var fronts in new[] { true, false })
                            foreach (var v in group) AddDormers(mb, vols, vols.IndexOf(v), rects, lot, po, o.Openings, fronts, ref budget);
                    if (po.Chimneys) AddChimneys(mb, group, y, lot, po);
                }
            }
            return done;
        }

        /// <summary>One dormer per facade bay on the slopes of free faces (not on party walls), centred on the window
        /// columns below: a window front set back from the eaves, cheeks and a small gabled cap in the slope material
        /// with a pediment in trim. Bays too close to a hip or valley (the dormer would cut the neighbouring slope) are
        /// skipped.</summary>
        private static void AddDormers(MeshBuilder mb, List<MassVolume> vols, int self, List<RectXZ> group, RectXZ lot, PitchedRoofs.Options po, FacadeOpenings openings, bool fronts, ref int budget)
        {
            var v = vols[self];
            var win = openings[SurfaceKind.WallWindowed];
            if (win == null || po.Slope < 1f) return;
            var tile = mb.Atlas.TileWorldSize(SurfaceKind.WallWindowed);
            float k = po.Slope, y = v.TopY;
            float hw = win.Rect.Width * tile.X * 0.5f + 0.18f;          // half width of the dormer
            float e = 0.3f;                                               // front set back from the eaves line
            float y0 = y + e * k;                                         // roof surface at the dormer front
            float y1 = System.Math.Min(y0 + 1.75f, y + po.MaxRise - 0.55f); // window head
            if (y1 - y0 < 1.0f) return;
            float rr = hw * 0.6f;                                         // cap rise
            float dEave = (y1 - y) / k, dRidge = System.Math.Min((y1 + rr - y) / k, po.MaxRise / k);
            float m = dRidge + 0.15f;                                     // clearance to hips and valleys
            var max = PitchedRoofs.MaximalRects(group);
            for (var s = 0; s < 4; s++)
            {
                var face = WallFace.Of(v.Footprint, (FaceSide)s);
                var front = face.Side == FaceSide.Front;
                if (front != fronts || (face.OnBoundaryOf(lot) && !front)) continue;
                // the slope must belong to this side (not a party gable)
                var cover = new List<(float a, float b)>();
                foreach (var oc in Occluders(vols, self, face))
                    if (oc.Y1 >= v.TopY - Eps && oc.Y0 < v.TopY - Eps) cover.Add((oc.U0, oc.U1));
                var iv = Intervals.Subtract(0f, face.Length, cover);
                var n = MeshBuilder.TileCount(face.Length, tile.X);
                var bw = face.Length / n;
                for (var i = 0; i < n; i++)
                {
                    var u = (i + 0.5f) * bw;
                    float a = u - hw, b = u + hw;
                    var ok = false;
                    foreach (var (ia, ib) in iv)
                    {
                        // ends on a party gable need no clearance
                        float ma = ia <= Eps && EndIsGable(face, 0f, lot, po) ? 0.1f : m;
                        float mbx = ib >= face.Length - Eps && EndIsGable(face, face.Length, lot, po) ? 0.1f : m;
                        if (a - ma >= ia - Eps && b + mbx <= ib + Eps) ok = true;
                    }
                    if (!ok) continue;
                    if (!SlopedAt(face, u, max, lot, po)) continue;
                    if (budget-- <= 0) return;
                    EmitDormer(mb, face, a, b, y0, y1, e, dEave, dRidge, rr, win.Rect, tile);
                }
            }
        }

        private static bool EndIsGable(WallFace face, float u, RectXZ lot, PitchedRoofs.Options po)
        {
            if (!po.GableOnLotSides) return false;
            var p = face.Point(u, 0f);
            return System.Math.Abs(p.X - lot.MinX) < 0.05f || System.Math.Abs(p.X - lot.MaxX) < 0.05f;
        }

        /// <summary>True when the roof over the face at u slopes up from this face (the maximal rectangle holding the edge
        /// there has a slope on that side).</summary>
        private static bool SlopedAt(WallFace face, float u, List<RectXZ> max, RectXZ lot, PitchedRoofs.Options po)
        {
            var p = face.Point(u, 0f, -0.05f);
            var side = face.Side == FaceSide.Front ? 0 : face.Side == FaceSide.Right ? 1 : face.Side == FaceSide.Back ? 2 : 3;
            foreach (var r in max)
            {
                if (!RectOps.ContainsPoint(r, p.X, p.Z, 0.01f)) continue;
                var edge = side == 0 ? r.MinZ : side == 1 ? r.MaxX : side == 2 ? r.MaxZ : r.MinX;
                if (System.Math.Abs(edge - face.PlaneCoord) > 0.01f) continue;
                if (PitchedRoofs.IsSloped(r, side, max, lot, po)) return true;
            }
            return false;
        }

        private static void EmitDormer(MeshBuilder mb, WallFace f, float a, float b, float y0, float y1, float e, float dEave, float dRidge, float rr, TileRect w, Vec2 tile)
        {
            const SurfaceKind slope = SurfaceKind.RoofPitched, trim = SurfaceKind.Trim, wall = SurfaceKind.WallWindowed;
            float u = (a + b) * 0.5f, hw = (b - a) * 0.5f;
            float ov = 0.12f;                                              // cap overhang at the front
            // window front: the painted window (plus a margin of wall) of the WallWindowed tile, squeezed into the dormer
            float s0 = 0.5f - hw / tile.X, s1 = 0.5f + hw / tile.X;
            float t0 = System.Math.Max(0f, w.T0 - 0.04f), t1 = System.Math.Min(1f, w.T1 + 0.03f);
            mb.AddQuad(f.Point(a, y0, -e), f.Point(b, y0, -e), f.Point(b, y1, -e), f.Point(a, y1, -e), wall, s0, t0, s1, t1);
            // pediment
            mb.AddTriangle(f.Point(a - ov, y1, -e + ov), f.Point(b + ov, y1, -e + ov), f.Point(u, y1 + rr + ov * 0.6f, -e + ov), trim,
                new Vec2(0f, 0.3f), new Vec2(1f, 0.3f), new Vec2(0.5f, 0.6f));
            // cheeks (left faces -U, right faces +U)
            Tri(mb, f.Point(a, y0, -e), f.Point(a, y1, -e), f.Point(a, y1, -dEave), slope, f.U * -1f);
            Tri(mb, f.Point(b, y0, -e), f.Point(b, y1, -dEave), f.Point(b, y1, -e), slope, f.U);
            // cap: two planes from the front (with overhang) back into the slope
            var up = new Vec3(0f, 1f, 0f);
            Quad4(mb, f.Point(a - ov, y1, -e + ov), f.Point(u, y1 + rr + ov * 0.6f, -e + ov), f.Point(u, y1 + rr + ov * 0.6f, -dRidge), f.Point(a - ov, y1, -dEave), slope, f.U * -1f + up);
            Quad4(mb, f.Point(u, y1 + rr + ov * 0.6f, -e + ov), f.Point(b + ov, y1, -e + ov), f.Point(b + ov, y1, -dEave), f.Point(u, y1 + rr + ov * 0.6f, -dRidge), slope, f.U + up);
            // underside of the cap overhang
            Quad4(mb, f.Point(a - ov, y1, -e + ov), f.Point(b + ov, y1, -e + ov), f.Point(b + ov, y1, -e), f.Point(a - ov, y1, -e), trim, up * -1f);
        }

        private static void Tri(MeshBuilder mb, Vec3 p0, Vec3 p1, Vec3 p2, SurfaceKind k, Vec3 facing)
        {
            var n = Vec3.Cross(p1 - p0, p2 - p0);
            var st0 = new Vec2(0.1f, 0.1f); var st1 = new Vec2(0.1f, 0.5f); var st2 = new Vec2(0.5f, 0.5f);
            if (Vec3.Dot(n, facing) >= 0f) mb.AddTriangle(p0, p1, p2, k, st0, st1, st2);
            else mb.AddTriangle(p0, p2, p1, k, st0, st2, st1);
        }

        private static void Quad4(MeshBuilder mb, Vec3 p0, Vec3 p1, Vec3 p2, Vec3 p3, SurfaceKind k, Vec3 facing)
        {
            Tri(mb, p0, p1, p2, k, facing);
            Tri(mb, p0, p2, p3, k, facing);
        }

        /// <summary>Chimney stacks (souches) on the party walls: on each lot-side edge of the group a stack straddling the
        /// wall line at the middle of the deepest wing, rising above the roof.</summary>
        private static void AddChimneys(MeshBuilder mb, List<MassVolume> group, float y, RectXZ lot, PitchedRoofs.Options po)
        {
            var top = y + po.MaxRise + (po.UpperSlope > 0f ? po.UpperMaxRise : 0f) + 0.9f;
            foreach (var left in new[] { true, false })
            {
                MassVolume? best = null;
                foreach (var v in group)
                {
                    var onEdge = left ? System.Math.Abs(v.Footprint.MinX - lot.MinX) < 0.6f : System.Math.Abs(v.Footprint.MaxX - lot.MaxX) < 0.6f;
                    if (onEdge && (best == null || v.Footprint.Depth > best.Footprint.Depth)) best = v;
                }
                if (best == null) continue;
                var f = best.Footprint;
                if (f.Depth < 6f) continue;
                float cz = (f.MinZ + f.MaxZ) * 0.5f, x0 = left ? f.MinX + 0.05f : f.MaxX - 0.75f;
                var r = new RectXZ(x0, cz - System.Math.Min(2.2f, f.Depth * 0.2f), x0 + 0.7f, cz + System.Math.Min(2.2f, f.Depth * 0.2f));
                mb.AddBox(r, y, top, SurfaceKind.WallPlain, SurfaceKind.Trim);
                // pots
                for (var i = 0; i < 3; i++)
                {
                    float pz = r.MinZ + (i + 0.5f) * r.Depth / 3f;
                    mb.AddBox(new RectXZ(r.MinX + 0.2f, pz - 0.13f, r.MaxX - 0.2f, pz + 0.13f), top, top + 0.45f, SurfaceKind.Trim, SurfaceKind.Mechanical);
                }
            }
        }

        private static bool Degenerate(MassVolume v) => v.Height <= Eps || v.Footprint.Width <= Eps || v.Footprint.Depth <= Eps;

        // ---------------------------------------------------------------- walls

        /// <summary>Walls of one volume: with streetPass the street faces (front, lot edges), else the others (courtyard /
        /// inner faces) plus the ground-storey slab band. Every face gets the facade grid (windows on all sides).</summary>
        private static void BuildWalls(MeshBuilder mb, List<MassVolume> vols, int self, RectXZ lot, MesherOptions o, ReliefContext? relief, bool streetPass)
        {
            var v = vols[self];
            var spec = FacadeSpec.Parse(v.Facade);
            var onGround = v.BaseY < Eps;
            var storeys = new List<Storey>();
            for (var s = 0; s < 4; s++)
            {
                var face = WallFace.Of(v.Footprint, (FaceSide)s);
                var front = face.Side == FaceSide.Front;
                var party = face.OnBoundaryOf(lot) && !(front && System.Math.Abs(face.PlaneCoord - lot.MinZ) < Eps);
                // corner building: the decorated side face is a side-street face (lot-edge ground floor, never blank)
                var sideStreet = (face.Side == FaceSide.Left && spec.StreetLeft && face.PlaneCoord - lot.MinX < FacadeSpec.SideStreetReach)
                              || (face.Side == FaceSide.Right && spec.StreetRight && lot.MaxX - face.PlaneCoord < FacadeSpec.SideStreetReach);
                if ((front || face.OnBoundaryOf(lot) || sideStreet) != streetPass) continue;
                BuildStoreys(v, spec, onGround, mb.Atlas, storeys);
                var occ = Occluders(vols, self, face);
                var fs = spec;
                if (sideStreet && spec.BlankParty) { fs = FacadeSpec.Parse(v.Facade); fs.BlankParty = false; }
                FacadeBuilder.Build(mb, face, storeys, (st, bay, n) => fs.Tile(st, bay, n, onGround && st == 0, front, party || sideStreet), occ, relief);
            }

            // Slab band over the ground storey of shop / office fronts.
            if (!streetPass && o.SlabBand && onGround && v.Floors >= 1 && (spec.Kind == FacadeKind.Shop || spec.Kind == FacadeKind.Office))
            {
                var gTop = v.BaseY + GroundStoreyHeight(v);
                if (gTop <= v.TopY + Eps)
                {
                    var y1 = System.Math.Min(gTop, v.TopY);
                    AddBandsAround(mb, vols, self, lot, y1 - o.SlabBandHeight, y1, o.SlabBandOutset, o, frontOnly: !spec.Wrap);
                }
            }
        }

        public static float GroundStoreyHeight(MassVolume v)
        {
            if (v.Floors <= 1) return v.Height;
            var g = v.Height - (v.Floors - 1) * v.FloorHeight;
            return g < 0.5f * v.FloorHeight ? v.Height / v.Floors : g;
        }

        private static void BuildStoreys(MassVolume v, FacadeSpec spec, bool onGround, IAtlasLayout atlas, List<Storey> list)
        {
            list.Clear();
            if (v.Floors <= 0)
            {
                list.Add(new Storey(v.BaseY, v.TopY, 0, atlas.TileWorldSize(spec.StoreyKind(false)).X));
                return;
            }
            var g = GroundStoreyHeight(v);
            var upper = v.Floors > 1 ? (v.Height - g) / (v.Floors - 1) : 0f;
            var y = v.BaseY;
            for (var f = 0; f < v.Floors; f++)
            {
                var h = f == 0 ? g : upper;
                var y1 = f == v.Floors - 1 ? v.TopY : y + h;
                list.Add(new Storey(y, y1, f, atlas.TileWorldSize(spec.StoreyKind(onGround && f == 0)).X));
                y = y1;
            }
        }

        /// <summary>Parts of a face hidden by other volumes touching it from outside.</summary>
        private static List<FaceOccluder> Occluders(List<MassVolume> vols, int self, WallFace face)
        {
            var list = new List<FaceOccluder>();
            for (var j = 0; j < vols.Count; j++)
            {
                if (j == self) continue;
                var w = vols[j];
                face.Project(w.Footprint, out var u0, out var u1, out var n0, out var n1);
                if (n0 > Eps || n1 < Eps) continue;           // does not reach the outside of the plane
                if (n0 < -Eps && w.TopY <= vols[self].BaseY + Eps) continue; // a volume below us (we stand on it)
                if (u1 <= Eps || u0 >= face.Length - Eps) continue;
                list.Add(new FaceOccluder(System.Math.Max(0f, u0), System.Math.Min(face.Length, u1), w.BaseY, w.TopY));
            }
            return list;
        }

        /// <summary>u-ranges of the face's roof-edge strip (depth 'strip' inside the footprint) covered by volumes
        /// standing on top of this one.</summary>
        private static List<(float a, float b)> CoveredFromAbove(List<MassVolume> vols, int self, WallFace face, float strip)
        {
            var v = vols[self];
            var list = new List<(float a, float b)>();
            for (var j = 0; j < vols.Count; j++)
            {
                if (j == self) continue;
                var w = vols[j];
                if (System.Math.Abs(w.BaseY - v.TopY) > Eps) continue;
                face.Project(w.Footprint, out var u0, out var u1, out var n0, out var n1);
                if (n0 < -Eps && n1 > -strip + Eps) list.Add((u0, u1));
            }
            return list;
        }

        /// <summary>Visible u-intervals of a horizontal band [y0, y1] on a face (minus neighbours covering it).</summary>
        private static List<(float a, float b)> BandIntervals(List<MassVolume> vols, int self, WallFace face, float y0, float y1, List<(float a, float b)>? extra = null)
        {
            var cover = new List<(float a, float b)>();
            foreach (var oc in Occluders(vols, self, face))
                if (oc.Y0 <= y0 + Eps && oc.Y1 >= y1 - Eps) cover.Add((oc.U0, oc.U1));
            if (extra != null) cover.AddRange(extra);
            return Intervals.Subtract(0f, face.Length, cover);
        }

        private static bool InsideAnyVolume(List<MassVolume> vols, Vec3 p)
        {
            foreach (var w in vols)
                if (RectOps.ContainsPoint(w.Footprint, p.X, p.Z, Eps) && p.Y > w.BaseY + Eps && p.Y < w.TopY - Eps) return true;
            return false;
        }

        private static bool InLot(RectXZ lot, Vec3 p) => p.X >= lot.MinX - Eps && p.X <= lot.MaxX + Eps && p.Z >= lot.MinZ - Eps && p.Z <= lot.MaxZ + Eps;

        private static bool Has(List<(float a, float b)> iv, float u)
        {
            foreach (var (a, b) in iv) if (u >= a - Eps && u <= b + Eps) return true;
            return false;
        }

        /// <summary>Projecting band all around a volume (not on faces lying on the lot boundary). Front/back
        /// bands extend over convex corners; open ends get caps.</summary>
        private static void AddBandsAround(MeshBuilder mb, List<MassVolume> vols, int self, RectXZ lot, float y0, float y1, float outset, MesherOptions o,
            bool frontOnly = false, bool onParapet = false)
        {
            var v = vols[self];
            var faces = new WallFace[4];
            var iv = new List<(float a, float b)>[4];
            var atTop = System.Math.Abs(y1 - v.TopY) < Eps;
            for (var s = 0; s < 4; s++)
            {
                faces[s] = WallFace.Of(v.Footprint, (FaceSide)s);
                var skip = faces[s].OnBoundaryOf(lot) || (frontOnly && s != (int)FaceSide.Front);
                if (skip) { iv[s] = new List<(float a, float b)>(); continue; }
                if (onParapet)
                {
                    // Same edges as the parapet: neighbours reaching the roof line (as tall or taller) hide it.
                    var cover = new List<(float a, float b)>();
                    foreach (var oc in Occluders(vols, self, faces[s]))
                        if (oc.Y1 >= v.TopY - Eps && oc.Y0 < v.TopY - Eps) cover.Add((oc.U0, oc.U1));
                    cover.AddRange(CoveredFromAbove(vols, self, faces[s], 0.3f));
                    iv[s] = Intervals.Subtract(0f, faces[s].Length, cover);
                    continue;
                }
                // A band at the very top is pointless where a volume above continues the wall flush.
                iv[s] = BandIntervals(vols, self, faces[s], y0, y1, atTop ? CoveredFromAbove(vols, self, faces[s], 0.3f) : null);
            }
            var yMid = (y0 + y1) * 0.5f;
            for (var s = 0; s < 4; s++)
            {
                var f = faces[s];
                var prev = (s + 3) % 4; var next = (s + 1) % 4;
                var frontBack = s == (int)FaceSide.Front || s == (int)FaceSide.Back;
                foreach (var (a, b) in iv[s])
                {
                    bool atStart = a < Eps, atEnd = b > f.Length - Eps;
                    bool prevHas = atStart && Has(iv[prev], faces[prev].Length);
                    bool nextHas = atEnd && Has(iv[next], 0f);
                    float extS = 0f, extE = 0f;
                    bool capS = false, capE = false;
                    if (prevHas) { if (frontBack) extS = outset; }
                    else
                    {
                        var p = f.Point(a, yMid, outset * 0.5f) - f.U * 0.05f;
                        capS = !InsideAnyVolume(vols, p);
                    }
                    if (nextHas) { if (frontBack) extE = outset; }
                    else
                    {
                        var p = f.Point(b, yMid, outset * 0.5f) + f.U * 0.05f;
                        capE = !InsideAnyVolume(vols, p);
                    }
                    if (extS > 0f && (!InLot(lot, f.Point(a - extS, y0, outset)) || InsideAnyVolume(vols, f.Point(a - extS * 0.5f, yMid, outset * 0.5f)))) extS = 0f;
                    if (extE > 0f && (!InLot(lot, f.Point(b + extE, y0, outset)) || InsideAnyVolume(vols, f.Point(b + extE * 0.5f, yMid, outset * 0.5f)))) extE = 0f;
                    if (!InLot(lot, f.Point(a, y0, outset)) || !InLot(lot, f.Point(b, y0, outset))) continue;
                    FacadeBuilder.AddBand(mb, f, a, b, y0, y1, outset, SurfaceKind.Trim, extS, extE, capS, capE, o.TrimTopT0, o.BandTopT1);
                }
            }
        }

        // ---------------------------------------------------------------- roofs

        private static void BuildRoof(MeshBuilder mb, List<MassVolume> vols, int self, RectXZ lot, MesherOptions o)
        {
            var v = vols[self];
            var holes = new List<RectXZ>();
            foreach (var w in vols)
                if (!ReferenceEquals(w, v) && System.Math.Abs(w.BaseY - v.TopY) < Eps && RectOps.Overlaps(w.Footprint, v.Footprint)) holes.Add(w.Footprint);
            var pieces = RectOps.Subtract(v.Footprint, holes);
            if (pieces.Count == 0) return;
            var roof = v.Roof ?? RoofIds.Flat;

            if (holes.Count == 0 && (roof == RoofIds.GableX || roof == RoofIds.GableZ || roof == RoofIds.Hip))
            {
                var f = v.Footprint;
                if (roof == RoofIds.Hip)
                    RoofBuilder.AddHip(mb, f, v.TopY, RoofBuilder.RidgeHeight(System.Math.Min(f.Width, f.Depth)));
                else
                {
                    var alongX = roof == RoofIds.GableX;
                    RoofBuilder.AddGable(mb, f, v.TopY, RoofBuilder.RidgeHeight(alongX ? f.Depth : f.Width), alongX);
                }
                return;
            }

            var terrace = roof == RoofIds.Terrace;
            foreach (var p in pieces) mb.AddHorizontal(p, v.TopY, terrace ? SurfaceKind.Paving : SurfaceKind.Roof);
            if (roof == RoofIds.None) return;

            var spec = FacadeSpec.Parse(v.Facade);
            if (o.Cornice && !terrace && spec.Kind != FacadeKind.Mechanical && v.Floors >= 1)
            {
                if (o.CorniceOnParapet && roof == RoofIds.Parapet)
                {
                    var top = v.TopY + o.ParapetHeight;
                    AddBandsAround(mb, vols, self, lot, top - o.CorniceHeight, top, o.CorniceOutset, o, onParapet: true);
                }
                else AddBandsAround(mb, vols, self, lot, v.TopY - o.CorniceHeight, v.TopY, o.CorniceOutset, o);
            }
            if (roof == RoofIds.Parapet)
                AddParapets(mb, vols, self, o.ParapetHeight, o.ParapetThickness, SurfaceKind.WallPlain, SurfaceKind.WallPlain, SurfaceKind.Trim, o);
            else if (terrace)
                AddParapets(mb, vols, self, o.RailingHeight, o.RailingThickness, SurfaceKind.Trim, SurfaceKind.Trim, SurfaceKind.Trim, o);
        }

        private static void AddParapets(MeshBuilder mb, List<MassVolume> vols, int self, float height, float thickness, SurfaceKind outer, SurfaceKind inner, SurfaceKind cap, MesherOptions o)
        {
            var v = vols[self];
            if (v.Footprint.Width < 2f * thickness + 0.5f || v.Footprint.Depth < 2f * thickness + 0.5f) return;
            var faces = new WallFace[4];
            var iv = new List<(float a, float b)>[4];
            for (var s = 0; s < 4; s++)
            {
                faces[s] = WallFace.Of(v.Footprint, (FaceSide)s);
                var cover = new List<(float a, float b)>();
                // Neighbours as tall or taller hide (or merge with) this edge.
                foreach (var oc in Occluders(vols, self, faces[s]))
                    if (oc.Y1 >= v.TopY - Eps && oc.Y0 < v.TopY - Eps) cover.Add((oc.U0, oc.U1));
                cover.AddRange(CoveredFromAbove(vols, self, faces[s], thickness));
                iv[s] = Intervals.Subtract(0f, faces[s].Length, cover);
            }
            var yMid = v.TopY + height * 0.5f;
            for (var s = 0; s < 4; s++)
            {
                var f = faces[s];
                var prev = (s + 3) % 4; var next = (s + 1) % 4;
                var side = s == (int)FaceSide.Left || s == (int)FaceSide.Right;
                foreach (var (a, b) in iv[s])
                {
                    bool prevHas = a < Eps && Has(iv[prev], faces[prev].Length);
                    bool nextHas = b > f.Length - Eps && Has(iv[next], 0f);
                    float trimS = side && prevHas ? thickness : 0f;
                    float trimE = side && nextHas ? thickness : 0f;
                    bool capS = !prevHas && !InsideAnyVolume(vols, f.Point(a, yMid, -thickness * 0.5f) - f.U * 0.05f);
                    bool capE = !nextHas && !InsideAnyVolume(vols, f.Point(b, yMid, -thickness * 0.5f) + f.U * 0.05f);
                    FacadeBuilder.AddParapet(mb, f, a, b, v.TopY, height, thickness, outer, inner, cap, trimS, trimE, capS, capE, o.TrimTopT0, o.CapT1);
                }
            }
        }

        // ---------------------------------------------------------------- ground

        public static SurfaceKind GroundKind(CellFunction f, SurfaceKind leftover)
        {
            switch (f)
            {
                case CellFunction.Walkway:
                case CellFunction.Plaza: return SurfaceKind.Paving;
                case CellFunction.Parking:
                case CellFunction.ServiceBay:
                case CellFunction.Road: return SurfaceKind.Asphalt;
                case CellFunction.Garden:
                case CellFunction.Courtyard: return SurfaceKind.Grass;
                default: return leftover;
            }
        }

        private static void BuildGround(MeshBuilder mb, BuildingMassing massing, LotLayout layout, MesherOptions o)
        {
            var holes = new List<RectXZ>();
            foreach (var v in massing.Volumes) if (v.BaseY < Eps && v.Height > Eps) holes.Add(v.Footprint);
            var site = SiteLanes.Plan(layout); // road / parking cells get oriented markings (Geometry/SiteGround)
            for (var z = 0; z < layout.Depth; z++)
                for (var x = 0; x < layout.Width; x++)
                {
                    var cell = LotLayout.CellRect(x, z);
                    var kind = GroundKind(layout[x, z], o.LeftoverGround);
                    var local = new List<RectXZ>();
                    foreach (var h in holes) if (RectOps.Overlaps(h, cell)) local.Add(h);
                    var pieces = RectOps.Subtract(cell, local);
                    if (SiteGround.TryEmit(mb, layout, site, x, z, pieces, o.GroundHeight)) continue;
                    foreach (var p in pieces) mb.AddHorizontal(p, o.GroundHeight, kind);
                }
        }
    }
}
