using System;
using System.Collections.Generic;
using Architecte.Core.Config;
using Architecte.Core.Math;

namespace Architecte.Core.Layout
{
    /// <summary>Generator v3 lot planner ("plot growth"): believable, varied urban plots, especially on big lots.
    /// <para>Design taste first (<see cref="Personalise"/>): one coverage goal, frontage goal, wing thickness and growth
    /// temperament per design seed, so best-of-N does not converge on one "optimal" plot per lot size.</para>
    /// <para>One candidate plot is made in four steps:</para>
    /// <list type="number">
    /// <item><b>Seeds.</b> K building masses, K from the lot area and the zone (<see cref="Profile.AreaPerMass"/>). The first
    /// sits on the street line; the others are placed Poisson-disc style (at least <c>ThickMax + 2</c> cells from every
    /// other mass), weighted towards the street (street-facing zones) or along the side and back lot lines (perimeter
    /// zones). Some candidates first reserve a driveway corridor from the street that buildings may not take.</item>
    /// <item><b>Growth.</b> Masses grow competitively, one strip at a time: a wing (rectangle) lengthens along its axis,
    /// thickens up to the design's wing thickness (shops, offices and sheds: halls, both ways up to the zone maximum), or
    /// sprouts a new square wing at an end (L / U / rings) or the middle (T / combs) of a long side. Masses keep a
    /// one-cell gap from each other unless their zone lets them merge (perimeter blocks), and grow until each has its
    /// share of the coverage goal. Weights: frontage first for street-facing zones, lot edges for perimeter zones, fewer
    /// outline corners and no one-cell slots (calm, aligned footprints), less depth, plus noise. Wing zones never get a
    /// building cell more than <see cref="Profile.MaxDepth"/> cells from open air (an op that would is undone and banned).</item>
    /// <item><b>Links.</b> The building must be one 4-connected group touching the front row (<see cref="LayoutValidator"/>),
    /// so separate masses are joined to the street-front mass by the shortest one-cell connector (a link wing). Multiple
    /// separate buildings per lot are deliberately not produced: one zoned building = one prefab with one set of renters,
    /// and the validator, repair, props, basement parking and styles all assume one connected footprint.</item>
    /// <item><b>Open space and circulation.</b> Tiny enclosed pockets are built over; other enclosed pockets become
    /// courtyards (small, well enclosed) or gardens / yards. Offices get their forecourt plaza first. In the open space
    /// reachable from the street a parking area is grown by region growth (behind the building, or in front for some
    /// houses, shops and sheds), laid out as double-loaded aisles (parking / road / parking, the orientation and offset
    /// with most bays per road cell), and its aisles are joined to the street by one-cell driveways that prefer to run
    /// along buildings, lot edges and the reserved corridor ("roads around"); stubs that serve nothing are pruned and the
    /// drives are lined with bays; up to three areas until the target is nearly met. Then plazas at the building front
    /// (shops, mixed use), walkway passages in one-cell gaps between walls, and the zone's default open space (gardens,
    /// or paved yards with optional planted edges for shops and industry). Underground parking mode plans no surface
    /// parking and no driveways.</item>
    /// </list>
    /// <para>Best of N: <see cref="Candidates"/> candidates are made from forks of the rng, every candidate is checked by
    /// the validator (any error or warning rejects it) and scored (coverage vs. its goal, frontage, outline corners and
    /// slots, few and chunky footprint rectangles, parking target met with about two bays per road cell, few and generous
    /// open areas, no one-cell pockets, short links, an office forecourt); the best wins (ties: the earlier candidate). If
    /// none passes, a plain street-front bar is returned (not seen in tests). Pure function of (size, zone, density,
    /// parking mode, rng); integer and plain float arithmetic only, so it is deterministic on every runtime.</para></summary>
    internal static class PlotGrowthPlanner
    {
        public const int Candidates = 8;

        /// <summary>Tuning hook (per thread): when set, candidates append notes (rejections, targets) here.</summary>
        [ThreadStatic] internal static System.Text.StringBuilder? Debug;

        /// <summary>Zone x density tuning.</summary>
        internal sealed class Profile
        {
            public float CovMin, CovMax;      // building ground coverage (share of the lot)
            public int ThickMin, ThickMax;    // wing short side, cells
            public int WingMaxLen = 10;       // wing long side, cells (the street-front wing may span the lot)
            public int AreaPerMass = 30;      // lot cells per building mass
            public int MaxMasses = 4;
            public int MaxCells = int.MaxValue; // cap on building cells (houses)
            public float FrontMin, FrontMax;  // frontage share of the first mass's starting wing
            public float SproutWeight = 0.3f; // wing branching
            public float DeepWeight = 0.5f;   // growth away from the street
            public float MergeChance;         // chance that two masses may touch (perimeter blocks)
            public float ParkingShare;        // share of the street-side open cells used for parking (surface mode)
            public int MinParking;            // at least this many parking cells when there is room
            public int ParkingMinArea = 6;    // no surface parking on smaller lots
            public float FrontLotChance;      // parking in front of the building
            public float PlazaMin, PlazaMax;  // plaza cells per 6 cells of frontage
            public bool Courtyards;           // enclosed pockets become courtyards (else the default open space)
            public CellFunction Fill = CellFunction.Garden;
            public float FrontageTarget = 0.6f; // building share of the front row
            public float GreenEdgeChance;     // paved zones: chance of planted strips along the back / side edges
            public float PerimeterBias;       // 0..1: growth hugs the side and back lot lines (perimeter blocks)
            public bool Halls;                // masses are blocks (both sides up to ThickMax), not thin wings
            public bool FrontWingCap;         // the street-front wing obeys WingMaxLen too (houses)
            public int MaxDepth;              // > 0: no building cell further than this from open air (Chebyshev, cells)
            public Profile Clone() => (Profile)MemberwiseClone();
        }

