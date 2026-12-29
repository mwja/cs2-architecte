using System.Collections.Generic;
using Architecte.Core.Config;
using Architecte.Core.Math;

namespace Architecte.Core.Layout
{
    /// <summary>Generator v3, big lots (more than 48 cells, at least 8 x 6): composed block archetypes instead of free
    /// growth, which on big lots made jagged wings around one garden (housing), huge empty paved yards (shops) and one
    /// small house in a huge garden (houses). Each candidate draws one archetype and its parameters; the planner keeps
    /// the best of <see cref="PlotGrowthPlanner.Candidates"/> by its score (coverage near the design's goal, parking met,
    /// tidy open space) like the growth candidates.
    /// <list type="bullet">
    /// <item><b>Housing and mixed use</b> (<see cref="Perimeter"/>): perimeter blocks of one wing thickness: a closed
    /// courtyard block whose interior is split by straight cross wings into rectangular courtyards (spans 3..7, cross
    /// wings offset per courtyard column), an open U facing the back garden (or, rarely, a forecourt), a comb, an
    /// offset H / Z (front and back wings joined by offset cross wings), an occasional slab with end returns, and for
    /// mixed use a corner entrance plaza. Surface parking is a tidy service court: a drive along one lot side to a
    /// parking strip along the back, or a parking strip along one side.</item>
    /// <item><b>Commercial</b> (<see cref="Commercial"/>): a big box, L or strip mall with a car park laid out as
    /// double-loaded aisles in one rectangle (behind, beside or, for strip malls, in front), a small frontage plaza,
    /// planted strips along the lot edges and a walkway only along the building.</item>
    /// <item><b>Low-density housing</b> (<see cref="Houses"/>): a row of terraced / semi-detached houses along the
    /// frontage (pairs stepped back alternately), a court of terraces around a shared green with private gardens
    /// behind, or a villa with wings; a side driveway with a few bays. Still one connected building (one prefab, one
    /// renter set): the style draws each house unit with its own roof.</item>
    /// </list></summary>
    internal static class BlockArchetypes
    {
        internal enum Kind { None, Perimeter, Commercial, Houses, Industrial }

        internal static Kind For(int w, int d, ZoneKind zone, Density density)
        {
            if (w * d <= 48 || w < 8 || d < 6) return Kind.None;
            switch (zone)
            {
                case ZoneKind.Residential: return density == Density.Low ? Kind.Houses : Kind.Perimeter;
                case ZoneKind.MixedUse: return Kind.Perimeter;
                case ZoneKind.Commercial: return Kind.Commercial;
                case ZoneKind.Industrial: return Kind.Industrial;
                case ZoneKind.Office: return Kind.Perimeter;
                default: return Kind.None;
            }
        }

        internal static LotLayout? Candidate(Kind kind, int w, int d, ZoneKind zone, Density density, PlotGrowthPlanner.Profile p,
            bool underground, DeterministicRandom r, out float score)
        {
            score = 0f;
            var g = new Grid(w, d);
            var goal = (p.CovMin + p.CovMax) * 0.5f;
            int parkingTarget;
            bool ok;
            switch (kind)
            {
                case Kind.Perimeter: ok = Perimeter(g, zone, density, p, underground, r, goal, out parkingTarget); break;
                case Kind.Commercial: ok = Commercial(g, density, underground, r, ref goal, out parkingTarget); break;
                case Kind.Industrial: ok = Industrial(g, density, underground, r, goal, out parkingTarget); break;
                default: ok = Houses(g, underground, r, out parkingTarget); break;
            }
            if (!ok) return null;
            var L = g.ToLayout();
            if (p.MaxDepth > 0)
                foreach (var dd in AutoLayoutGenerator.BuildingDepth(L))
                    if (dd > p.MaxDepth) return null;
            if (LayoutValidator.Validate(L).Count > 0) return null;
            score = Score(L, goal, parkingTarget, r);
            if (kind == Kind.Houses) score -= 0.15f * System.Math.Max(0f, BackGardenDepth(L) - 5f);
            // shops and sheds: an articulated footprint (annex, rear wing, L) over a plain box
            if ((kind == Kind.Commercial || kind == Kind.Industrial) && RectangleDecomposer.Decompose(L).Count >= 2) score += 0.25f;
            return L;
        }

        // ------------------------------------------------------------------ grid helper

        private sealed class Grid
        {
            public readonly int W, D;
            public readonly CellFunction[] C;
            public Grid(int w, int d) { W = w; D = d; C = new CellFunction[w * d]; }
            public CellFunction this[int x, int z] { get => C[z * W + x]; set => C[z * W + x] = value; }
            public bool In(int x, int z) => x >= 0 && z >= 0 && x < W && z < D;
            public void Fill(int x0, int z0, int x1, int z1, CellFunction f, bool onlyEmpty = false)
            {
                for (var z = System.Math.Max(0, z0); z < System.Math.Min(D, z1); z++)
                    for (var x = System.Math.Max(0, x0); x < System.Math.Min(W, x1); x++)
                        if (!onlyEmpty || this[x, z] == CellFunction.Empty) this[x, z] = f;
            }
            public LotLayout ToLayout() => new LotLayout(W, D, C);
            public int Count(CellFunction f) { var n = 0; foreach (var c in C) if (c == f) n++; return n; }
        }

        private static int Clamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;

        // ------------------------------------------------------------------ housing / mixed use: perimeter blocks

