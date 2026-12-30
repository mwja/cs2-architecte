using System;
using System.Collections.Generic;
using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Math;

namespace Architecte.Core.Layout
{
    /// <summary>Procedural lot planner.
    /// <para><b>Auto mode</b>: config.Cells is ignored; the whole lot is planned from zone, density, size and the rng.</para>
    /// <para><b>Manual mode</b>: config.Cells is used as painted. If it contains no Empty cell it is returned
    /// unchanged (no rng use, no repair: the validator reports any problems to the player).
    /// <b>Partial manual</b>: Empty cells are filled. A full auto plan is made for the lot, then copied into the
    /// Empty cells only; finally a repair pass (which may change only those originally-Empty cells) enforces
    /// the rules of <see cref="LayoutValidator"/>: building present, connected and touching the front row;
    /// parking reachable from the road; courtyards enclosed. Painted cells are never changed, so if the painted
    /// cells make a rule impossible the result still has validator errors. A null Cells array in Manual mode
    /// is treated as all-Empty.</para>
    /// <para>Planner by <see cref="BuildingConfig.GeneratorVersion"/>: v1/v2 use the per-zone rectangle templates of
    /// <see cref="CreatePlan"/> (unchanged forever, so saved designs regenerate identically); v3+ use
    /// <see cref="PlotGrowthPlanner"/> (seeded masses grown into wings, driveways around them, best of several scored
    /// candidates).</para>
    /// <para>Pure Auto output always passes <see cref="LayoutValidator"/> with no errors and no warnings.</para>
    /// <para>Determinism: all choices come from a fork of the given rng; the caller's rng is not advanced.</para></summary>
    public sealed class AutoLayoutGenerator : ILayoutGenerator
    {
        private const ulong StreamSalt = 0x4C41594F55540001UL; // "LAYOUT" + 1

        /// <summary>Convenience: rng seeded from config.Seed.</summary>
        public static LotLayout GenerateFor(BuildingConfig config) => new AutoLayoutGenerator().Generate(config, new DeterministicRandom(config.Seed));