        internal static Profile For(ZoneKind zone, Density density)
        {
            int di = density == Density.Low ? 0 : density == Density.Medium ? 1 : 2;
            switch (zone)
            {
                case ZoneKind.Residential:
                    if (di == 0)
                        return new Profile
                        {
                            CovMin = 0.18f, CovMax = 0.32f, ThickMin = 2, ThickMax = 3, WingMaxLen = 5, AreaPerMass = 1000, MaxMasses = 1, MaxCells = 20,
                            FrontMin = 0.3f, FrontMax = 0.6f, SproutWeight = 0.5f, DeepWeight = 0.5f, MinParking = 1, ParkingShare = 0.08f,
                            FrontLotChance = 0.7f, FrontageTarget = 0.45f, FrontWingCap = true, ParkingMinArea = 4,
                        };
                    return di == 1
                        ? new Profile
                        {
                            CovMin = 0.38f, CovMax = 0.52f, ThickMin = 2, ThickMax = 3, WingMaxLen = 9, AreaPerMass = 60, MaxMasses = 3,
                            FrontMin = 0.6f, FrontMax = 1f, SproutWeight = 0.3f, DeepWeight = 0.35f, MergeChance = 0.3f, ParkingShare = 0.15f, ParkingMinArea = 20,
                            Courtyards = true, FrontageTarget = 0.75f, PerimeterBias = 0.5f, MaxDepth = AutoLayoutGenerator.LargeLotWingDepth,
                        }
                        : new Profile
                        {
                            CovMin = 0.45f, CovMax = 0.62f, ThickMin = 2, ThickMax = 3, WingMaxLen = 12, AreaPerMass = 55, MaxMasses = 3,
                            FrontMin = 0.7f, FrontMax = 1f, SproutWeight = 0.35f, DeepWeight = 0.45f, MergeChance = 0.6f, ParkingShare = 0.12f, ParkingMinArea = 30,
                            Courtyards = true, FrontageTarget = 0.8f, PerimeterBias = 0.9f, MaxDepth = AutoLayoutGenerator.LargeLotWingDepth,
                        };
                case ZoneKind.MixedUse:
                {
                    var p = For(ZoneKind.Residential, di == 2 ? Density.High : Density.Medium);
                    if (di == 0) { p.CovMin -= 0.05f; p.CovMax -= 0.05f; p.PerimeterBias = 0.25f; p.SproutWeight = 0.25f; }
                    p.FrontageTarget = 0.85f;
                    p.FrontMin = 0.75f;
                    p.PlazaMin = di == 2 ? 0.5f : 0f; p.PlazaMax = di == 2 ? 2f : 1f;
                    return p;
                }
                case ZoneKind.Commercial:
                    return new Profile
                    {
                        CovMin = di == 0 ? 0.32f : di == 1 ? 0.42f : 0.55f,
                        CovMax = di == 0 ? 0.45f : di == 1 ? 0.56f : 0.72f,
                        ThickMin = 2, ThickMax = di == 0 ? 4 : di == 1 ? 5 : 6, WingMaxLen = 10, AreaPerMass = 40, MaxMasses = 3,
                        FrontMin = 0.4f, FrontMax = di == 2 ? 1f : 0.8f, SproutWeight = 0.15f, DeepWeight = 0.5f, MergeChance = 0.3f,
                        ParkingShare = di == 0 ? 0.55f : di == 1 ? 0.45f : 0.3f, FrontLotChance = di == 0 ? 0.35f : di == 1 ? 0.25f : 0.1f,
                        PlazaMin = 0.5f, PlazaMax = 2f, Fill = CellFunction.Walkway, FrontageTarget = di == 0 ? 0.55f : di == 1 ? 0.65f : 0.8f,
                        GreenEdgeChance = 0.5f, Halls = true, PerimeterBias = 0.3f,
                    };
                case ZoneKind.Office:
                    return new Profile
                    {
                        CovMin = di == 0 ? 0.3f : di == 1 ? 0.4f : 0.45f,
                        CovMax = di == 0 ? 0.45f : di == 1 ? 0.55f : 0.6f,
                        ThickMin = 2, ThickMax = di == 2 ? 4 : 3, WingMaxLen = 9, AreaPerMass = 36, MaxMasses = 3,
                        FrontMin = 0.4f, FrontMax = 0.75f, SproutWeight = 0.35f, DeepWeight = 0.5f, MergeChance = 0.3f,
                        ParkingShare = 0.35f, ParkingMinArea = 9, PlazaMin = 1f, PlazaMax = 3f, Courtyards = true, FrontageTarget = 0.5f, Halls = true, PerimeterBias = 0.2f, MaxDepth = AutoLayoutGenerator.LargeLotWingDepth + 1,
                    };
                default: // Industrial
                    return new Profile
                    {
                        CovMin = di == 0 ? 0.38f : di == 1 ? 0.45f : 0.5f,
                        CovMax = di == 0 ? 0.52f : di == 1 ? 0.6f : 0.65f,
                        ThickMin = di == 0 ? 2 : 3, ThickMax = di == 0 ? 4 : di == 1 ? 5 : 6, WingMaxLen = 10, AreaPerMass = 30, MaxMasses = 4,
                        FrontMin = 0.3f, FrontMax = 0.7f, SproutWeight = 0.2f, DeepWeight = 0.6f, MergeChance = 0.2f,
                        ParkingShare = 0.4f, FrontLotChance = 0.3f, Fill = CellFunction.Walkway, FrontageTarget = 0.5f, GreenEdgeChance = 0.25f, Halls = true, PerimeterBias = 0.4f,
                    };
            }
        }

        // ------------------------------------------------------------------ entry point

        /// <summary>The best of <see cref="Candidates"/> candidate plots for an empty lot. Every cell is assigned. Always
        /// returns a layout; if no candidate passes the validator (never seen; e.g. a pathological size) a plain
        /// front-row building with the zone's open space behind it is returned.</summary>
        public static LotLayout Plan(int w, int d, ZoneKind zone, Density density, bool underground, DeterministicRandom rng)
            => Plan(w, d, zone, density, underground, rng, true);

        /// <param name="archetypes">false: free growth only, also on big lots (partial manual fallback).</param>
        public static LotLayout Plan(int w, int d, ZoneKind zone, Density density, bool underground, DeterministicRandom rng, bool archetypes)
        {
            var prof = Personalise(For(zone, density), rng.Fork(0x7A57E));
            LotLayout? best = null;
            var bestScore = float.MinValue;
            // big lots: composed block archetypes (BlockArchetypes); growth only if none of them passes
            var arche = archetypes ? BlockArchetypes.For(w, d, zone, density) : BlockArchetypes.Kind.None;
            if (arche != BlockArchetypes.Kind.None)
                for (var c = 0; c < Candidates; c++)
                {
                    var r = rng.Fork(0xB10C0000UL + (ulong)c);
                    var cand = BlockArchetypes.Candidate(arche, w, d, zone, density, prof, underground, r, out var score);
                    if (cand == null) continue;
                    if (best == null || score > bestScore) { best = cand; bestScore = score; }
                }
            if (best != null) return best;
            for (var c = 0; c < Candidates; c++)
            {
                var r = rng.Fork((ulong)c + 1);
                var cand = Candidate(w, d, zone, prof, underground, r, out var score);
                if (cand == null) continue;
                if (best == null || score > bestScore) { best = cand; bestScore = score; }
            }
            if (best == null) Debug?.AppendLine($"FALLBACK {w}x{d} {zone} {density} {underground}");
            return best ?? Fallback(w, d, prof);
        }

        /// <summary>Design-level taste drawn once per design, so that best-of-N does not always converge on the same
        /// "optimal" plot for a lot size: a coverage goal inside the zone's range, a frontage goal around the zone's
        /// target, and (for wing zones) one wing thickness.</summary>
        internal static Profile Personalise(Profile p, DeterministicRandom r)
        {
            var q = p.Clone();
            var goal = r.Range(p.CovMin, p.CovMax);
            q.CovMin = System.Math.Max(p.CovMin, goal - 0.04f);
            q.CovMax = System.Math.Min(p.CovMax, goal + 0.04f);
            var f = p.FrontageTarget + r.Range(-0.2f, 0.2f);
            q.FrontageTarget = f < 0.25f ? 0.25f : f > 1f ? 1f : f;
            var t = r.Range(p.ThickMin, p.ThickMax + 1);
            if (!p.Halls) { q.ThickMin = t; q.ThickMax = t; }
            else q.ThickMax = System.Math.Max(p.ThickMin, t + 1 > p.ThickMax ? p.ThickMax : t + 1);
            q.PerimeterBias = p.PerimeterBias * r.Range(0.6f, 1.2f);
            q.SproutWeight = p.SproutWeight * r.Range(0.5f, 1.6f);
            q.DeepWeight = p.DeepWeight * r.Range(0.7f, 1.4f);
            return q;
        }

        private static LotLayout Fallback(int w, int d, Profile p)
        {
            var l = new LotLayout(w, d);
            for (var z = 0; z < d; z++)
                for (var x = 0; x < w; x++)
                    l[x, z] = z == 0 || d == 1 ? CellFunction.Building : p.Fill;
            return l;
        }

        // ------------------------------------------------------------------ candidate

        private struct Rect
        {
            public int X0, Z0, X1, Z1; // [X0, X1) x [Z0, Z1)
            public Rect(int x0, int z0, int x1, int z1) { X0 = x0; Z0 = z0; X1 = x1; Z1 = z1; }
            public int W => X1 - X0;
            public int D => Z1 - Z0;
        }