        private static bool Perimeter(Grid g, ZoneKind zone, Density density, PlotGrowthPlanner.Profile p, bool underground,
            DeterministicRandom r, float goal, out int parkingTarget)
        {
            int w = g.W, d = g.D;
            var high = density == Density.High && zone == ZoneKind.Residential || density == Density.High && zone == ZoneKind.MixedUse;
            var office = zone == ZoneKind.Office;
            // offices: deeper office wings (3..4 cells, the zone's depth limit is one more than housing)
            var t = office ? Clamp(p.ThickMax, 3, 4) : Clamp(p.ThickMax, 2, 3);
            var wantParking = !underground && p.ParkingShare > 0f && w * d >= p.ParkingMinArea;
            parkingTarget = 0;
            int bx0 = 0, bx1 = w, bz1 = d;
            var sideCourt = -1; // drive / parking side: 0 left, 1 right
            if (wantParking)
            {
                parkingTarget = System.Math.Max(4, (int)(w * d * (1f - goal) * p.ParkingShare + 0.5f));
                var sx = r.Chance(0.5f) ? 0 : w - 1;
                sideCourt = sx == 0 ? 0 : 1;
                if (w >= 12 && r.Chance(0.35f))
                {
                    // parking strip along one side: P R P columns, the drive straight from the street
                    int pc = sx == 0 ? 0 : w - 3, rc = pc + 1;
                    var zEnd = Clamp((parkingTarget + 1) / 2 + r.Range(-1, 3), 2, d - 1);
                    for (var z = 0; z <= zEnd; z++) g[rc, z] = CellFunction.Road;
                    for (var z = 1; z <= zEnd; z++) { g[pc, z] = CellFunction.Parking; g[pc + 2, z] = CellFunction.Parking; }
                    g.Fill(pc, 0, pc + 3, d, CellFunction.Garden, true);
                    if (sx == 0) bx0 = 3; else bx1 = w - 3;
                }
                else
                {
                    // service court along the back: a drive down one lot side, a road row and one or two parking rows
                    var ps = parkingTarget > (w - 1) * 1.2f ? 3 : 2;
                    if (d - ps < t + 3) ps = 2;
                    var zr = d - 2;
                    for (var z = 0; z <= zr; z++) g[sx, z] = CellFunction.Road;
                    var len = Clamp((ps == 3 ? (parkingTarget + 1) / 2 : parkingTarget) + r.Range(-1, 3), 3, w - 1);
                    for (var k = 1; k <= len; k++)
                    {
                        var x = sx == 0 ? k : w - 1 - k;
                        g[x, zr] = CellFunction.Road;
                        g[x, d - 1] = CellFunction.Parking;
                        if (ps == 3) g[x, d - 3] = CellFunction.Parking;
                    }
                    g[sx, d - 1] = CellFunction.Parking;
                    g.Fill(0, d - ps, w, d, CellFunction.Garden, true);
                    if (sx == 0) bx0 = 1; else bx1 = w - 1;
                    bz1 = d - ps;
                }
            }
            int W = bx1 - bx0, D = bz1;
            if (W < 2 * t + 3 || D < t + 3) return false;

            // archetype
            var canRing = D >= 2 * t + 3;
            var roll = r.NextFloat();
            float wRing = canRing ? (high ? 0.45f : 0.3f) : 0f, wU = 0.28f, wH = 0.2f, wFront = office ? 0.2f : 0.07f, wSlab = office ? 0.25f : high ? 0.06f : 0.15f;
            roll *= wRing + wU + wH + wFront + wSlab;
            // back garden behind the block (no back service court)
            if (sideCourt < 0 || bz1 == d)
            {
                var gmax = D - (roll < wRing ? 2 * t + 3 : t + 3);
                if (gmax >= 2 && r.Chance(high ? 0.35f : 0.55f)) { D -= r.Range(2, System.Math.Min(4, gmax) + 1); }
            }
            int x0 = bx0, x1 = bx1;
            var maxSpan = r.Range(5, 8);
            // a side garden: the block set in from a free lot side
            if (W >= 2 * t + 6 && r.Chance(0.3f))
            {
                var m = W >= 2 * t + 8 ? r.Range(1, 3) : 1;
                if (r.Chance(0.5f) ? bx0 == 0 : bx1 != w) x0 += m; else if (bx1 == w) x1 -= m; else x0 += m;
                W = x1 - x0;
            }
            // a deeper street wing (high density, thin wings)
            var tf = high && t == 2 && r.Chance(0.35f) ? 3 : t;
            if (roll < wRing)
            {
                Wing(g, x0, 0, x1, tf); Wing(g, x0, D - t, x1, D); Wing(g, x0, 0, x0 + t, D); Wing(g, x1 - t, 0, x1, D);
                var cols = CourtColumns(x0 + t, x1 - t, t, maxSpan, r);
                foreach (var (c0, c1) in cols)
                {
                    // each courtyard column: split deep ones by a cross wing, offset per column
                    int iz0 = tf, iz1 = D - t, id = iz1 - iz0;
                    if (id > maxSpan && id - t >= 6)
                    {
                        var zc = iz0 + (id - t) / 2;
                        if (id - t >= 7) zc += r.Range(-1, 2);
                        Wing(g, c0, zc, c1, zc + t);
                    }
                }
                Cross(g, cols, 0, D);
            }
            else if ((roll -= wRing) < wU)
            {
                // open U facing the back garden; wide ones become a comb (E)
                var comb = r.Chance(0.6f);
                // one side wing may stop short (an asymmetric U)
                var shortSide = r.NextFloat();
                var cut = D - tf - 2 >= 2 ? r.Range(1, System.Math.Min(4, D - tf - 2) + 1) : 0;
                Wing(g, x0, 0, x1, tf);
                Wing(g, x0, 0, x0 + t, shortSide < 0.25f ? D - cut : D);
                Wing(g, x1 - t, 0, x1, shortSide >= 0.25f && shortSide < 0.5f ? D - cut : D);
                if (comb) Cross(g, CourtColumns(x0 + t, x1 - t, t, maxSpan, r), 0, D - r.Range(0, 2));
            }
            else if ((roll -= wU) < wH)
            {
                // front and back wings joined by offset cross wings (H / Z / S)
                Wing(g, x0, 0, x1, t);
                var lb = r.Range((W + 1) / 2, W + 1);
                var align = r.NextFloat();
                var two = lb >= 2 * t + 4 && r.Chance(0.6f);
                // one cross wing: a short back wing (an S / Z / T), never a C around one big garden
                if (!two) lb = System.Math.Min(lb, System.Math.Max(2 * t + 1, (int)(W * 0.65f)));
                var bx = align < 0.4f ? x0 : align < 0.8f ? x1 - lb : x0 + (W - lb) / 2;
                Wing(g, bx, D - t, bx + lb, D);
                if (two)
                {
                    // cross wings at the ends of the back wing or set in by at least two cells (no slots)
                    var room = (lb - 2 * t - 3) / 2;
                    var inset = room >= 2 && r.Chance(0.5f) ? r.Range(2, room + 1) : 0;
                    Wing(g, bx + inset, t, bx + inset + t, D - t);
                    Wing(g, bx + lb - inset - t, t, bx + lb - inset, D - t);
                }
                else
                {
                    var pos = r.NextFloat();
                    var cx = pos < 0.4f ? bx : pos < 0.8f ? bx + lb - t : bx + (lb - t) / 2;
                    Wing(g, cx, t, cx + t, D - t);
                }
            }
            else if ((roll -= wH) < wFront)
            {
                // U open to the street (a forecourt), wings along the sides
                var fd = r.Range(2, System.Math.Max(3, D - t - 1));
                Wing(g, x0, fd, x1, fd + t);
                Wing(g, x0, 0, x0 + t, fd + t); Wing(g, x1 - t, 0, x1, fd + t);
                if (fd + t < D && r.Chance(0.5f)) { Wing(g, x0, 0, x0 + t, D); Wing(g, x1 - t, 0, x1, D); }
            }
            else
            {
                // slab with end returns
                Wing(g, x0, 0, x1, t);
                var ends = r.NextFloat();
                var lr = r.Range(t + 1, System.Math.Max(t + 2, System.Math.Min(D, t + 4)));
                if (ends < 0.4f || ends >= 0.7f) Wing(g, x0, 0, x0 + t, lr);
                if (ends >= 0.4f) Wing(g, x1 - t, 0, x1, lr);
            }

            // mixed use: a corner entrance plaza (a t x t notch at a front corner on a lot side)
            if (zone == ZoneKind.MixedUse && r.Chance(0.6f) || office && r.Chance(0.75f))
            {
                var left = sideCourt == 0 ? false : sideCourt == 1 ? true : r.Chance(0.5f);
                var cx = left ? x0 : x1 - t;
                var saved = (CellFunction[])g.C.Clone();
                g.Fill(cx, 0, cx + t, t, CellFunction.Plaza);
                if (!Connected(g)) System.Array.Copy(saved, g.C, saved.Length);
            }
            // offices: a forecourt plaza where the building leaves the street front open
            if (office && g.Count(CellFunction.Plaza) == 0) FrontPlaza(g, r.Range(2, 5), r);
            SplitBigPockets(g, t);
            FinishHousing(g, zone);
            return true;
        }