        public LotLayout Generate(BuildingConfig config, DeterministicRandom rng)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));
            if (rng == null) throw new ArgumentNullException(nameof(rng));
            var start = new LotLayout(config.Width, config.Depth); // throws on invalid size
            // Only an explicit Underground choice changes the layout: legacy designs resolve to Underground only when
            // their layout has no Parking cell (ParkingModes.LegacyMode), so they generate exactly as before.
            var underground = ParkingModes.GetExplicit(config) == ParkingMode.Underground;
            if (config.LayoutMode == LayoutMode.Manual && config.Cells != null)
            {
                if (config.Cells.Length != config.Width * config.Depth)
                    throw new ArgumentException($"Manual layout needs {config.Width * config.Depth} cells, got {config.Cells.Length}.", nameof(config));
                foreach (var c in config.Cells)
                    if (!LayoutValidator.IsDefined(c)) throw new ArgumentException($"Unknown cell function value {(byte)c}.", nameof(config));
                start = new LotLayout(config.Width, config.Depth, config.Cells);
                if (underground) ParkingModes.ReplaceParking(start, config.Zone); // painted P in Underground: built as open space
                if (start.Count(CellFunction.Empty) == 0) return start;
            }
            return Fill(start, config.Zone, config.Density, rng, config.GeneratorVersion, underground);
        }

        /// <summary>Generator version from which auto parking is served by Road cells.</summary>
        public const int SiteRoadsVersion = 2;

        /// <summary>Generator version from which the lot is planned by <see cref="PlotGrowthPlanner"/> (seeded building
        /// masses grown into wings, driveways around them, best of several scored candidates) instead of the per-zone
        /// rectangle templates of <see cref="CreatePlan"/>. Older versions keep the template code path unchanged.</summary>
        public const int PlotGrowthVersion = 3;

        /// <summary>Fill the Empty cells of a (possibly partially painted) layout with the v1 rules (no roads).</summary>
        public LotLayout Fill(LotLayout partial, ZoneKind zone, Density density, DeterministicRandom rng)
            => Fill(partial, zone, density, rng, 1);

        /// <summary>Fill the Empty cells of a (possibly partially painted) layout. Returns a new layout.
        /// generatorVersion >= <see cref="SiteRoadsVersion"/> also lays driveways (see <see cref="BuildSiteRoads"/>).</summary>
        public LotLayout Fill(LotLayout partial, ZoneKind zone, Density density, DeterministicRandom rng, int generatorVersion)
            => Fill(partial, zone, density, rng, generatorVersion, false);

        /// <summary><paramref name="underground"/>: no surface parking. Up to v2 the plan is made exactly as for Surface
        /// (same rng use), then its Parking cells become <see cref="ParkingModes.ReplacementFor"/> before the repair, so
        /// the lot keeps the same building and no driveways are laid to parking. From v3 the planner is told and plans
        /// the lot without parking or driveways (the building may differ from the Surface plan).</summary>
        public LotLayout Fill(LotLayout partial, ZoneKind zone, Density density, DeterministicRandom rng, int generatorVersion, bool underground)
        {
            if (partial == null) throw new ArgumentNullException(nameof(partial));
            var r = rng.Fork(StreamSalt);
            var n = partial.Width * partial.Depth;
            var painted = partial.Count(CellFunction.Empty) < n;
            if (generatorVersion < PlotGrowthVersion)
                return Merge(partial, CreatePlan(partial.Width, partial.Depth, zone, density, r), zone, generatorVersion, underground, false);
            var result = Merge(partial, PlotGrowthPlanner.Plan(partial.Width, partial.Depth, zone, density, underground, r), zone, generatorVersion, underground, painted);
            // v3 partial manual on a big lot: a composed block plan (BlockArchetypes) can wall painted cells in where the
            // repair cannot carve them free; then the free-growth plan is used, as before archetypes existed (Plan only
            // forks r, so the growth plan is the same one it would have been).
            if (painted && BlockArchetypes.For(partial.Width, partial.Depth, zone, density) != BlockArchetypes.Kind.None
                && LayoutValidator.HasErrors(LayoutValidator.Validate(result)))
                result = Merge(partial, PlotGrowthPlanner.Plan(partial.Width, partial.Depth, zone, density, underground, r, false), zone, generatorVersion, underground, painted);
            return result;
        }

        /// <summary>Copy the plan into the Empty cells of the partial layout, then repair and lay site roads.</summary>
        private static LotLayout Merge(LotLayout partial, LotLayout plan, ZoneKind zone, int generatorVersion, bool underground, bool painted)
        {
            var result = partial.Clone();
            var n = result.Width * result.Depth;
            var mutable = new bool[n];
            // v3 partial manual: the planner's driveways were laid for its own building, not around the painted cells;
            // copy them as parking and let BuildSiteRoads lay the driveways for the merged layout (as in v2).
            for (var i = 0; i < n; i++)
            {
                int x = i % result.Width, z = i / result.Width;
                if (result[x, z] != CellFunction.Empty) continue;
                mutable[i] = true;
                var f = plan[x, z];
                if (painted && f == CellFunction.Road && generatorVersion >= PlotGrowthVersion) f = CellFunction.Parking;
                result[x, z] = f;
            }
            if (underground) ParkingModes.ReplaceParking(result, zone, mutable);
            Repair(result, mutable, zone);
            if (generatorVersion >= SiteRoadsVersion) BuildSiteRoads(result, mutable, zone);
            if (generatorVersion >= PlotGrowthVersion) DropOrphanRoads(result, mutable, zone);
            return result;
        }

        /// <summary>v3, partial manual: planned driveways copied around painted cells can end up cut off from the street
        /// (BuildSiteRoads could not reconnect them through auto cells). Auto road groups that miss the street, and auto
        /// parking left without a road, become <see cref="ParkingModes.ReplacementFor"/>. A no-op for pure auto plans
        /// (the planner only returns valid layouts).</summary>
        internal static void DropOrphanRoads(LotLayout L, bool[] mutable, ZoneKind zone)
        {
            int w = L.Width, n = w * L.Depth;
            foreach (var g in LayoutGrid.Components(L, c => c == CellFunction.Road))
            {
                if (g[0] < w) continue;
                var allAuto = true;
                foreach (var i in g) if (!mutable[i]) { allAuto = false; break; }
                if (allAuto) foreach (var i in g) L[i % w, i / w] = ParkingModes.ReplacementFor(zone, i / w);
            }
            if (L.Count(CellFunction.Road) == 0) return; // no roads at all: parking is paving (v1 rules)
            var used = UsedRoads(L);
            for (var i = 0; i < n; i++)
                if (mutable[i] && L[i % w, i / w] == CellFunction.Parking && !Served(L, used, i))
                    L[i % w, i / w] = ParkingModes.ReplacementFor(zone, i / w);
        }

        // ------------------------------------------------------------------ plans

        /// <summary>A full plan for an empty lot (before repair). Every cell is assigned.</summary>
        internal static LotLayout CreatePlan(int w, int d, ZoneKind zone, Density density, DeterministicRandom r)
        {
            var p = new LotLayout(w, d);
            switch (zone)
            {
                case ZoneKind.Residential:
                    if (density == Density.Low) PlanHouse(p, r);
                    else if (density == Density.Medium) PlanRow(p, r, false);
                    else PlanHighResidential(p, r);
                    break;
                case ZoneKind.MixedUse:
                    if (density == Density.High) PlanHighResidential(p, r);
                    else PlanRow(p, r, density == Density.Low);
                    break;
                case ZoneKind.Commercial: PlanCommercial(p, density, r); break;
                case ZoneKind.Office: PlanOffice(p, density, r); break;
                case ZoneKind.Industrial: PlanIndustrial(p, density, r); break;
                default: Fill(p, 0, 0, w, d, CellFunction.Building); break;
            }
            if (LotLayout.IsLarge(w, d)) ShapeLargeLot(p, zone, density);
            return p;
        }

        // ------------------------------------------------------------------ large (plopped) lots

        /// <summary>Most cells of building between a cell and open air on lots larger than 8x6 (residential / mixed use;
        /// offices get one more): deeper building cells become courtyards, so a 16x12 lot becomes a perimeter block
        /// rather than a 128 m slab.</summary>
        public const int LargeLotWingDepth = 2;
        /// <summary>Largest courtyard span (cells) on large lots; wider courtyards are split by a cross wing.</summary>
        public const int LargeLotMaxCourtyardSpan = 7;

        /// <summary>Large-lot pass over a plan (no rng: lots up to 8x6 never get here, so existing designs are unchanged).
        /// Residential, mixed use and office: building cells deeper than <see cref="LargeLotWingDepth"/> (Chebyshev
        /// distance to open ground or the lot edge) become courtyards, then courtyards wider or deeper than
        /// <see cref="LargeLotMaxCourtyardSpan"/> are split by building cross wings. Commercial and industrial keep
        /// their deep footprints (halls and sheds). Repair runs afterwards, as for any plan.</summary>
        internal static void ShapeLargeLot(LotLayout p, ZoneKind zone, Density density)
        {
            if (zone == ZoneKind.Commercial || zone == ZoneKind.Industrial) return;
            if (zone == ZoneKind.Residential && density == Density.Low) return; // a house in its garden
            var wing = zone == ZoneKind.Office ? LargeLotWingDepth + 1 : LargeLotWingDepth;
            int w = p.Width, d = p.Depth;
            var dist = BuildingDepth(p);
            for (var z = 0; z < d; z++)
                for (var x = 0; x < w; x++)
                    if (dist[z * w + x] > wing) p[x, z] = CellFunction.Courtyard;
            for (var guard = 0; guard < w * d; guard++)
            {
                var split = false;
                foreach (var g in LayoutGrid.Components(p, c => c == CellFunction.Courtyard))
                {
                    int minX = w, maxX = -1, minZ = d, maxZ = -1;
                    foreach (var i in g)
                    {
                        int x = i % w, z = i / w;
                        if (x < minX) minX = x; if (x > maxX) maxX = x;
                        if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
                    }
                    int spanX = maxX - minX + 1, spanZ = maxZ - minZ + 1;
                    if (spanX <= LargeLotMaxCourtyardSpan && spanZ <= LargeLotMaxCourtyardSpan) continue;
                    var alongX = spanX >= spanZ;
                    var mid = alongX ? minX + spanX / 2 : minZ + spanZ / 2;
                    foreach (var i in g)
                    {
                        int x = i % w, z = i / w;
                        if ((alongX ? x : z) == mid) p[x, z] = CellFunction.Building;
                    }
                    split = true;
                    break;
                }
                if (!split) break;
            }
        }

        /// <summary>Per cell: 0 for open cells, else the Chebyshev distance (in cells) from the cell to the nearest open
        /// cell or the outside of the lot (a building cell on the lot edge is 1).</summary>
        internal static int[] BuildingDepth(LotLayout p)
        {
            int w = p.Width, d = p.Depth, n = w * d;
            var dist = new int[n];
            var queue = new Queue<int>();
            for (var z = 0; z < d; z++)
                for (var x = 0; x < w; x++)
                {
                    var i = z * w + x;
                    if (p[x, z] != CellFunction.Building) { dist[i] = 0; continue; }
                    if (x == 0 || z == 0 || x == w - 1 || z == d - 1) { dist[i] = 1; queue.Enqueue(i); continue; }
                    dist[i] = int.MaxValue;
                }
            // seed interior building cells next to open cells
            for (var z = 0; z < d; z++)
                for (var x = 0; x < w; x++)
                {
                    var i = z * w + x;
                    if (dist[i] != int.MaxValue) continue;
                    for (var dz = -1; dz <= 1 && dist[i] == int.MaxValue; dz++)
                        for (var dx = -1; dx <= 1; dx++)
                            if (p[x + dx, z + dz] != CellFunction.Building) { dist[i] = 1; queue.Enqueue(i); break; }
                }
            while (queue.Count > 0)
            {
                var i = queue.Dequeue();
                int cx = i % w, cz = i / w;
                for (var dz = -1; dz <= 1; dz++)
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        int nx = cx + dx, nz = cz + dz;
                        if (!p.InBounds(nx, nz)) continue;
                        var j = nz * w + nx;
                        if (dist[j] <= dist[i] + 1) continue;
                        dist[j] = dist[i] + 1;
                        queue.Enqueue(j);
                    }
            }
            return dist;
        }

        /// <summary>Low-density residential: a detached house at the front, garden around/behind, often a
        /// driveway beside it.</summary>
        private static void PlanHouse(LotLayout p, DeterministicRandom r)
        {
            int w = p.Width, d = p.Depth;
            Fill(p, 0, 0, w, d, CellFunction.Garden);
            // Lots beyond 8x6 get a bigger house (a villa) on the same rng calls; smaller lots are unchanged.
            var large = LotLayout.IsLarge(w, d);
            int hw = w <= 2 ? w : r.Range(2, System.Math.Min(w, large ? System.Math.Max(4, w / 2) : 4) + 1);
            int hd = d == 1 ? 1 : d == 2 ? (r.Chance(0.3f) ? 2 : 1) : r.Range(System.Math.Max(1, d / 3), System.Math.Min(large ? 4 : 3, (d + 1) / 2) + 1);
            int x0 = r.Range(0, w - hw + 1);
            Fill(p, x0, 0, x0 + hw, hd, CellFunction.Building);
            if (hw < w && r.Chance(0.7f))
            {
                // driveway beside the house
                var left = x0 > 0 && (x0 + hw >= w || r.Chance(0.5f));
                var dx = left ? x0 - 1 : x0 + hw;
                Fill(p, dx, 0, dx + 1, System.Math.Max(1, System.Math.Min(hd, 2)), CellFunction.Parking);
            }
            else if (w >= 2 && hw == w && d - hd >= 2 && r.Chance(0.3f))
            {
                // terrace behind the house
                Fill(p, 0, hd, w, hd + 1, CellFunction.Walkway);
            }
        }

        /// <summary>Medium residential / low-medium mixed use: a row or perimeter block along the street, with a
        /// rear garden, an optional side passage, and on larger lots a U-shape around a rear courtyard.</summary>
        private static void PlanRow(LotLayout p, DeterministicRandom r, bool lighter)
        {
            int w = p.Width, d = p.Depth;
            Fill(p, 0, 0, w, d, CellFunction.Garden);
            int bd = d <= 2 ? (d == 2 && r.Chance(0.4f) ? 1 : d) : r.Range(System.Math.Max(2, (d + 1) / 2), d);
            if (lighter && bd > 2) bd--;
            int bx0 = 0, bx1 = w;
            var passage = -1;
            if (w >= 3 && bd < d && r.Chance(0.4f))
            {
                passage = r.Chance(0.5f) ? 0 : w - 1;
                if (passage == 0) bx0 = 1; else bx1 = w - 1;
                Fill(p, passage, 0, passage + 1, d, CellFunction.Walkway);
            }
            Fill(p, bx0, 0, bx1, bd, CellFunction.Building);
            var rear = d - bd;
            if (rear <= 0) return;
            if (bx1 - bx0 >= 3 && rear >= 2 && r.Chance(0.5f))
            {
                // U-shape: wings along both sides, courtyard between them.
                int wingEnd = rear >= 3 && r.Chance(0.5f) ? d - 1 : d;
                Fill(p, bx0, bd, bx0 + 1, wingEnd, CellFunction.Building);
                Fill(p, bx1 - 1, bd, bx1, wingEnd, CellFunction.Building);
                Fill(p, bx0 + 1, bd, bx1 - 1, wingEnd, CellFunction.Courtyard);
            }
            else if (passage >= 0 && rear >= 2 && r.Chance(0.4f))
            {
                // rear parking reached through the passage
                Fill(p, bx0, d - 1, bx1, d, CellFunction.Parking);
            }
        }

        /// <summary>High-density residential / mixed use: perimeter block with central courtyard, U-block, or a
        /// big footprint on deep and wide lots; a near-full block on small lots.</summary>
        private static void PlanHighResidential(LotLayout p, DeterministicRandom r)
        {
            int w = p.Width, d = p.Depth;
            if (w >= 4 && d >= 4)
            {
                var v = r.NextFloat();
                if (v < 0.45f)
                {
                    Fill(p, 0, 0, w, d, CellFunction.Building);
                    // thicker street wing on deep lots
                    var front = d >= 5 && r.Chance(0.5f) ? 2 : 1;
                    var back = w >= 6 && d >= 6 && r.Chance(0.5f) ? 2 : 1;
                    Fill(p, 1, front, w - 1, d - back, CellFunction.Courtyard);
                    return;
                }
                if (v < 0.7f)
                {
                    Fill(p, 0, 0, w, d, CellFunction.Garden);
                    var front = d >= 5 && r.Chance(0.5f) ? 2 : 1;
                    Fill(p, 0, 0, w, d - 1, CellFunction.Building);
                    Fill(p, 1, front, w - 1, d - 1, CellFunction.Courtyard); // U open to the rear garden row
                    return;
                }
                // big footprint, maybe minus a side walkway and rear row
                Fill(p, 0, 0, w, d, CellFunction.Building);
                if (r.Chance(0.6f)) Fill(p, 0, d - 1, w, d, CellFunction.Garden);
                if (r.Chance(0.5f))
                {
                    var s = r.Chance(0.5f) ? 0 : w - 1;
                    Fill(p, s, 0, s + 1, d, CellFunction.Walkway);
                    if (p[w - 1 - s, d - 1] == CellFunction.Garden && r.Chance(0.5f))
                        Fill(p, 0, d - 1, w, d, CellFunction.Parking);
                    p[s, d - 1] = p[w - 1 - s, d - 1] == CellFunction.Parking ? CellFunction.Parking : CellFunction.Walkway;
                }
                return;
            }
            Fill(p, 0, 0, w, d, CellFunction.Garden);
            var bd = d >= 3 && r.Chance(0.5f) ? d - 1 : d;
            if (w >= 3 && d >= 2 && r.Chance(0.35f))
            {
                var s = r.Chance(0.5f) ? 0 : w - 1;
                Fill(p, s, 0, s + 1, d, CellFunction.Walkway);
                Fill(p, s == 0 ? 1 : 0, 0, s == 0 ? w : w - 1, bd, CellFunction.Building);
            }
            else Fill(p, 0, 0, w, bd, CellFunction.Building);
        }

        /// <summary>Commercial: building on the street line; parking behind (via a side driveway) or beside.</summary>
        private static void PlanCommercial(LotLayout p, Density density, DeterministicRandom r)
        {
            int w = p.Width, d = p.Depth;
            Frac(density, 0.4f, 0.55f, 0.75f, out var lo, out var hi);
            int bd = DepthFrom(d, lo, hi, r);
            if (w >= 3 && d >= 2 && r.Chance(density == Density.High ? 0.2f : 0.4f))
            {
                // parking beside the building, building almost full depth
                int bw = Clamp((int)System.Math.Round(w * r.Range(0.45f, 0.7f)), 1, w - 1);
                int x0 = r.Chance(0.5f) ? 0 : w - bw;
                Fill(p, 0, 0, w, d, CellFunction.Parking);
                Fill(p, x0, 0, x0 + bw, System.Math.Max(bd, d - 1), CellFunction.Building);
                return;
            }
            if (bd < d && w >= 2)
            {
                // rear parking with a driveway along one side
                Fill(p, 0, 0, w, d, CellFunction.Parking);
                var s = r.Chance(0.5f) ? 0 : w - 1;
                Fill(p, s == 0 ? 1 : 0, 0, s == 0 ? w : w - 1, bd, CellFunction.Building);
                return;
            }
            Fill(p, 0, 0, w, d, CellFunction.Walkway); // rear service yard
            Fill(p, 0, 0, w, bd, CellFunction.Building);
        }

        /// <summary>Office: a plaza at the front plus the building; parking or garden behind.</summary>
        private static void PlanOffice(LotLayout p, Density density, DeterministicRandom r)
        {
            int w = p.Width, d = p.Depth;
            Frac(density, 0.45f, 0.6f, 0.75f, out var lo, out var hi);
            if (w == 1)
            {
                Fill(p, 0, 0, 1, d, CellFunction.Garden);
                Fill(p, 0, 0, 1, DepthFrom(d, lo, hi, r), CellFunction.Building);
                return;
            }
            var rearFn = r.Chance(0.5f) ? CellFunction.Parking : CellFunction.Garden;
            if (w >= 3 && d >= 3 && r.Chance(0.5f))
            {
                // forecourt: plaza along the street, entrance pavilion in the middle, body behind
                Fill(p, 0, 0, w, d, rearFn);
                Fill(p, 0, 0, w, 1, CellFunction.Plaza);
                int ew = w >= 6 ? 2 : 1;
                int ex = (w - ew) / 2 + (w - ew > 1 && r.Chance(0.5f) ? (r.Chance(0.5f) ? 1 : -1) : 0);
                ex = Clamp(ex, 0, w - ew);
                int bodyDepth = Clamp(DepthFrom(d, lo, hi, r), 1, d - 1);
                int bw = w >= 4 && r.Chance(0.6f) ? w - 2 : w;
                int bx = (w - bw) / 2;
                Fill(p, ex, 0, ex + ew, 1, CellFunction.Building);
                Fill(p, bx, 1, bx + bw, 1 + bodyDepth, CellFunction.Building);
                if (bw == w && 1 + bodyDepth < d) Fill(p, 0, 1 + bodyDepth, w, d, CellFunction.Garden); // sealed behind
                return;
            }
            // building to one side, plaza in front of the other side
            int bwid = Clamp((int)System.Math.Round(w * r.Range(0.5f, 0.75f)), 1, w - 1);
            int x0 = r.Chance(0.5f) ? 0 : w - bwid;
            int bd = DepthFrom(d, System.Math.Max(lo, 0.6f), 1f, r);
            int pd = d >= 3 ? r.Range(1, 3) : 1;
            Fill(p, 0, 0, w, d, rearFn);
            Fill(p, 0, 0, w, pd, CellFunction.Plaza);
            Fill(p, x0, 0, x0 + bwid, bd, CellFunction.Building);
        }

        /// <summary>Industrial: a big shed plus a yard (parking/loading) that trucks reach from the street.</summary>
        private static void PlanIndustrial(LotLayout p, Density density, DeterministicRandom r)
        {
            int w = p.Width, d = p.Depth;
            Frac(density, 0.5f, 0.6f, 0.7f, out var lo, out var hi);
            Fill(p, 0, 0, w, d, CellFunction.Parking);
            if (w == 1)
            {
                var bd1 = DepthFrom(d, lo, hi, r);
                Fill(p, 0, 0, 1, bd1, CellFunction.Building);
                Fill(p, 0, bd1, 1, d, CellFunction.Walkway); // rear yard (no truck access)
                return;
            }
            if (r.Chance(0.5f))
            {
                // shed along one side, yard beside it
                int bw = Clamp((int)System.Math.Round(w * r.Range(lo, hi)), 1, w - 1);
                int x0 = r.Chance(0.5f) ? 0 : w - bw;
                int bd = d >= 3 && r.Chance(0.4f) ? d - 1 : d;
                Fill(p, x0, 0, x0 + bw, bd, CellFunction.Building);
            }
            else
            {
                // shed at the front, yard behind via a side drive
                int bd = DepthFrom(d, lo, hi, r);
                var s = r.Chance(0.5f) ? 0 : w - 1;
                Fill(p, s == 0 ? 1 : 0, 0, s == 0 ? w : w - 1, bd, CellFunction.Building);
            }
        }

        // ------------------------------------------------------------------ repair

        /// <summary>Enforce the validator rules, changing only cells flagged mutable.</summary>
        internal static void Repair(LotLayout L, bool[] mutable, ZoneKind zone)
        {
            int w = L.Width, d = L.Depth, n = w * d;
            CellFunction F(int i) => L[i % w, i / w];
            void Set(int i, CellFunction f) => L[i % w, i / w] = f;

            // 1. at least one building cell
            if (L.Count(CellFunction.Building) == 0)
            {
                var best = -1;
                var bestScore = int.MaxValue;
                for (var i = 0; i < n; i++)
                {
                    if (!mutable[i]) continue;
                    int x = i % w, z = i / w;
                    var score = z * 100 + System.Math.Abs(2 * x - (w - 1)); // front first, then centre
                    if (score < bestScore) { bestScore = score; best = i; }
                }
                if (best < 0) return;
                Set(best, CellFunction.Building);
            }

            RepairBuilding(L, mutable);

            // 4. open regions not touching the front: no auto parking / plaza there
            var yard = zone == ZoneKind.Commercial || zone == ZoneKind.Industrial ? CellFunction.Walkway : CellFunction.Garden;
            foreach (var region in LayoutGrid.Components(L, c => c != CellFunction.Building))
            {
                var touchesFront = false;
                foreach (var i in region) if (i < w) { touchesFront = true; break; }
                if (touchesFront) continue;
                foreach (var i in region)
                {
                    if (!mutable[i]) continue;
                    if (F(i) == CellFunction.Parking) Set(i, yard);
                    else if (F(i) == CellFunction.Plaza) Set(i, CellFunction.Courtyard);
                }
            }

            // 4b. painted parking cut off from the road: carve a driveway (Parking) through auto cells.
            ConnectPaintedParking(L, mutable);

            // 5. courtyards must be enclosed
            foreach (var group in LayoutGrid.Components(L, c => c == CellFunction.Courtyard))
            {
                if (LayoutValidator.IsEnclosedCourtyard(L, group)) continue;
                foreach (var i in group) if (mutable[i]) Set(i, CellFunction.Garden);
            }

            // 6. nothing left Empty
            for (var i = 0; i < n; i++) if (mutable[i] && F(i) == CellFunction.Empty) Set(i, CellFunction.Garden);
        }

        /// <summary>Steps 2-3: connect building groups (or drop unreachable auto-placed ones) and make the
        /// building reach the front row, through auto cells only.</summary>
        private static void RepairBuilding(LotLayout L, bool[] mutable)
        {
            int w = L.Width, d = L.Depth, n = w * d;
            CellFunction F(int i) => L[i % w, i / w];
            void Set(int i, CellFunction f) => L[i % w, i / w] = f;
            if (L.Count(CellFunction.Building) == 0) return;

            // 2. connect building components (main = largest touching the front, else largest)
            for (var guard = 0; guard < n; guard++)
            {
                var comps = LayoutGrid.Components(L, c => c == CellFunction.Building);
                if (comps.Count <= 1) break;
                var main = PickMain(comps, w);
                var mainSet = new HashSet<int>(comps[main]);
                var changed = false;
                for (var ci = 0; ci < comps.Count && !changed; ci++)
                {
                    if (ci == main) continue;
                    var other = new HashSet<int>(comps[ci]);
                    var path = LayoutGrid.ShortestPath(w, d, mainSet, other.Contains, j => mutable[j] && F(j) != CellFunction.Building);
                    if (path != null)
                    {
                        foreach (var j in path) Set(j, CellFunction.Building);
                        changed = true;
                    }
                    else
                    {
                        // unreachable: drop the orphan if it was auto-placed
                        var allMutable = true;
                        foreach (var j in comps[ci]) if (!mutable[j]) { allMutable = false; break; }
                        if (allMutable) { foreach (var j in comps[ci]) Set(j, CellFunction.Garden); changed = true; }
                    }
                }
                if (!changed) break; // painted cells make it impossible
            }

            // 3. building must touch the front row
            var atFront = false;
            for (var x = 0; x < w; x++) if (L[x, 0] == CellFunction.Building) atFront = true;
            if (!atFront)
            {
                var comps = LayoutGrid.Components(L, c => c == CellFunction.Building);
                var src = new HashSet<int>(comps[PickMain(comps, w)]);
                var path = LayoutGrid.ShortestPath(w, d, src, j => j < w && mutable[j], j => mutable[j]);
                if (path != null) foreach (var j in path) Set(j, CellFunction.Building);
            }

        }

        /// <summary>For each open region holding (painted) parking that the road cannot reach, try candidate
        /// driveways (shortest path to each reachable street cell, around the building first, then through auto
        /// building cells; shortest first). A driveway is kept only if, after re-repairing the building without
        /// touching the drive, the building rules hold and the parking reaches the street.</summary>
        private static void ConnectPaintedParking(LotLayout L, bool[] mutable)
        {
            int w = L.Width, d = L.Depth, n = w * d;
            var failed = new HashSet<int>(); // region representative cells we gave up on
            for (var guard = 0; guard < n; guard++)
            {
                List<int>? region = null;
                foreach (var r in LayoutGrid.Components(L, c => c != CellFunction.Building))
                {
                    var touchesFront = false;
                    var hasParking = false;
                    foreach (var i in r)
                    {
                        if (i < w) touchesFront = true;
                        if (L[i % w, i / w] == CellFunction.Parking) hasParking = true;
                    }
                    if (!touchesFront && hasParking && !failed.Contains(r[0])) { region = r; break; }
                }
                if (region == null) return;
                if (!TryCarve(L, mutable, region)) failed.Add(region[0]);
            }
        }

        private static bool TryCarve(LotLayout L, bool[] mutable, List<int> region)
        {
            int w = L.Width, d = L.Depth, n = w * d;
            var regionSet = new HashSet<int>(region);
            var targets = new List<int>();
            for (var j = 0; j < n; j++)
                if (!regionSet.Contains(j) && (StreetOpen(L, j) || (j < w && mutable[j]))) targets.Add(j);
            var candidates = new List<List<int>>();
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var throughBuilding = attempt == 1;
                foreach (var t in targets)
                {
                    if (!throughBuilding && L[t % w, t / w] == CellFunction.Building) continue;
                    var path = LayoutGrid.ShortestPath(w, d, regionSet, j => j == t,
                        j => mutable[j] && (throughBuilding || L[j % w, j / w] != CellFunction.Building));
                    if (path != null) candidates.Add(path);
                }
            }
            var order = new List<int>();
            for (var i = 0; i < candidates.Count; i++) order.Add(i);
            order.Sort((a, b) =>
            {
                var c = candidates[a].Count.CompareTo(candidates[b].Count);
                return c != 0 ? c : a.CompareTo(b);
            });
            foreach (var ci in order)
            {
                var path = new List<int>(candidates[ci]);
                var target = path[path.Count - 1];
                if (StreetOpen(L, target)) path.RemoveAt(path.Count - 1); // already open: keep as is
                var saved = L.ToArray();
                foreach (var j in path) L[j % w, j / w] = CellFunction.Parking;
                // Carving may orphan an auto-placed wing: drop or reconnect it, without refilling the drive.
                var keep = (bool[])mutable.Clone();
                foreach (var j in path) keep[j] = false;
                foreach (var j in region) keep[j] = false;
                keep[target] = false;
                RepairBuilding(L, keep);
                if (BuildingRulesHold(L) && StreetOpen(L, region[0])) return true;
                for (var k = 0; k < n; k++) L[k % w, k / w] = saved[k];
            }
            return false;
        }

        /// <summary>True if cell j is open space in a region that touches the front row.</summary>
        private static bool StreetOpen(LotLayout L, int j)
        {
            int w = L.Width;
            if (L[j % w, j / w] == CellFunction.Building) return false;
            foreach (var region in LayoutGrid.Components(L, c => c != CellFunction.Building))
            {
                if (region.BinarySearch(j) < 0) continue;
                foreach (var i in region) if (i < w) return true;
                return false;
            }
            return false;
        }

        private static bool BuildingRulesHold(LotLayout L)
        {
            var comps = LayoutGrid.Components(L, c => c == CellFunction.Building);
            if (comps.Count != 1) return false;
            foreach (var i in comps[0]) if (i < L.Width) return true;
            return false;
        }

        private static int PickMain(List<List<int>> comps, int w)
        {
            var best = 0;
            for (var i = 1; i < comps.Count; i++)
            {
                bool fi = comps[i][0] < w, fb = comps[best][0] < w; // components are sorted: [0] is the min index
                if (fi != fb) { if (fi) best = i; continue; }
                if (comps[i].Count > comps[best].Count) best = i;
            }
            return best;
        }

        // ------------------------------------------------------------------ site roads (v2)

        /// <summary>v2: make the parking usable in game. Only auto (mutable) cells change. Steps:
        /// (1) connect painted road groups that miss the street, through auto open cells;
        /// (2) greedy driveways: candidate road = the cheapest path (0-1 BFS: existing road free, each new cell 1) from
        /// the street / the road network through auto Parking / Walkway / Garden cells to any cell; its gain = parking
        /// cells it newly serves (4-adjacent). The first spine takes the best gain (then the fewest new cells, then the
        /// lowest cell index); later branches only if gain &gt; new cells. (3) auto parking still unserved becomes
        /// paving (front row) or the zone's yard. If painted parking stays unserved and nothing road-like was painted,
        /// the whole step is undone (v1 result). Pure function of the layout: no rng.</summary>
        internal static void BuildSiteRoads(LotLayout L, bool[] mutable, ZoneKind zone)
        {
            int w = L.Width, d = L.Depth, n = w * d;
            if (L.Count(CellFunction.Parking) == 0 && L.Count(CellFunction.Road) == 0 && L.Count(CellFunction.ServiceBay) == 0) return;
            var yard = zone == ZoneKind.Commercial || zone == ZoneKind.Industrial ? CellFunction.Walkway : CellFunction.Garden;
            var before = L.ToArray();
            CellFunction F(int i) => L[i % w, i / w];
            bool Passable(int i)
            {
                var f = F(i);
                return mutable[i] && (f == CellFunction.Parking || f == CellFunction.Walkway || f == CellFunction.Garden || f == CellFunction.Empty);
            }

            // (1) painted road groups that miss the street
            for (var guard = 0; guard < n; guard++)
            {
                var used = UsedRoads(L);
                List<int>? group = null;
                foreach (var g in LayoutGrid.Components(L, c => c == CellFunction.Road))
                    if (!used[g[0]]) { group = g; break; }
                if (group == null) break;
                var (dist, prev) = RoadBfs(L, used, Passable);
                int best = -1;
                foreach (var i in group) if (dist[i] >= 0 && (best < 0 || dist[i] < dist[best])) best = i;
                if (best < 0) break; // painted cells make it impossible: the validator reports it
                for (var c = best; c >= 0; c = prev[c]) if (F(c) != CellFunction.Road) L[c % w, c / w] = CellFunction.Road;
            }

            // (2) driveways
            for (var guard = 0; guard < n; guard++)
            {
                var used = UsedRoads(L);
                var anyUsed = false;
                for (var i = 0; i < n; i++) if (used[i]) { anyUsed = true; break; }
                var unserved = new List<int>();
                for (var i = 0; i < n; i++)
                    if (F(i) == CellFunction.Parking && !Served(L, used, i)) unserved.Add(i);
                unserved.AddRange(UnservedBays(L, used));
                if (unserved.Count == 0) break;
                var (dist, prev) = RoadBfs(L, used, Passable);
                int bestT = -1, bestGain = 0, bestCost = int.MaxValue;
                var onPath = new bool[n];
                for (var t = 0; t < n; t++)
                {
                    if (dist[t] <= 0) continue; // unreachable, or already road
                    Array.Clear(onPath, 0, n);
                    for (var c = t; c >= 0; c = prev[c]) if (F(c) != CellFunction.Road) onPath[c] = true;
                    var gain = 0;
                    foreach (var q in unserved)
                    {
                        if (onPath[q]) continue;
                        int qx = q % w, qz = q / w;
                        for (var k = 0; k < 4; k++)
                        {
                            int nx = qx + LayoutGrid.Dx[k], nz = qz + LayoutGrid.Dz[k];
                            if (L.InBounds(nx, nz) && onPath[nz * w + nx]) { gain++; break; }
                        }
                    }
                    var cost = dist[t];
                    if (gain > bestGain || (gain == bestGain && gain > 0 && cost < bestCost))
                    {
                        bestT = t; bestGain = gain; bestCost = cost;
                    }
                }
                if (bestT < 0 || (anyUsed && bestGain <= bestCost)) break;
                for (var c = bestT; c >= 0; c = prev[c]) if (F(c) != CellFunction.Road) L[c % w, c / w] = CellFunction.Road;
            }

            // (3) leftovers
            {
                var used = UsedRoads(L);
                for (var i = 0; i < n; i++)
                    if (mutable[i] && F(i) == CellFunction.Parking && !Served(L, used, i))
                        L[i % w, i / w] = i < w ? CellFunction.Walkway : yard;
                // Painted parking we could not serve (it would need a drive through painted cells or the building) and
                // no painted road: fall back to the v1 result (paved parking, no lanes) rather than a validator error.
                var paintedRoad = false;
                var paintedUnserved = false;
                for (var i = 0; i < n; i++)
                {
                    if (!mutable[i] && F(i) == CellFunction.Road) paintedRoad = true;
                    if (!mutable[i] && F(i) == CellFunction.Parking && !Served(L, used, i)) paintedUnserved = true;
                }
                if (UnservedBays(L, used).Count > 0) paintedUnserved = true;
                if (paintedUnserved && !paintedRoad)
                    for (var i = 0; i < n; i++) L[i % w, i / w] = before[i];
            }
        }

        /// <summary>Cells of the service bay groups (4-connected) of which no cell touches a used road: a bay group
        /// needs one road along it (long-vehicle bays reach back through the group). Always painted cells.</summary>
        private static List<int> UnservedBays(LotLayout L, bool[] usedRoads)
        {
            var result = new List<int>();
            if (L.Count(CellFunction.ServiceBay) == 0) return result;
            foreach (var g in LayoutGrid.Components(L, c => c == CellFunction.ServiceBay))
            {
                var served = false;
                foreach (var i in g) if (Served(L, usedRoads, i)) { served = true; break; }
                if (!served) result.AddRange(g);
            }
            return result;
        }

        /// <summary>Road cells in groups that touch the front row.</summary>
        private static bool[] UsedRoads(LotLayout L)
        {
            int w = L.Width;
            var used = new bool[w * L.Depth];
            foreach (var g in LayoutGrid.Components(L, c => c == CellFunction.Road))
                if (g[0] < w) foreach (var i in g) used[i] = true;
            return used;
        }

        private static bool Served(LotLayout L, bool[] usedRoads, int i)
        {
            int w = L.Width, x = i % w, z = i / w;
            for (var k = 0; k < 4; k++)
            {
                int nx = x + LayoutGrid.Dx[k], nz = z + LayoutGrid.Dz[k];
                if (L.InBounds(nx, nz) && usedRoads[nz * w + nx]) return true;
            }
            return false;
        }

        /// <summary>0-1 BFS: dist = number of NEW road cells on the cheapest path from the street / used road
        /// network to each cell (0 for used roads; stepping onto any road cell is free). prev = predecessor, -1 at
        /// the start. Unreachable = -1. Deterministic (fixed neighbour order, deque).</summary>
        private static (int[] dist, int[] prev) RoadBfs(LotLayout L, bool[] used, Func<int, bool> passable)
        {
            int w = L.Width, d = L.Depth, n = w * d;
            var dist = new int[n];
            var prev = new int[n];
            for (var i = 0; i < n; i++) { dist[i] = int.MaxValue; prev[i] = -1; }
            var dq = new LinkedList<int>();
            for (var i = 0; i < n; i++) if (used[i]) { dist[i] = 0; dq.AddLast(i); }
            for (var x = 0; x < w; x++)
            {
                if (dist[x] == 0) continue;
                if (L[x, 0] == CellFunction.Road) { dist[x] = 0; dq.AddLast(x); }
                else if (passable(x)) { dist[x] = 1; dq.AddLast(x); }
            }
            while (dq.Count > 0)
            {
                var i = dq.First!.Value; dq.RemoveFirst();
                int cx = i % w, cz = i / w;
                for (var k = 0; k < 4; k++)
                {
                    int nx = cx + LayoutGrid.Dx[k], nz = cz + LayoutGrid.Dz[k];
                    if (!L.InBounds(nx, nz)) continue;
                    var j = nz * w + nx;
                    var isRoad = L[nx, nz] == CellFunction.Road;
                    if (!isRoad && !passable(j)) continue;
                    var nd = dist[i] + (isRoad ? 0 : 1);
                    if (nd >= dist[j]) continue;
                    dist[j] = nd; prev[j] = i;
                    if (isRoad) dq.AddFirst(j); else dq.AddLast(j);
                }
            }
            for (var i = 0; i < n; i++) if (dist[i] == int.MaxValue) dist[i] = -1;
            return (dist, prev);
        }

        // ------------------------------------------------------------------ helpers

        private static void Fill(LotLayout p, int x0, int z0, int x1, int z1, CellFunction f)
        {
            x0 = System.Math.Max(0, x0); z0 = System.Math.Max(0, z0);
            x1 = System.Math.Min(p.Width, x1); z1 = System.Math.Min(p.Depth, z1);
            for (var z = z0; z < z1; z++)
                for (var x = x0; x < x1; x++)
                    p[x, z] = f;
        }

        private static int Clamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;

        /// <summary>Building depth in cells as a random fraction of the lot depth, at least 1.</summary>
        private static int DepthFrom(int d, float lo, float hi, DeterministicRandom r)
            => Clamp((int)System.Math.Round(d * r.Range(lo, hi)), 1, d);

        private static void Frac(Density density, float low, float medium, float high, out float lo, out float hi)
        {
            var c = density == Density.Low ? low : density == Density.Medium ? medium : high;
            lo = c - 0.15f;
            hi = System.Math.Min(1f, c + 0.15f);
        }
    }
}