        private sealed class Mass
        {
            public readonly List<Rect> Wings = new List<Rect>();
            public int Cells;
            public int Quota;
            public readonly List<int> Axes = new List<int>(); // per wing: 0 = long side along x, 1 = along z
            public int Group; // masses of one group may touch
            public int T;     // wing thickness (halls: largest block side)
            public bool Front;
        }

        /// <summary>Planning state of one candidate.</summary>
        private sealed class Site
        {
            public readonly int W, D, N;
            public readonly int[] Owner;      // mass index, -1 open
            public readonly bool[] Reserved;  // driveway corridor: no building
            public readonly List<Mass> Masses = new List<Mass>();
            public Site(int w, int d)
            {
                W = w; D = d; N = w * d;
                Owner = new int[N];
                Reserved = new bool[N];
                for (var i = 0; i < N; i++) Owner[i] = -1;
            }
            public bool In(int x, int z) => x >= 0 && z >= 0 && x < W && z < D;
        }

        internal static LotLayout? Candidate(int w, int d, ZoneKind zone, Profile p, bool underground, DeterministicRandom r, out float score)
        {
            score = 0f;
            var s = new Site(w, d);
            var area = w * d;
            var wantParking = !underground && (p.ParkingShare > 0f || p.MinParking > 0) && area >= p.ParkingMinArea && w >= 2;
            var frontLot = wantParking && r.Chance(p.FrontLotChance);
            var thickMax = System.Math.Max(1, System.Math.Min(p.ThickMax, System.Math.Min(w, d)));
            var thickMin = System.Math.Min(p.ThickMin, thickMax);
            if (w <= 2 || d <= 2 || area <= 12) thickMin = 1;

            // ---- 0. driveway corridor (some candidates): a side or interior column kept free from the street back
            if (wantParking && w >= 3 && d >= 2 && r.Chance(0.55f))
            {
                var roll = r.NextFloat();
                var cx = roll < 0.4f ? 0 : roll < 0.8f ? w - 1 : r.Range(1, w - 1);
                var depth = frontLot ? 1 : r.Range(System.Math.Max(1, d / 2), d + 1);
                for (var z = 0; z < depth; z++) s.Reserved[z * w + cx] = true;
            }

            // ---- 1. seeds
            var coverage = r.Range(p.CovMin, p.CovMax);
            var target = Clamp((int)(area * coverage + 0.5f), 1, System.Math.Min(area, p.MaxCells));
            var k = Clamp((int)((float)area / p.AreaPerMass + r.Range(-0.5f, 0.5f) + 0.5f), 1, p.MaxMasses);
            if (target < 6) k = 1;
            // one wing thickness for the whole plot (halls: per mass, up to thickMax)
            var plotT = r.Range(thickMin, thickMax + 1);

            // first mass: on the street line (behind a front parking lot it would not face the street, so it stays at z = 0)
            {
                var fw = Clamp((int)(w * r.Range(p.FrontMin, p.FrontMax) + 0.5f), 1, w);
                if (p.FrontWingCap) fw = System.Math.Min(fw, p.WingMaxLen);
                if (frontLot) fw = System.Math.Min(fw, System.Math.Max(1, w - 2));
                var fd = p.Halls ? r.Range(thickMin, thickMax + 1) : plotT;
                if (fd >= d && d > 1 && (wantParking || p.Fill == CellFunction.Garden)) fd = d - 1;
                fd = Clamp(fd, 1, d);
                if (fw * fd > target) fw = Clamp(target / fd, 1, w);
                var side = r.NextFloat();
                var x0 = side < 0.35f ? 0 : side < 0.7f ? w - fw : r.Range(0, w - fw + 1);
                var m0 = new Mass { Front = true, T = p.Halls ? thickMax : plotT };
                var placed = PlaceRect(s, m0, new Rect(x0, 0, x0 + fw, fd), fw >= fd ? 0 : 1, 0);
                // trim away from a reserved corridor
                for (var t = 0; t <= w - fw && !placed; t++)
                    foreach (var xx in new[] { t, w - fw - t })
                        if (!placed && PlaceRect(s, m0, new Rect(xx, 0, xx + fw, fd), fw >= fd ? 0 : 1, 0)) placed = true;
                for (var shrink = fw - 1; shrink >= 1 && !placed; shrink--)
                    for (var xx = 0; xx + shrink <= w && !placed; xx++)
                        if (PlaceRect(s, m0, new Rect(xx, 0, xx + shrink, fd), shrink >= fd ? 0 : 1, 0)) placed = true;
                if (!placed) return null;
                s.Masses.Add(m0);
            }

            var spacing = thickMax + 2;
            for (var m = 1; m < k; m++)
            {
                var t = p.Halls ? r.Range(thickMin, thickMax + 1) : plotT;
                var len = System.Math.Min(p.WingMaxLen, t + r.Range(1, 3));
                var orientRoll = r.NextFloat();
                // candidate origins (both orientations): far enough from every mass, weighted towards the
                // street (street-facing zones) or the lot edges (perimeter zones)
                var total = 0f;
                var weights = new float[2 * area];
                for (var axis = 0; axis < 2; axis++)
                {
                    int rw = axis == 0 ? len : t, rd = axis == 0 ? t : len;
                    for (var z = 0; z + rd <= d; z++)
                        for (var x = 0; x + rw <= w; x++)
                        {
                            if (!RectFree(s, new Rect(x, z, x + rw, z + rd), -1, spacing)) continue;
                            var front = 1f - (float)z / d;
                            var wt = 0.3f + p.FrontageTarget * front * front + (1f - p.FrontageTarget) * (1f - front) * 0.6f;
                            var side = x == 0 || x + rw == w;
                            var back = z + rd == d;
                            if (side) wt *= 1f + p.PerimeterBias * (axis == 1 ? 3f : 1f);   // along the side line
                            if (back) wt *= 1f + p.PerimeterBias * (axis == 0 ? 3f : 1f);   // along the back line
                            if (!side && !back) wt *= 1f - 0.9f * p.PerimeterBias;
                            wt *= axis == 0 ? orientRoll + 0.25f : 1.25f - orientRoll;
                            weights[axis * area + z * w + x] = wt;
                            total += wt;
                        }
                }
                if (total <= 0f) break;
                var pick = r.NextFloat() * total;
                var at = -1;
                for (var i = 0; i < 2 * area; i++)
                {
                    if (weights[i] <= 0f) continue;
                    at = i;
                    pick -= weights[i];
                    if (pick < 0f) break;
                }
                var ax = at / area;
                int cx0 = at % area % w, cz0 = at % area / w;
                var mass = new Mass { Group = s.Masses.Count, T = p.Halls ? System.Math.Max(t, r.Range(t, thickMax + 1)) : t };
                var rect = ax == 0 ? new Rect(cx0, cz0, cx0 + len, cz0 + t) : new Rect(cx0, cz0, cx0 + t, cz0 + len);
                if (!PlaceRect(s, mass, rect, ax, s.Masses.Count)) continue;
                s.Masses.Add(mass);
            }
            // merging: masses may join their neighbour's group (perimeter blocks)
            for (var m = 1; m < s.Masses.Count; m++)
                if (r.Chance(p.MergeChance)) s.Masses[m].Group = s.Masses[r.Range(0, m)].Group;

            // quotas
            {
                var shares = new float[s.Masses.Count];
                var sum = 0f;
                for (var m = 0; m < shares.Length; m++) { shares[m] = (m == 0 ? 1.4f : 1f) * r.Range(0.7f, 1.3f); sum += shares[m]; }
                for (var m = 0; m < shares.Length; m++)
                    s.Masses[m].Quota = System.Math.Max(s.Masses[m].Cells, (int)(target * shares[m] / sum + 0.5f));
            }

            // ---- 2. growth
            Grow(s, p, thickMin, thickMax, r);

            // ---- 3. links: one connected building touching the front row
            var b = new bool[area];
            for (var i = 0; i < area; i++) b[i] = s.Owner[i] >= 0;
            var links = Link(s, b);
            if (links < 0) return null;

            // ---- 4. open space
            var cells = new CellFunction[area];
            for (var i = 0; i < area; i++) cells[i] = b[i] ? CellFunction.Building : CellFunction.Empty;
            var layout = new LotLayout(w, d, cells);
            var parkingTarget = 0;
            var plazaFirst = p.PlazaMin >= 1f; // offices: the forecourt is part of the design, parking fits around it
            if (plazaFirst) PlanPlaza(layout, p, r);
            if (wantParking)
            {
                // from all open cells, so a candidate whose building walls off the street side scores badly
                var open = area - layout.Count(CellFunction.Building);
                parkingTarget = System.Math.Max(p.MinParking, (int)(open * p.ParkingShare + 0.5f));
                // houses: a driveway with one to three bays, not a car park
                if (p.MinParking > 0 && parkingTarget > p.MinParking + 1 + (area >= 48 ? 1 : 0)) parkingTarget = p.MinParking + 1 + (area >= 48 ? 1 : 0);
                // a second or third area when the first could not take the target (big lots, awkward yards)
                for (var pass = 0; pass < 3 && parkingTarget > 0; pass++)
                {
                    var have = layout.Count(CellFunction.Parking);
                    if (have * 5 >= parkingTarget * 4) break;
                    PlanParking(layout, s.Reserved, parkingTarget - have, frontLot && pass == 0, r);
                    if (layout.Count(CellFunction.Parking) == have) break;
                }
            }
            if (!plazaFirst) PlanPlaza(layout, p, r);
            FinishOpenSpace(layout, zone, p, r);

            // ---- 5. validate and score
            if (p.MaxDepth > 0)
                foreach (var dd in AutoLayoutGenerator.BuildingDepth(layout))
                    if (dd > p.MaxDepth) { if (Debug != null) Debug.AppendLine("too deep"); return null; }
            var issues = LayoutValidator.Validate(layout);
            if (Debug != null) { Debug.AppendLine($"target {target} k {k} masses {s.Masses.Count} parkingTarget {parkingTarget} frontLot {frontLot} links {links}"); foreach (var i in issues) Debug.AppendLine("  " + i); }
            if (issues.Count > 0) return null;
            score = Score(layout, p, coverage, k, parkingTarget, links);
            if (p.PlazaMin >= 1f && layout.Count(CellFunction.Plaza) == 0) score -= 1.5f; // offices: a forecourt
            return layout;
        }