        /// <summary>Enclosed open pockets wider or deeper than <see cref="AutoLayoutGenerator.LargeLotMaxCourtyardSpan"/>
        /// are split by a cross wing of thickness t across their longer side (as the v2 large-lot pass did), so that
        /// enclosed space is rectangular courtyards rather than one big walled-in garden.</summary>
        private static void SplitBigPockets(Grid g, int t)
        {
            int w = g.W;
            for (var guard = 0; guard < 8; guard++)
            {
                var split = false;
                foreach (var comp in LayoutGrid.Components(g.ToLayout(), c => c == CellFunction.Empty))
                {
                    if (comp[0] < w) continue;
                    var touchesOther = false;
                    int minX = w, maxX = -1, minZ = g.D, maxZ = -1;
                    foreach (var i in comp)
                    {
                        int x = i % w, z = i / w;
                        if (x < minX) minX = x; if (x > maxX) maxX = x;
                        if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
                        for (var k = 0; k < 4; k++)
                        {
                            int nx = x + LayoutGrid.Dx[k], nz = z + LayoutGrid.Dz[k];
                            if (!g.In(nx, nz) || g[nx, nz] != CellFunction.Empty && g[nx, nz] != CellFunction.Building) touchesOther = true;
                        }
                    }
                    if (touchesOther) continue;
                    int sx = maxX - minX + 1, sz = maxZ - minZ + 1;
                    if (sx <= AutoLayoutGenerator.LargeLotMaxCourtyardSpan && sz <= AutoLayoutGenerator.LargeLotMaxCourtyardSpan) continue;
                    var alongX = sx >= sz;
                    var span = alongX ? sx : sz;
                    if (span - t < 6) continue; // no room for two courtyards of three
                    var mid = (alongX ? minX : minZ) + (span - t) / 2;
                    foreach (var i in comp)
                    {
                        int x = i % w, z = i / w;
                        var v = alongX ? x : z;
                        if (v >= mid && v < mid + t) g.C[i] = CellFunction.Building;
                    }
                    split = true;
                    break;
                }
                if (!split) break;
            }
        }

        private static void Wing(Grid g, int x0, int z0, int x1, int z1) => g.Fill(x0, z0, x1, z1, CellFunction.Building);

        /// <summary>Courtyard columns [c0, c1) between ix0 and ix1 separated by cross wings of thickness t: as few columns as
        /// keep every span at most maxSpan, each at least 3 wide, the split jittered by a cell when room allows.</summary>
        private static List<(int, int)> CourtColumns(int ix0, int ix1, int t, int maxSpan, DeterministicRandom r)
        {
            var iw = ix1 - ix0;
            var n = 1;
            while ((iw - n * t) / (n + 1) >= 3 && (iw - (n - 1) * t + n - 1) / n > maxSpan) n++;
            var free = iw - (n - 1) * t;
            var res = new List<(int, int)>();
            var widths = new int[n];
            for (var i = 0; i < n; i++) widths[i] = free / n + (i < free % n ? 1 : 0);
            if (n >= 2)
            {
                var j = r.Range(-1, 2);
                if (widths[0] + j >= 3 && widths[n - 1] - j >= 3 && widths[0] + j <= 7 && widths[n - 1] - j <= 7) { widths[0] += j; widths[n - 1] -= j; }
            }
            var x = ix0;
            for (var i = 0; i < n; i++) { res.Add((x, x + widths[i])); x += widths[i] + t; }
            return res;
        }

        /// <summary>Cross wings between consecutive courtyard columns, over rows [z0, z1).</summary>
        private static void Cross(Grid g, List<(int, int)> cols, int z0, int z1)
        {
            for (var i = 0; i + 1 < cols.Count; i++) Wing(g, cols[i].Item2, z0, cols[i + 1].Item1, z1);
        }

        private static bool Connected(Grid g)
        {
            var comps = LayoutGrid.Components(g.ToLayout(), c => c == CellFunction.Building);
            if (comps.Count != 1) return false;
            for (var x = 0; x < g.W; x++) if (g[x, 0] == CellFunction.Building) return true;
            return false;
        }

        /// <summary>Open space of a housing block: one- and two-cell pockets are built over (unless that makes a dark
        /// interior: the caller checks the depth), enclosed pockets become courtyards when well enclosed and at most
        /// <see cref="AutoLayoutGenerator.LargeLotMaxCourtyardSpan"/> across, else gardens; the rest gardens.</summary>
        private static void FinishHousing(Grid g, ZoneKind zone)
        {
            int w = g.W;
            foreach (var comp in LayoutGrid.Components(g.ToLayout(), c => c == CellFunction.Empty))
            {
                if (comp[0] < w) continue;
                var L = g.ToLayout();
                var enclosed = true;
                foreach (var i in comp)
                {
                    int x = i % w, z = i / w;
                    for (var k = 0; k < 4; k++)
                    {
                        int nx = x + LayoutGrid.Dx[k], nz = z + LayoutGrid.Dz[k];
                        if (!g.In(nx, nz)) { enclosed = false; continue; } // open to the lot edge: a garden
                        var f = g[nx, nz];
                        if (f != CellFunction.Empty && f != CellFunction.Building) enclosed = false;
                    }
                }
                if (!enclosed) continue;
                var court = Span(comp, w) <= AutoLayoutGenerator.LargeLotMaxCourtyardSpan && LayoutValidator.IsEnclosedCourtyard(L, comp);
                foreach (var i in comp) g.C[i] = court ? CellFunction.Courtyard : CellFunction.Garden;
            }
            for (var i = 0; i < g.C.Length; i++) if (g.C[i] == CellFunction.Empty) g.C[i] = CellFunction.Garden;
        }

        private static bool OnLotEdge(List<int> comp, int w, int d)
        {
            foreach (var i in comp) { int x = i % w, z = i / w; if (x == 0 || x == w - 1 || z == 0 || z == d - 1) return true; }
            return false;
        }

        private static int Span(List<int> comp, int w)
        {
            int minX = int.MaxValue, maxX = -1, minZ = int.MaxValue, maxZ = -1;
            foreach (var i in comp)
            {
                int x = i % w, z = i / w;
                if (x < minX) minX = x; if (x > maxX) maxX = x;
                if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
            }
            return System.Math.Max(maxX - minX + 1, maxZ - minZ + 1);
        }

        // ------------------------------------------------------------------ commercial: box + car park