        // ------------------------------------------------------------------ growth

        private static bool CanClaim(Site s, int x, int z, int massIndex, int spacing)
        {
            if (!s.In(x, z)) return false;
            var i = z * s.W + x;
            if (s.Reserved[i]) return false;
            var o = s.Owner[i];
            if (o >= 0) return o == massIndex || (massIndex >= 0 && s.Masses.Count > massIndex && SameGroup(s, o, massIndex));
            var group = massIndex >= 0 && massIndex < s.Masses.Count ? s.Masses[massIndex].Group : -1;
            for (var dz = -spacing + 1; dz < spacing; dz++)
                for (var dx = -spacing + 1; dx < spacing; dx++)
                {
                    if (dx == 0 && dz == 0) continue;
                    int nx = x + dx, nz = z + dz;
                    if (!s.In(nx, nz)) continue;
                    var no = s.Owner[nz * s.W + nx];
                    if (no < 0 || no == massIndex) continue;
                    if (group >= 0 && s.Masses[no].Group == group) continue;
                    return false;
                }
            return true;
        }

        private static bool SameGroup(Site s, int a, int b) => s.Masses[a].Group == s.Masses[b].Group;

        /// <summary>All cells of rect claimable by massIndex with the given clearance (2 = one free cell between masses).</summary>
        private static bool RectFree(Site s, Rect rc, int massIndex, int spacing)
        {
            for (var z = rc.Z0; z < rc.Z1; z++)
                for (var x = rc.X0; x < rc.X1; x++)
                    if (!CanClaim(s, x, z, massIndex, spacing)) return false;
            return true;
        }

        private static bool PlaceRect(Site s, Mass m, Rect rc, int axis, int massIndex)
        {
            if (rc.X0 < 0 || rc.Z0 < 0 || rc.X1 > s.W || rc.Z1 > s.D || rc.W <= 0 || rc.D <= 0) return false;
            for (var z = rc.Z0; z < rc.Z1; z++)
                for (var x = rc.X0; x < rc.X1; x++)
                {
                    var i = z * s.W + x;
                    if (s.Reserved[i] || (s.Owner[i] >= 0 && s.Owner[i] != massIndex)) return false;
                }
            for (var z = rc.Z0; z < rc.Z1; z++)
                for (var x = rc.X0; x < rc.X1; x++)
                {
                    var i = z * s.W + x;
                    if (s.Owner[i] != massIndex) { s.Owner[i] = massIndex; m.Cells++; }
                }
            m.Wings.Add(rc);
            m.Axes.Add(axis);
            return true;
        }

        private struct Op
        {
            public int Mass, Wing; // Wing = -1 for a sprout
            public Rect Rect;      // the wing's new rect (extension) or the new wing (sprout)
            public int Axis;       // sprout axis
            public float Weight;
        }

        /// <summary>Share of the given cells (rect minus the old wing) that lie on the lot boundary (sides and back;
        /// the front row counts for street-facing zones through the frontage weight instead).</summary>
        private static float EdgeShare(Site s, Rect nr, Rect old)
        {
            int all = 0, edge = 0;
            for (var z = nr.Z0; z < nr.Z1; z++)
                for (var x = nr.X0; x < nr.X1; x++)
                {
                    if (x >= old.X0 && x < old.X1 && z >= old.Z0 && z < old.Z1) continue;
                    all++;
                    if (x == 0 || x == s.W - 1 || z == s.D - 1) edge++;
                }
            return all == 0 ? 0f : (float)edge / all;
        }