        private static bool Commercial(Grid g, Density density, bool underground, DeterministicRandom r, ref float goal, out int parkingTarget)
        {
            int w = g.W, d = g.D, area = w * d;
            var di = density == Density.Low ? 0 : density == Density.Medium ? 1 : 2;
            // bigger footprints than the growth planner's: the open space is a car park, not a paved yard
            goal = di == 0 ? r.Range(0.38f, 0.48f) : di == 1 ? r.Range(0.46f, 0.58f) : r.Range(0.56f, 0.7f);
            if (underground) goal += 0.08f;
            parkingTarget = 0;
            var target = (int)(area * goal + 0.5f);
            var roll = r.NextFloat();
            var stripMall = !underground && di == 0 && roll < 0.3f || !underground && di == 1 && roll < 0.12f;
            var left = r.Chance(0.5f); // building side
            if (stripMall)
            {
                // building along the back, one end wing up to the street; the car park in front
                var bd = Clamp((int)(target / (float)w + 0.5f), 3, d - 4);
                var sw = Clamp((target - bd * w) / System.Math.Max(1, d - bd), 2, System.Math.Max(2, w / 4));
                var sx0 = left ? 0 : w - sw;
                Wing(g, 0, d - bd, w, d);
                Wing(g, sx0, 0, sx0 + sw, d - bd);
                int px0 = left ? sw : 0, px1 = left ? w : w - sw;
                // a walkway along the shop fronts
                g.Fill(px0, d - bd - 1, px1, d - bd, CellFunction.Walkway);
                CarParkColumns(g, px0, px1, 0, d - bd - 1, !left, r);
            }
            else
            {
                var shape = r.NextFloat();
                var park = !underground;
                if (shape < 0.45f)
                {
                    // box at the front, car park behind, reached by a drive along one side
                    var bw = Clamp((int)(w * r.Range(0.65f, 0.95f) + 0.5f), 4, park ? w - 1 : w);
                    var bd = Clamp(target / bw, 2, park ? d - 4 : d - 1);
                    var bx = left ? 0 : w - bw;
                    Wing(g, bx, 0, bx + bw, bd);
                    // an entrance annex or a rear wing makes it less of a slab
                    var extra = target - bw * bd;
                    if (r.Chance(0.85f))
                    {
                        var ew = Clamp(r.Range(3, 6), 2, bw - 1);
                        var ed = Clamp(extra / ew, 1, park ? 2 : d - bd - 1);
                        if (park && d - bd - ed < 3) ed = 1;
                        var ex = r.Chance(0.5f) ? bx : bx + bw - ew;
                        if (!park || d - bd - ed >= 3) Wing(g, ex, bd, ex + ew, bd + ed);
                    }
                    if (park)
                    {
                        var dx = left ? w - 1 : 0;
                        // car park rows behind; the drive along the free side
                        var zTop = 0;
                        for (var z = 0; z < d; z++) for (var x = 0; x < w; x++) if (g[x, z] == CellFunction.Building) zTop = System.Math.Max(zTop, z + 1);
                        CarParkRows(g, 0, w, zTop, d, dx, r);
                    }
                }
                else if (shape < 0.75f)
                {
                    // deep box on one side, car park beside it (aisles straight from the street)
                    var bd = Clamp(d - r.Range(1, 5), 3, d);
                    var bw = Clamp((int)(target / (float)bd + 0.5f), 3, park ? w - 3 : w);
                    var bx = left ? 0 : w - bw;
                    Wing(g, bx, 0, bx + bw, bd);
                    // a narrower rear wing (stock rooms, loading) along the lot side
                    if (bd < d && r.Chance(0.75f))
                    {
                        var rw = Clamp(bw / 2 + r.Range(-1, 2), 2, bw - 1);
                        var rx = left ? bx : bx + bw - rw;
                        Wing(g, rx, bd, rx + rw, System.Math.Min(d, bd + r.Range(1, 4)));
                    }
                    if (park) CarParkColumns(g, left ? bw : 0, left ? w : w - bw, 0, d, left, r);
                }
                else
                {
                    // L: front wing and a side wing; car park in the corner behind
                    var t = Clamp(r.Range(3, 6), 3, d - 3);
                    var sw = Clamp(r.Range(3, 6), 3, w / 2);
                    var fw = Clamp((int)(w * r.Range(0.7f, 0.95f) + 0.5f), sw + 2, park ? w - 1 : w);
                    var fx = left ? 0 : w - fw;
                    Wing(g, fx, 0, fx + fw, t);
                    var sl = Clamp((target - fw * t) / sw, 1, d - t);
                    var sx = left ? fx : fx + fw - sw;
                    Wing(g, sx, t, sx + sw, t + sl);
                    if (park)
                    {
                        int px0 = left ? sw : 0, px1 = left ? w : w - sw;
                        CarParkRows(g, px0, px1, t, d, left ? w - 1 : 0, r);
                    }
                }
            }
            // bays in proportion to the floor area (scored against what was laid)
            if (!underground) parkingTarget = System.Math.Max(4, (int)(g.Count(CellFunction.Building) * (di == 0 ? 0.9f : di == 1 ? 0.6f : 0.35f) + 0.5f));
            // small plaza at the frontage, next to the building
            FrontPlaza(g, r.Range(1, di == 2 ? 4 : 3), r);
            FinishPaved(g, CellFunction.Walkway);
            return g.Count(CellFunction.Parking) > 0 || underground;
        }

        /// <summary>Car park in [x0,x1) x [z0,z1) with aisles along x: from the back, parking / road / parking rows; a
        /// drive column at dx (inside or at the edge of the area) runs from the street to the last road row. Rows left
        /// over next to the building stay open (walkway / planting).</summary>
        private static void CarParkRows(Grid g, int x0, int x1, int z0, int z1, int dx, DeterministicRandom r)
        {
            int w = g.W;
            if (z1 - z0 < 2 || x1 - x0 < 2) return;
            // planted edge strip along the far lot side when the area is wide
            var green = x1 - x0 >= 8 && r.Chance(0.5f);
            int gx = dx == 0 ? x1 - 1 : x0;
            var rows = new List<int>();
            var z = z1 - 1;
            var lastRoad = -1;
            while (z - z0 >= 1)
            {
                // P R P (three rows) or R P (two, single-loaded) at the end
                if (z - z0 >= 2) { rows.Add(z); rows.Add(z - 2); lastRoad = System.Math.Max(lastRoad, 0); SetRow(g, x0, x1, z, CellFunction.Parking); SetRow(g, x0, x1, z - 1, CellFunction.Road); SetRow(g, x0, x1, z - 2, CellFunction.Parking); z -= 3; }
                else { SetRow(g, x0, x1, z, CellFunction.Parking); SetRow(g, x0, x1, z - 1, CellFunction.Road); z -= 2; }
            }
            // drive from the street along dx, down to the farthest road row
            var far = -1;
            for (var zz = z1 - 1; zz >= z0; zz--) if (g[dx, zz] == CellFunction.Road) { far = zz; break; }
            if (far < 0) return;
            for (var zz = 0; zz <= far; zz++) if (g[dx, zz] != CellFunction.Building) g[dx, zz] = CellFunction.Road;
            if (green)
                for (var zz = z0; zz < z1; zz++)
                    if (g[gx, zz] == CellFunction.Parking || g[gx, zz] == CellFunction.Road && gx != dx) g[gx, zz] = CellFunction.Garden;
            Clean(g);
        }