        /// <summary>Competitive growth. Each step picks one op over all masses still under quota, weighted:
        /// lengthen a wing along its axis, thicken it up to the mass's wing thickness T (halls: both ways up to the
        /// zone's maximum), or sprout a new T x T wing at an end of a wing's long side (L / U / ring shapes) or, less
        /// often, its middle (T shapes). Weights: frontage first for street-facing zones, lot edges for perimeter
        /// zones, less depth growth, plus noise.</summary>
        private static void Grow(Site s, Profile p, int thickMin, int thickMax, DeterministicRandom r)
        {
            int w = s.W, d = s.D;
            var ops = new List<Op>();
            var banned = new List<Op>();
            bool Banned(int mi, int wi, Rect rc)
            {
                foreach (var b in banned)
                    if (b.Mass == mi && b.Wing == wi && b.Rect.X0 == rc.X0 && b.Rect.Z0 == rc.Z0 && b.Rect.X1 == rc.X1 && b.Rect.Z1 == rc.Z1) return true;
                return false;
            }
            for (var guard = 0; guard < 6 * s.N; guard++)
            {
                ops.Clear();
                var total = 0f;
                var frontShare = FrontShare(s);
                for (var mi = 0; mi < s.Masses.Count; mi++)
                {
                    var m = s.Masses[mi];
                    if (m.Cells >= m.Quota) continue;
                    var room = m.Quota - m.Cells;
                    for (var wi = 0; wi < m.Wings.Count; wi++)
                    {
                        var wg = m.Wings[wi];
                        var axis = m.Axes[wi];
                        var maxLen = m.Front && wi == 0 && !p.FrontWingCap ? System.Math.Max(p.WingMaxLen, w) : p.WingMaxLen;
                        for (var dir = 0; dir < 4; dir++)
                        {
                            var nr = wg;
                            if (dir == 0) nr.X0--; else if (dir == 1) nr.X1++; else if (dir == 2) nr.Z0--; else nr.Z1++;
                            if (nr.X0 < 0 || nr.Z0 < 0 || nr.X1 > w || nr.Z1 > d) continue;
                            var lengthen = (dir < 2) == (axis == 0);
                            int along = axis == 0 ? nr.W : nr.D, across = axis == 0 ? nr.D : nr.W;
                            if (lengthen ? along > maxLen : across > (p.Halls ? m.T : System.Math.Max(m.T, thickMin))) continue;
                            if (!lengthen && !p.Halls && across > m.T) continue;
                            var added = StripCells(s, wg, nr, mi, out var ok);
                            if (!ok || added == 0) continue;
                            if (added > room + 2 && m.Cells > 0) continue; // do not overshoot the quota by much
                            var wt = lengthen ? 1f : (across <= m.T ? 2.5f : 0.6f);
                            if (dir == 3) wt *= p.DeepWeight;
                            if (dir == 2) wt *= 1.3f;
                            if (dir < 2 && wg.Z0 == 0 && frontShare < p.FrontageTarget) wt *= 2.5f;
                            wt *= 1f + 2f * p.PerimeterBias * EdgeShare(s, nr, wg);
                            wt *= CornerFactor(s, nr);
                            wt *= r.Range(0.5f, 1.5f);
                            if (banned.Count > 0 && Banned(mi, wi, nr)) continue;
                            ops.Add(new Op { Mass = mi, Wing = wi, Rect = nr, Weight = wt });
                            total += wt;
                        }
                        if (m.Wings.Count >= 4 || p.SproutWeight <= 0f) continue;
                        // sprouts: a new T x T wing beside one long side, flush with an end (L) or centred (T)
                        var t = System.Math.Min(m.T, System.Math.Min(wg.W, wg.D) < m.T ? System.Math.Max(wg.W, wg.D) : m.T);
                        if (t < 1) continue;
                        for (var side = 0; side < 2; side++)
                        {
                            var sideLen = axis == 0 ? wg.W : wg.D;
                            if (sideLen < t) continue;
                            for (var pos = 0; pos < 3; pos++)
                            {
                                if (pos == 2 && sideLen - t < 2) continue;
                                var off = pos == 0 ? 0 : pos == 1 ? sideLen - t : (sideLen - t) / 2;
                                Rect nr;
                                if (axis == 0)
                                    nr = side == 0 ? new Rect(wg.X0 + off, wg.Z0 - t, wg.X0 + off + t, wg.Z0) : new Rect(wg.X0 + off, wg.Z1, wg.X0 + off + t, wg.Z1 + t);
                                else
                                    nr = side == 0 ? new Rect(wg.X0 - t, wg.Z0 + off, wg.X0, wg.Z0 + off + t) : new Rect(wg.X1, wg.Z0 + off, wg.X1 + t, wg.Z0 + off + t);
                                if (nr.X0 < 0 || nr.Z0 < 0 || nr.X1 > w || nr.Z1 > d) continue;
                                if (!RectFree(s, nr, mi, 2)) continue;
                                var added = 0;
                                for (var z = nr.Z0; z < nr.Z1; z++)
                                    for (var x = nr.X0; x < nr.X1; x++) if (s.Owner[z * w + x] < 0) added++;
                                if (added == 0 || (added > room + 2 && m.Cells > 0)) continue;
                                var wt = p.SproutWeight * (pos == 2 ? 0.25f : 1.2f) * r.Range(0.5f, 1.5f);
                                if (axis == 0 && side == 1) wt *= 0.5f + p.DeepWeight;
                                wt *= 1f + 2f * p.PerimeterBias * EdgeShare(s, nr, new Rect(0, 0, 0, 0));
                                wt *= CornerFactor(s, nr);
                                if (banned.Count > 0 && Banned(mi, -1, nr)) continue;
                                ops.Add(new Op { Mass = mi, Wing = -1, Rect = nr, Axis = 1 - axis, Weight = wt });
                                total += wt;
                            }
                        }
                    }
                }
                if (ops.Count == 0 || total <= 0f) return;
                var pick = r.NextFloat() * total;
                var chosen = ops[ops.Count - 1];
                foreach (var op in ops)
                {
                    pick -= op.Weight;
                    if (pick < 0f) { chosen = op; break; }
                }
                var mass = s.Masses[chosen.Mass];
                var claimed = new List<int>();
                for (var z = chosen.Rect.Z0; z < chosen.Rect.Z1; z++)
                    for (var x = chosen.Rect.X0; x < chosen.Rect.X1; x++)
                    {
                        var i = z * w + x;
                        if (s.Owner[i] >= 0) continue; // own or a merged neighbour's cell (shared wall)
                        s.Owner[i] = chosen.Mass;
                        mass.Cells++;
                        claimed.Add(i);
                    }
                // wing zones: never make a building cell darker than MaxDepth (merged or parallel wings)
                if (p.MaxDepth > 0 && TooDeep(s, p.MaxDepth))
                {
                    foreach (var i in claimed) s.Owner[i] = -1;
                    mass.Cells -= claimed.Count;
                    banned.Add(chosen);
                    continue;
                }
                if (chosen.Wing >= 0) mass.Wings[chosen.Wing] = chosen.Rect;
                else { mass.Wings.Add(chosen.Rect); mass.Axes.Add(chosen.Axis); }
            }
        }

        private static bool TooDeep(Site s, int maxDepth)
        {
            var cells = new CellFunction[s.N];
            for (var i = 0; i < s.N; i++) cells[i] = s.Owner[i] >= 0 ? CellFunction.Building : CellFunction.Empty;
            foreach (var dd in AutoLayoutGenerator.BuildingDepth(new LotLayout(s.W, s.D, cells)))
                if (dd > maxDepth) return true;
            return false;
        }

        /// <summary>New cells an extension from wing to nr adds; ok = all claimable.</summary>
        private static int StripCells(Site s, Rect wg, Rect nr, int mi, out bool ok)
        {
            ok = true;
            var added = 0;
            for (var z = nr.Z0; z < nr.Z1; z++)
                for (var x = nr.X0; x < nr.X1; x++)
                {
                    if (x >= wg.X0 && x < wg.X1 && z >= wg.Z0 && z < wg.Z1) continue;
                    if (!CanClaim(s, x, z, mi, 2)) { ok = false; return 0; }
                    if (s.Owner[z * s.W + x] < 0) added++;
                }
            return added;
        }

        /// <summary>Outline corners of the building cells (owned by any mass, plus the extra rect when given) in the
        /// 2x2 cell windows overlapping rect r grown by one: a window with 1 or 3 built cells is one corner, a diagonal
        /// pair two. Fewer corners = calmer, aligned footprints.</summary>
        private static int CornersAround(Site s, Rect r, Rect extra, bool withExtra)
        {
            var c = 0;
            for (var z = r.Z0 - 1; z <= r.Z1; z++)
                for (var x = r.X0 - 1; x <= r.X1; x++)
                {
                    // window with cells (x-1..x, z-1..z)
                    bool a = Built(s, x - 1, z - 1, extra, withExtra), b = Built(s, x, z - 1, extra, withExtra);
                    bool e = Built(s, x - 1, z, extra, withExtra), f = Built(s, x, z, extra, withExtra);
                    var n = (a ? 1 : 0) + (b ? 1 : 0) + (e ? 1 : 0) + (f ? 1 : 0);
                    if (n == 1 || n == 3) c++;
                    else if (n == 2 && a == f) c += 2;
                }
            return c;
        }

        private static bool Built(Site s, int x, int z, Rect extra, bool withExtra)
        {
            if (!s.In(x, z)) return false;
            if (withExtra && x >= extra.X0 && x < extra.X1 && z >= extra.Z0 && z < extra.Z1) return true;
            return s.Owner[z * s.W + x] >= 0;
        }