        /// <summary>Car park in [x0,x1) x [z0,z1) with aisles along z straight from the street: parking / road / parking
        /// columns from the building side (buildingLeft: the building is left of x0); the front row of bays stays
        /// planted; one or two leftover columns become a single-loaded aisle or a planted strip on the lot edge.</summary>
        private static void CarParkColumns(Grid g, int x0, int x1, int z0, int z1, bool buildingLeft, DeterministicRandom r)
        {
            var n = x1 - x0;
            if (n < 2 || z1 - z0 < 2) return;
            var triples = n / 3;
            var rest = n - 3 * triples;
            // a walkway column along the building wall when one column is left over
            int start = buildingLeft ? x0 : x1 - 1, step = buildingLeft ? 1 : -1;
            var x = start;
            if (rest == 1) { for (var z = z0; z < z1; z++) g[x, z] = CellFunction.Walkway; x += step; }
            else if (rest == 2) { for (var z = z0; z < z1; z++) { g[x, z] = CellFunction.Walkway; } x += step; triples = n / 3; }
            for (var k = 0; k < triples; k++)
            {
                for (var z = z0; z < z1; z++)
                {
                    g[x, z] = z == 0 ? CellFunction.Garden : CellFunction.Parking;
                    g[x + step, z] = CellFunction.Road;
                    g[x + 2 * step, z] = z == 0 ? CellFunction.Garden : CellFunction.Parking;
                }
                x += 3 * step;
            }
            // leftover column on the lot edge: planting
            for (; buildingLeft ? x < x1 : x >= x0; x += step)
                for (var z = z0; z < z1; z++) g[x, z] = CellFunction.Garden;
            // the aisle's far end: no road into the back edge planting
            Clean(g);
        }

        private static void SetRow(Grid g, int x0, int x1, int z, CellFunction f)
        {
            if (z < 0 || z >= g.D) return;
            for (var x = x0; x < x1; x++) if (g[x, z] == CellFunction.Empty) g[x, z] = f;
        }

        /// <summary>Roads that do not reach the street become planting; bays without a road too.</summary>
        private static void Clean(Grid g)
        {
            int w = g.W;
            foreach (var comp in LayoutGrid.Components(g.ToLayout(), c => c == CellFunction.Road))
                if (comp[0] >= w) foreach (var i in comp) g.C[i] = CellFunction.Empty;
            var L = g.ToLayout();
            for (var i = 0; i < g.C.Length; i++)
                if (g.C[i] == CellFunction.Parking && !LayoutValidator.TouchesRoad(L, i % w, i / w)) g.C[i] = CellFunction.Empty;
        }

        private static void FrontPlaza(Grid g, int target, DeterministicRandom r)
        {
            int w = g.W;
            var best = -1;
            var bs = float.MinValue;
            for (var x = 0; x < w; x++)
            {
                if (g[x, 0] != CellFunction.Empty && g[x, 0] != CellFunction.Walkway) continue;
                var nb = (x > 0 && g[x - 1, 0] == CellFunction.Building ? 1 : 0) + (x < w - 1 && g[x + 1, 0] == CellFunction.Building ? 1 : 0)
                    + (g.D > 1 && g[x, 1] == CellFunction.Building ? 1 : 0);
                if (nb == 0) continue;
                var sc = nb + r.NextFloat();
                if (sc > bs) { bs = sc; best = x; }
            }
            if (best < 0) return;
            g[best, 0] = CellFunction.Plaza;
            for (var k = 1; k < target; k++)
            {
                var placed = false;
                foreach (var nx in new[] { best - k, best + k })
                    if (!placed && nx >= 0 && nx < w && (g[nx, 0] == CellFunction.Empty || g[nx, 0] == CellFunction.Walkway) && (g[nx + (nx < best ? 1 : -1), 0] == CellFunction.Plaza))
                    { g[nx, 0] = CellFunction.Plaza; placed = true; }
                if (!placed) break;
            }
        }

        /// <summary>Paved zones: walkway on the front row and along building walls, planting on the lot edges and
        /// everywhere else.</summary>
        private static void FinishPaved(Grid g, CellFunction pave)
        {
            int w = g.W, d = g.D;
            var L = g.ToLayout();
            for (var z = 0; z < d; z++)
                for (var x = 0; x < w; x++)
                {
                    if (g[x, z] != CellFunction.Empty) continue;
                    var byBuilding = false;
                    for (var k = 0; k < 4; k++)
                    {
                        int nx = x + LayoutGrid.Dx[k], nz = z + LayoutGrid.Dz[k];
                        if (g.In(nx, nz) && L[nx, nz] == CellFunction.Building) byBuilding = true;
                    }
                    var edge = x == 0 || x == w - 1 || z == d - 1;
                    g[x, z] = (z == 0 || byBuilding) && !(edge && z > 0) ? pave : CellFunction.Garden;
                }
        }

        // ------------------------------------------------------------------ industrial: shed + loading yard