        /// <summary>Weight factor from the change in outline corners an op makes: filling a notch or squaring an end
        /// (fewer corners) is favoured, a new jag is not.</summary>
        private static float CornerFactor(Site s, Rect nr)
        {
            var delta = CornersAround(s, nr, nr, true) - CornersAround(s, nr, nr, false);
            var f = delta < 0 ? 3f : delta == 0 ? 1.6f : delta <= 2 ? 0.8f : delta <= 4 ? 0.45f : 0.25f;
            var slots = SlotsAround(s, nr, nr, true) - SlotsAround(s, nr, nr, false);
            for (var i = 0; i < slots; i++) f *= 0.3f;
            return f;
        }

        /// <summary>Open cells in the window around r (grown by one) squeezed between two building cells (left and
        /// right, or front and back): one-cell slots between wings read as cracks, not gardens.</summary>
        private static int SlotsAround(Site s, Rect r, Rect extra, bool withExtra)
        {
            var c = 0;
            for (var z = r.Z0 - 1; z <= r.Z1; z++)
                for (var x = r.X0 - 1; x <= r.X1; x++)
                {
                    if (!s.In(x, z) || Built(s, x, z, extra, withExtra)) continue;
                    if (Built(s, x - 1, z, extra, withExtra) && Built(s, x + 1, z, extra, withExtra)) c++;
                    else if (Built(s, x, z - 1, extra, withExtra) && Built(s, x, z + 1, extra, withExtra)) c++;
                }
            return c;
        }

        private static float FrontShare(Site s)
        {
            var n = 0;
            for (var x = 0; x < s.W; x++) if (s.Owner[x] >= 0) n++;
            return (float)n / s.W;
        }

        /// <summary>Join every building group to the street-front group by shortest one-cell links through open,
        /// unreserved cells; unreachable groups are dropped. Returns link cells added, or -1 if no building touches
        /// the front row.</summary>
        private static int Link(Site s, bool[] b)
        {
            int w = s.W, d = s.D, n = s.N;
            var links = 0;
            for (var guard = 0; guard < n; guard++)
            {
                var comps = Components(b, w, d);
                if (comps.Count == 0) return -1;
                var main = -1;
                for (var c = 0; c < comps.Count; c++)
                    if (comps[c][0] < w && (main < 0 || comps[c].Count > comps[main].Count)) main = c;
                if (main < 0) return -1;
                if (comps.Count == 1) return links;
                var mainSet = new HashSet<int>(comps[main]);
                // the other group nearest to the main one first (fewest link cells)
                List<int>? bestPath = null;
                var bestComp = -1;
                for (var c = 0; c < comps.Count; c++)
                {
                    if (c == main) continue;
                    var other = new HashSet<int>(comps[c]);
                    var path = LayoutGrid.ShortestPath(w, d, mainSet, other.Contains, j => !b[j] && !s.Reserved[j]);
                    if (path == null) { foreach (var j in comps[c]) b[j] = false; bestPath = null; bestComp = -2; break; }
                    if (bestPath == null || path.Count < bestPath.Count) { bestPath = path; bestComp = c; }
                }
                if (bestComp == -2) continue; // dropped an unreachable group
                if (bestPath == null) return links;
                foreach (var j in bestPath) if (!b[j]) { b[j] = true; links++; }
            }
            return links;
        }

        private static List<List<int>> Components(bool[] b, int w, int d)
        {
            var cells = new CellFunction[w * d];
            for (var i = 0; i < cells.Length; i++) cells[i] = b[i] ? CellFunction.Building : CellFunction.Empty;
            return LayoutGrid.Components(new LotLayout(w, d, cells), c => c == CellFunction.Building);
        }

        // ------------------------------------------------------------------ parking

        /// <summary>Grow a parking area in the street-side open space, lay it out as aisles and connect them to the
        /// street. Writes Parking and Road cells; cells of the area left without a bay go back to Empty.</summary>
        private static void PlanParking(LotLayout L, bool[] reserved, int target, bool frontLot, DeterministicRandom r)
        {
            int w = L.Width, d = L.Depth, n = w * d;
            var streetSide = new bool[n];
            foreach (var comp in LayoutGrid.Components(L, c => c != CellFunction.Building))
                if (comp[0] < w) foreach (var i in comp) streetSide[i] = true;

            // seed: rear (or front) of the street-side open space, next to a lot edge, plus noise
            var seed = -1;
            var bestS = float.MinValue;
            for (var i = 0; i < n; i++)
            {
                if (!streetSide[i] || reserved[i] || L[i % w, i / w] != CellFunction.Empty) continue;
                int x = i % w, z = i / w;
                var depth = d > 1 ? (float)z / (d - 1) : 0f;
                var sc = frontLot ? 1f - depth : depth;
                if (x == 0 || x == w - 1) sc += 0.3f;
                if (z == d - 1) sc += 0.2f;
                sc += r.Range(0f, 0.6f);
                if (sc > bestS) { bestS = sc; seed = i; }
            }
            if (seed < 0) return;

            // region growth: compact (most neighbours in the region first), noisy
            var want = target + (target + 1) / 2; // aisles take about a third
            var region = new bool[n];
            region[seed] = true;
            var size = 1;
            var noise = new float[n];
            for (var i = 0; i < n; i++) noise[i] = r.NextFloat();
            while (size < want)
            {
                var best = -1;
                var bs = float.MinValue;
                for (var i = 0; i < n; i++)
                {
                    if (region[i] || !streetSide[i] || reserved[i] || L[i % w, i / w] != CellFunction.Empty) continue;
                    int x = i % w, z = i / w, nb = 0;
                    for (var k = 0; k < 4; k++)
                    {
                        int nx = x + LayoutGrid.Dx[k], nz = z + LayoutGrid.Dz[k];
                        if (L.InBounds(nx, nz) && region[nz * w + nx]) nb++;
                    }
                    if (nb == 0) continue;
                    var sc = nb * 2f + noise[i];
                    if (frontLot ? z == 0 : z == d - 1) sc += 0.5f;
                    if (sc > bs) { bs = sc; best = i; }
                }
                if (best < 0) break;
                region[best] = true;
                size++;
            }

            // try both aisle orientations and the three offsets; keep the most bays per road cell
            var baseCells = L.ToArray();
            CellFunction[]? bestCells = null;
            var bestValue = float.MinValue;
            for (var orient = 0; orient < 2; orient++)
                for (var off = 0; off < 3; off++)
                {
                    var t = new LotLayout(w, d, baseCells);
                    LayAisles(t, region, reserved, streetSide, orient, off);
                    int parking = t.Count(CellFunction.Parking), roads = t.Count(CellFunction.Road);
                    if (parking == 0) continue;
                    var miss = parking - target;
                    var value = parking - 0.6f * roads - (miss > 0 ? 0.5f * miss : -1.5f * miss) + r.Range(0f, 0.3f);
                    if (value > bestValue) { bestValue = value; bestCells = t.ToArray(); }
                }
            if (bestCells == null) return;
            for (var i = 0; i < n; i++) L[i % w, i / w] = bestCells[i];
            // line the driveways with bays while the target is not met (not on the front row: that stays footway)
            var have = L.Count(CellFunction.Parking);
            for (var i = w; i < n && have < target; i++)
            {
                int x = i % w, z = i / w;
                if (L[x, z] != CellFunction.Empty || !streetSide[i] || !LayoutValidator.TouchesRoad(L, x, z)) continue;
                L[x, z] = CellFunction.Parking;
                have++;
            }
        }