        /// <summary>A shed on the street line (sometimes with a wider rear hall), a paved loading yard along its side
        /// (and back), a drive past the yard to the back and staff parking along the lot edge; planting on the
        /// remaining edges. Underground: no drive or parking, the yard stays next to the shed.</summary>
        private static bool Industrial(Grid g, Density density, bool underground, DeterministicRandom r, float goal, out int parkingTarget)
        {
            int w = g.W, d = g.D, area = w * d;
            parkingTarget = 0;
            if (underground) goal += 0.08f;
            var target = (int)(area * goal + 0.5f);
            var left = r.Chance(0.5f);
            var sd = Clamp(d - (r.Chance(0.5f) ? 0 : r.Range(1, 4)), 4, d);
            var sw = Clamp((int)(target / (float)sd + 0.5f), 3, w - (underground ? 2 : 4));
            var sx = left ? 0 : w - sw;
            var shape = r.NextFloat();
            if (shape < 0.35f)
            {
                // office block on the street, the shed behind it (the yard in front of the shed reaches the street)
                var od = 2;
                var ow = Clamp((int)(sw * r.Range(0.35f, 0.6f) + 0.5f), 2, sw - 2);
                var ox = left ? sx : sx + sw - ow;
                Wing(g, ox, 0, ox + ow, od);
                Wing(g, sx, od, sx + sw, System.Math.Min(d, sd + od));
            }
            else if (shape < 0.65f && sw >= 7)
            {
                // a main hall and a lower side hall, set back or shorter
                var hw = Clamp(sw / 3 + r.Range(-1, 2), 2, sw - 4);
                var hd = Clamp(sd - r.Range(2, 5), 3, sd);
                var hx = left ? sx + sw - hw : sx;
                var mx = left ? sx : sx + hw;
                Wing(g, mx, 0, mx + sw - hw, sd);
                Wing(g, hx, 0, hx + hw, hd);
            }
            else
            {
                Wing(g, sx, 0, sx + sw, sd);
                // a rear hall reaching further across (L), or a loading recess at the front corner on the yard side
                if (sd < d - 1 && r.Chance(0.6f))
                {
                    var ew = Clamp(sw + r.Range(1, 4), sw, w - (underground ? 2 : 4));
                    var ex = left ? 0 : w - ew;
                    Wing(g, ex, sd - 2, ex + ew, sd);
                }
                else if (sw >= 5 && sd >= 5)
                {
                    int rw = r.Range(2, 4), rd = r.Range(2, 4);
                    var rx = left ? sx + sw - rw : sx;
                    g.Fill(rx, 0, rx + rw, rd, CellFunction.Empty);
                }
            }
            int bx0 = w, bx1 = 0, bz1 = 0;
            for (var z = 0; z < d; z++)
                for (var x = 0; x < w; x++)
                    if (g[x, z] == CellFunction.Building) { bx0 = System.Math.Min(bx0, x); bx1 = System.Math.Max(bx1, x + 1); bz1 = System.Math.Max(bz1, z + 1); }
            // the yard: open cells in the building's bounding box, columns along its free side, a row behind it
            g.Fill(bx0, 0, bx1, bz1, CellFunction.Walkway, true);
            int fx0 = left ? bx1 : 0, fx1 = left ? w : bx0;
            var fw = fx1 - fx0;
            int step = left ? 1 : -1, x0 = left ? fx0 : fx1 - 1;
            var yard = underground ? Clamp(fw, 1, 3) : Clamp(r.Range(1, fw >= 7 ? 4 : 3), 1, System.Math.Max(1, fw - 2));
            var xc = x0;
            for (var k = 0; k < yard; k++, xc += step) for (var z = 0; z < d; z++) g.Fill(xc, z, xc + 1, z + 1, CellFunction.Walkway, true);
            if (bz1 < d) g.Fill(0, bz1, w, System.Math.Min(d, bz1 + 2), CellFunction.Walkway, true);
            if (!underground)
            {
                // drive past the yard to the back; staff parking beyond it (P, or P | P R P)
                var rest = fw - yard;
                if (rest >= 2)
                {
                    for (var z = 0; z < d; z++) if (g[xc, z] == CellFunction.Empty || g[xc, z] == CellFunction.Walkway && z >= bz1) g[xc, z] = CellFunction.Road;
                    // bays along the drive, a second aisle when there is room; the far end of the bays a few rows
                    // short of the back now and then (planting behind)
                    var cols = rest >= 5 ? new[] { CellFunction.Parking, CellFunction.Parking, CellFunction.Road, CellFunction.Parking }
                        : rest >= 3 && r.Chance(0.5f) ? new[] { CellFunction.Parking, CellFunction.Garden } : new[] { CellFunction.Parking };
                    var pEnd = d - (r.Chance(0.4f) ? r.Range(1, 3) : 0);
                    for (var k = 0; k < cols.Length; k++)
                    {
                        var xx = xc + (k + 1) * step;
                        for (var z = cols[k] == CellFunction.Road ? 0 : 1; z < pEnd; z++)
                            if (g.In(xx, z) && g[xx, z] == CellFunction.Empty) g[xx, z] = cols[k];
                    }
                }
                Clean(g);
                parkingTarget = System.Math.Max(4, (int)(g.Count(CellFunction.Building) * 0.2f));
            }
            for (var i = 0; i < g.C.Length; i++) if (g.C[i] == CellFunction.Empty) g.C[i] = CellFunction.Garden;
            return true;
        }

        // ------------------------------------------------------------------ low-density housing