        private static void LayAisles(LotLayout L, bool[] region, bool[] reserved, bool[] streetSide, int orient, int off)
        {
            int w = L.Width, d = L.Depth, n = w * d;
            // aisles: every third row (orient 0) or column (orient 1) of the region; first try parking everywhere else
            for (var i = 0; i < n; i++)
            {
                if (!region[i]) continue;
                int x = i % w, z = i / w;
                var line = orient == 0 ? z : x;
                L[x, z] = (line % 3) == off ? CellFunction.Road : CellFunction.Parking;
            }
            // connect road groups to the street: cheapest path through open street-side cells, preferring cells along
            // buildings and lot edges and the reserved corridor
            for (var guard = 0; guard < n; guard++)
            {
                var used = UsedRoads(L);
                List<int>? group = null;
                foreach (var g in LayoutGrid.Components(L, c => c == CellFunction.Road))
                    if (!used[g[0]] && g.Count > 0) { group = g; break; }
                if (group == null) break;
                var path = CheapestRoad(L, used, streetSide, reserved, group);
                if (path == null)
                {
                    foreach (var j in group) L[j % w, j / w] = CellFunction.Empty;
                    continue;
                }
                foreach (var j in path) L[j % w, j / w] = CellFunction.Road;
            }
            // parking without an adjacent road goes back to open space
            for (var i = 0; i < n; i++)
                if (L[i % w, i / w] == CellFunction.Parking && !LayoutValidator.TouchesRoad(L, i % w, i / w)) L[i % w, i / w] = CellFunction.Empty;
            // prune road leaves that serve no parking alone
            for (var guard = 0; guard < n; guard++)
            {
                var changed = false;
                for (var i = n - 1; i >= 0; i--)
                {
                    int x = i % w, z = i / w;
                    if (L[x, z] != CellFunction.Road) continue;
                    var roadNb = 0;
                    for (var k = 0; k < 4; k++)
                    {
                        int nx = x + LayoutGrid.Dx[k], nz = z + LayoutGrid.Dz[k];
                        if (L.InBounds(nx, nz) && L[nx, nz] == CellFunction.Road) roadNb++;
                    }
                    var leaf = z == 0 ? roadNb == 0 : roadNb <= 1; // a front cell's street side counts as a link
                    if (!leaf || ServesAnything(L, x, z)) continue;
                    L[x, z] = CellFunction.Empty;
                    changed = true;
                }
                if (!changed) break;
            }
            // pruning may leave parking unserved
            for (var i = 0; i < n; i++)
                if (L[i % w, i / w] == CellFunction.Parking && !LayoutValidator.TouchesRoad(L, i % w, i / w)) L[i % w, i / w] = CellFunction.Empty;
            // roads left without any parking at all
            if (L.Count(CellFunction.Parking) == 0)
                for (var i = 0; i < n; i++) if (L[i % w, i / w] == CellFunction.Road) L[i % w, i / w] = CellFunction.Empty;
        }

        /// <summary>True if the road cell (x, z) is the only road next to some parking cell.</summary>
        private static bool ServesAnything(LotLayout L, int x, int z)
        {
            for (var k = 0; k < 4; k++)
            {
                int px = x + LayoutGrid.Dx[k], pz = z + LayoutGrid.Dz[k];
                if (!L.InBounds(px, pz) || L[px, pz] != CellFunction.Parking) continue;
                var others = 0;
                for (var q = 0; q < 4; q++)
                {
                    int rx = px + LayoutGrid.Dx[q], rz = pz + LayoutGrid.Dz[q];
                    if ((rx != x || rz != z) && L.InBounds(rx, rz) && L[rx, rz] == CellFunction.Road) others++;
                }
                if (others == 0) return true;
            }
            return false;
        }

        private static bool[] UsedRoads(LotLayout L)
        {
            int w = L.Width;
            var used = new bool[w * L.Depth];
            foreach (var g in LayoutGrid.Components(L, c => c == CellFunction.Road))
                if (g[0] < w) foreach (var i in g) used[i] = true;
            return used;
        }

        /// <summary>Dijkstra (small integer costs, deterministic) from the street / the used road network to the group,
        /// through street-side cells that are not Building. Cost per new cell: 2 along a building or lot edge or in the
        /// reserved corridor, 3 otherwise; Parking cells cost 4 (keep the bays); existing roads are free. Returns the new
        /// road cells (excluding the group), or null.</summary>
        private static List<int>? CheapestRoad(LotLayout L, bool[] used, bool[] streetSide, bool[] reserved, List<int> group)
        {
            int w = L.Width, d = L.Depth, n = w * d;
            var inGroup = new bool[n];
            foreach (var g in group) inGroup[g] = true;
            var dist = new int[n];
            var prev = new int[n];
            var done = new bool[n];
            for (var i = 0; i < n; i++) { dist[i] = int.MaxValue; prev[i] = -1; }
            int Cost(int i)
            {
                int x = i % w, z = i / w;
                var f = L[x, z];
                if (f == CellFunction.Road || inGroup[i]) return 0;
                if (f == CellFunction.Parking) return 4;
                if (f == CellFunction.Plaza) return 8;
                if (reserved[i]) return 1;
                if (x == 0 || x == w - 1 || z == d - 1) return 2;
                for (var k = 0; k < 4; k++)
                {
                    int nx = x + LayoutGrid.Dx[k], nz = z + LayoutGrid.Dz[k];
                    if (L.InBounds(nx, nz) && L[nx, nz] == CellFunction.Building) return 2;
                }
                return 3;
            }
            bool Pass(int i) => streetSide[i] && L[i % w, i / w] != CellFunction.Building;
            for (var i = 0; i < n; i++) if (used[i]) dist[i] = 0;
            for (var x = 0; x < w; x++) if (Pass(x) && !used[x]) dist[x] = System.Math.Min(dist[x], Cost(x));
            while (true)
            {
                var u = -1;
                for (var i = 0; i < n; i++) if (!done[i] && dist[i] != int.MaxValue && (u < 0 || dist[i] < dist[u])) u = i;
                if (u < 0) return null;
                done[u] = true;
                if (inGroup[u])
                {
                    var path = new List<int>();
                    for (var c = prev[u]; c >= 0 && !inGroup[c]; c = prev[c]) if (L[c % w, c / w] != CellFunction.Road) path.Add(c);
                    // a group cell on the front row needs no path
                    return path;
                }
                int ux = u % w, uz = u / w;
                for (var k = 0; k < 4; k++)
                {
                    int nx = ux + LayoutGrid.Dx[k], nz = uz + LayoutGrid.Dz[k];
                    if (!L.InBounds(nx, nz)) continue;
                    var j = nz * w + nx;
                    if (done[j] || !Pass(j)) continue;
                    var nd = dist[u] + Cost(j);
                    if (nd < dist[j]) { dist[j] = nd; prev[j] = u; }
                }
            }
        }

        // ------------------------------------------------------------------ plaza and the rest

        private static void PlanPlaza(LotLayout L, Profile p, DeterministicRandom r)
        {
            int w = L.Width, d = L.Depth, n = w * d;
            if (p.PlazaMax <= 0f) return;
            var target = (int)(r.Range(p.PlazaMin, p.PlazaMax) * System.Math.Max(1f, w / 6f) + 0.5f);
            if (target <= 0) return;
            // seed: an empty front-row cell next to the building
            var seed = -1;
            var bs = float.MinValue;
            for (var x = 0; x < w; x++)
            {
                if (L[x, 0] != CellFunction.Empty) continue;
                var sc = r.NextFloat();
                if (x > 0 && L[x - 1, 0] == CellFunction.Building) sc += 1f;
                if (x < w - 1 && L[x + 1, 0] == CellFunction.Building) sc += 1f;
                if (d > 1 && L[x, 1] == CellFunction.Building) sc += 1.5f;
                if (sc > bs) { bs = sc; seed = x; }
            }
            if (seed < 0) return;
            L[seed % w, seed / w] = CellFunction.Plaza;
            for (var placed = 1; placed < target; placed++)
            {
                var best = -1;
                var bsc = float.MinValue;
                for (var i = 0; i < n; i++)
                {
                    int x = i % w, z = i / w;
                    if (L[x, z] != CellFunction.Empty) continue;
                    int nb = 0, bld = 0;
                    for (var k = 0; k < 4; k++)
                    {
                        int nx = x + LayoutGrid.Dx[k], nz = z + LayoutGrid.Dz[k];
                        if (!L.InBounds(nx, nz)) continue;
                        if (L[nx, nz] == CellFunction.Plaza) nb++;
                        if (L[nx, nz] == CellFunction.Building) bld++;
                    }
                    if (nb == 0) continue;
                    var sc = nb * 1.5f + bld + (z == 0 ? 1f : 0f) - z * 0.5f + r.NextFloat() * 0.5f;
                    if (sc > bsc) { bsc = sc; best = i; }
                }
                if (best < 0) break;
                L[best % w, best / w] = CellFunction.Plaza;
            }
        }

        private static void FinishOpenSpace(LotLayout L, ZoneKind zone, Profile p, DeterministicRandom r)
        {
            int w = L.Width, d = L.Depth, n = w * d;
            // tiny enclosed pockets (up to three cells left between wings and the lot edge; six inside sheds and shops, where a
            // walled-in yard is useless for trucks) are built over
            foreach (var comp in LayoutGrid.Components(L, c => c != CellFunction.Building))
                if (comp[0] >= w && comp.Count <= (p.Halls && p.MaxDepth == 0 ? 6 : 3) && n >= 12)
                {
                    foreach (var i in comp) L[i % w, i / w] = CellFunction.Building;
                    if (p.MaxDepth <= 0) continue;
                    var deep = false;
                    foreach (var dd in AutoLayoutGenerator.BuildingDepth(L)) if (dd > p.MaxDepth) { deep = true; break; }
                    if (deep) foreach (var i in comp) L[i % w, i / w] = CellFunction.Empty;
                }
            // enclosed pockets: courtyards (if the zone has them and the building encloses them) or the default
            foreach (var comp in LayoutGrid.Components(L, c => c != CellFunction.Building))
            {
                if (comp[0] < w) continue;
                // big enclosed spaces read as gardens (or yards); courtyards are the smaller, well enclosed ones
                var court = p.Courtyards && comp.Count <= System.Math.Max(6, n / 10) && Span(comp, w) <= AutoLayoutGenerator.LargeLotMaxCourtyardSpan
                    && LayoutValidator.IsEnclosedCourtyard(L, comp);
                foreach (var i in comp)
                    if (L[i % w, i / w] == CellFunction.Empty) L[i % w, i / w] = court ? CellFunction.Courtyard : p.Fill;
            }
            // passages: one-cell gaps between building walls (or a wall and the lot edge) on the street side
            var passage = new bool[n];
            for (var i = 0; i < n; i++)
            {
                int x = i % w, z = i / w;
                if (L[x, z] != CellFunction.Empty) continue;
                bool Blocked(int xx, int zz) => !L.InBounds(xx, zz) || L[xx, zz] == CellFunction.Building;
                bool Wall(int xx, int zz) => L.InBounds(xx, zz) && L[xx, zz] == CellFunction.Building;
                var ew = Blocked(x - 1, z) && Blocked(x + 1, z) && (Wall(x - 1, z) || Wall(x + 1, z));
                var ns = z > 0 && Blocked(x, z - 1) && Blocked(x, z + 1) && (Wall(x, z - 1) || Wall(x, z + 1));
                if ((ew || ns) && w > 1) passage[i] = true;
            }
            for (var i = 0; i < n; i++) if (passage[i]) L[i % w, i / w] = CellFunction.Walkway;
            // the rest
            var green = p.Fill == CellFunction.Walkway && r.Chance(p.GreenEdgeChance);
            for (var i = 0; i < n; i++)
            {
                int x = i % w, z = i / w;
                if (L[x, z] != CellFunction.Empty) continue;
                var f = p.Fill;
                if (green && z > 0 && (z == d - 1 || x == 0 || x == w - 1) && !NextTo(L, x, z, CellFunction.Road) && !NextTo(L, x, z, CellFunction.Parking))
                    f = CellFunction.Garden;
                L[x, z] = f;
            }
        }

        /// <summary>Larger side (cells) of the bounding box of a cell group.</summary>
        private static int Span(List<int> g, int w)
        {
            int minX = int.MaxValue, maxX = -1, minZ = int.MaxValue, maxZ = -1;
            foreach (var i in g)
            {
                int x = i % w, z = i / w;
                if (x < minX) minX = x; if (x > maxX) maxX = x;
                if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
            }
            return System.Math.Max(maxX - minX + 1, maxZ - minZ + 1);
        }

        private static bool NextTo(LotLayout L, int x, int z, CellFunction f)
        {
            for (var k = 0; k < 4; k++)
            {
                int nx = x + LayoutGrid.Dx[k], nz = z + LayoutGrid.Dz[k];
                if (L.InBounds(nx, nz) && L[nx, nz] == f) return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ scoring

        internal static float Score(LotLayout L, Profile p, float coverage, int masses, int parkingTarget, int links)
        {
            int w = L.Width, d = L.Depth, n = w * d;
            var s = 0f;
            var bcount = L.Count(CellFunction.Building);
            var cov = (float)bcount / n;
            s -= 6f * Abs(cov - coverage);
            var front = 0;
            for (var x = 0; x < w; x++) if (L[x, 0] == CellFunction.Building) front++;
            var fs = (float)front / w;
            s -= 2f * Max0(p.FrontageTarget - fs) + 1f * Max0(fs - p.FrontageTarget - 0.25f);
            // massing: a calm outline (corners beyond a rectangle per mass and two wings each) ...
            {
                var site = new Site(w, d);
                for (var i = 0; i < n; i++) if (L[i % w, i / w] == CellFunction.Building) site.Owner[i] = 0;
                var corners = CornersAround(site, new Rect(0, 0, w, d), default, false);
                s -= 0.15f * Max0(corners - 6 - 4 * masses);
                s -= 0.3f * SlotsAround(site, new Rect(0, 0, w, d), default, false);
            }
            // ... and few, chunky rectangles
            var rects = RectangleDecomposer.Decompose(L);
            s -= 0.25f * Max0(rects.Count - 2 * masses);
            if (w > 2 && d > 2)
                foreach (var rc in rects)
                    if (rc.Area == 1) s -= 0.6f;
            // parking: target met with few road cells
            int parking = L.Count(CellFunction.Parking), roads = L.Count(CellFunction.Road);
            if (parkingTarget > 0)
            {
                var met = (float)parking / parkingTarget;
                s -= met < 1f ? 3f * (1f - met) : 0.5f * (met - 1f);
                if (parking == 0) s -= 2f;
                // aisles serve parking on both sides (about two bays' cells per road cell)
                var eff = (float)parking / System.Math.Max(1, roads);
                s -= 1f * Max0(1.5f - eff) + 0.02f * roads;
            }
            // open space: few, generous areas; no one-cell pockets
            var openComps = LayoutGrid.Components(L, c => c != CellFunction.Building);
            s -= 0.4f * Max0(openComps.Count - 1 - masses);
            foreach (var comp in openComps)
                if (comp.Count == 1)
                {
                    int x = comp[0] % w, z = comp[0] / w;
                    if (x > 0 && x < w - 1 && z < d - 1) s -= 0.8f;
                }

            s -= 0.3f * links;
            return s;
        }

        private static float Abs(float v) => v < 0f ? -v : v;
        private static float Max0(float v) => v > 0f ? v : 0f;
        private static int Clamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;
    }
}