        private static bool Houses(Grid g, bool underground, DeterministicRandom r, out int parkingTarget)
        {
            int w = g.W, d = g.D;
            parkingTarget = 0;
            int bx0 = 0, bx1 = w;
            var roll = r.NextFloat();
            var hd = r.Chance(0.6f) ? 2 : 3; // house depth
            // side driveway with a few bays
            var drive = !underground;
            var dx = r.Chance(0.5f) ? 0 : w - 1;
            if (drive)
            {
                var px = dx == 0 ? 1 : w - 2;
                var bays = Clamp(w / 4, 2, 4);
                for (var z = 0; z <= bays; z++) g[dx, z] = CellFunction.Road;
                for (var z = 1; z <= bays; z++) g[px, z] = CellFunction.Parking;
                parkingTarget = bays;
                if (dx == 0) bx0 = 2; else bx1 = w - 2;
            }
            var W = bx1 - bx0;
            if (roll < 0.5f)
            {
                // a row of terraced / semi-detached houses along the frontage, pairs stepped back alternately
                var len = Clamp((int)(W * r.Range(0.7f, 1.01f)), 4, W);
                var x0 = bx0 + (dx == 0 ? W - len : 0);
                if (!drive) x0 = bx0 + r.Range(0, W - len + 1);
                var stagger = r.Chance(0.6f);
                var pair = r.Chance(0.5f) ? 2 : 3;
                var phase = r.Range(0, 2);
                for (var x = x0; x < x0 + len; x++)
                {
                    var back = stagger && ((x - x0) / pair + phase) % 2 == 1 ? 1 : 0;
                    g.Fill(x, back, x + 1, back + hd, CellFunction.Building);
                }
            }
            else if (roll < 0.8f && W >= 8 && d >= hd + 4)
            {
                // a court of terraces around a shared green; private gardens behind the side rows
                var inset = r.Range(1, 3);
                int x0 = bx0 + (dx == 0 ? 0 : inset), x1 = bx1 - (dx == 0 ? inset : 0);
                if (!drive) { x0 = bx0 + inset; x1 = bx1 - inset; }
                if (x1 - x0 < 2 * hd + 3) return false;
                var ls = Clamp(r.Range(3, d - hd), 2, d - hd - 1);
                g.Fill(x0, 0, x1, hd, CellFunction.Building);
                g.Fill(x0, hd, x0 + 2, hd + ls, CellFunction.Building);
                g.Fill(x1 - 2, hd, x1, hd + ls, CellFunction.Building);
            }
            else
            {
                // a villa: main block and wings
                var mw = Clamp(r.Range(4, 7), 3, W);
                var md = Clamp(r.Range(3, 4), 2, d - 2);
                var mx = bx0 + (dx == 0 ? W - mw - r.Range(0, System.Math.Max(1, W - mw)) / 2 : r.Range(0, System.Math.Max(1, W - mw)) / 2);
                if (!drive) mx = bx0 + (W - mw) / 2;
                g.Fill(mx, 0, mx + mw, md, CellFunction.Building);
                var wl = Clamp(r.Range(2, 5), 2, d - md - 1);
                var wroll = r.NextFloat();
                if (wroll < 0.5f) { g.Fill(mx, md, mx + 2, md + wl, CellFunction.Building); g.Fill(mx + mw - 2, md, mx + mw, md + wl, CellFunction.Building); }
                else
                {
                    // side wings along the front
                    var sw = Clamp(r.Range(2, 4), 1, 4);
                    if (mx - sw >= bx0) g.Fill(mx - sw, 0, mx, 2, CellFunction.Building);
                    if (mx + mw + sw <= bx1) g.Fill(mx + mw, 0, mx + mw + sw, 2, CellFunction.Building);
                }
            }
            // gardens everywhere else
            for (var i = 0; i < g.C.Length; i++) if (g.C[i] == CellFunction.Empty) g.C[i] = CellFunction.Garden;
            return true;
        }

        // ------------------------------------------------------------------ scoring

        /// <summary>Mean depth (cells) of the open ground behind the last building cell of each column.</summary>
        private static float BackGardenDepth(LotLayout L)
        {
            int w = L.Width, d = L.Depth, sum = 0;
            for (var x = 0; x < w; x++)
            {
                var last = -1;
                for (var z = 0; z < d; z++) if (L[x, z] == CellFunction.Building) last = z;
                sum += d - 1 - last;
            }
            return (float)sum / w;
        }


        private static float Score(LotLayout L, float goal, int parkingTarget, DeterministicRandom r)
        {
            int w = L.Width, d = L.Depth, n = w * d;
            var s = 0f;
            var cov = (float)L.Count(CellFunction.Building) / n;
            s -= 6f * System.Math.Abs(cov - goal);
            if (parkingTarget > 0)
            {
                var met = (float)L.Count(CellFunction.Parking) / parkingTarget;
                s -= met < 1f ? 2f * (1f - met) : 0.3f * (met - 1f);
            }
            // no walled-in gardens (enclosed open space should be courtyards)
            foreach (var comp in LayoutGrid.Components(L, c => c != CellFunction.Building))
                if (comp[0] >= w && !OnLotEdge(comp, w, d)) foreach (var i in comp) if (L[i % w, i / w] == CellFunction.Garden) { s -= 2f; break; }
            // courtyards: rectangular, at least 3 x 3
            foreach (var comp in LayoutGrid.Components(L, c => c == CellFunction.Courtyard))
            {
                int minX = w, maxX = -1, minZ = d, maxZ = -1;
                foreach (var i in comp) { int x = i % w, z = i / w; if (x < minX) minX = x; if (x > maxX) maxX = x; if (z < minZ) minZ = z; if (z > maxZ) maxZ = z; }
                int cw = maxX - minX + 1, cd = maxZ - minZ + 1;
                if (cw * cd != comp.Count) s -= 0.5f;
                if (cw < 3 || cd < 3) s -= System.Math.Min(cw, cd) <= 1 ? 2f : 0.6f;
            }
            return s + r.Range(0f, 0.5f);
        }
    }
}
