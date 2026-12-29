using System;
using System.Collections.Generic;
using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Geometry;
using Architecte.Core.Layout;
using Architecte.Core.Massing;
using Architecte.Core.Math;
using Architecte.Core.Styles;
using Architecte.Core.Textures;

namespace Architecte.Core.Props
{
    public sealed class PropOptions
    {
        /// <summary>Hard cap of props per building level (ground + roof + facade).</summary>
        public int MaxPerLot { get; set; } = 96;
        /// <summary>Ground props per lot (also limited to 6 + 3 per open cell).</summary>
        public int MaxGround { get; set; } = 64;
        public int MaxRoofPerLevel { get; set; } = 12;
        public int MaxFacadePerLevel { get; set; } = 16;
        public bool Ground { get; set; } = true;
        public bool Roof { get; set; } = true;
        public bool Facade { get; set; } = true;
        /// <summary>Hedges / fences along the lot boundary (net lanes in game).</summary>
        public bool Boundaries { get; set; } = true;
        /// <summary>Tile world sizes decide the facade bay rhythm (entrance position). Default: the standard atlas.</summary>
        public IAtlasLayout? Atlas { get; set; }

        /// <summary>Multiplier of <see cref="MaxPerLot"/> and <see cref="MaxGround"/> for a lot: 1 up to the vanilla 8x6,
        /// then lot cells / 48 capped at 2 (a 16x12 lot may hold twice the props of an 8x6 one, not four times).</summary>
        public static float LargeLotScale(int width, int depth)
            => LotLayout.IsLarge(width, depth) ? System.Math.Min(2f, System.Math.Max(1f, width * depth / 48f)) : 1f;

        public static int Scaled(int cap, int width, int depth) => (int)System.Math.Round(cap * LargeLotScale(width, depth));
    }

    /// <summary>Planned props of one design, per building level.</summary>
    public sealed class PropPlan
    {
        public static readonly PropPlan Empty = new PropPlan(new[] { new PropPlacement[0], new PropPlacement[0], new PropPlacement[0], new PropPlacement[0], new PropPlacement[0] },
            new BoundarySegment[0]);

        private readonly PropPlacement[][] _levels;
        private readonly BoundarySegment[] _segments;

        internal PropPlan(PropPlacement[][] levels, BoundarySegment[] segments) { _levels = levels; _segments = segments; }

        /// <summary>A copy without the placements <paramref name="drop"/> matches (boundaries kept).</summary>
        public PropPlan Without(System.Func<PropPlacement, bool> drop)
        {
            var levels = new PropPlacement[_levels.Length][];
            for (var i = 0; i < levels.Length; i++)
            {
                var keep = new System.Collections.Generic.List<PropPlacement>();
                foreach (var p in _levels[i]) if (!drop(p)) keep.Add(p);
                levels[i] = keep.ToArray();
            }
            return new PropPlan(levels, _segments);
        }

        /// <summary>Hedge / fence runs shown at a building level 1..5 (see <see cref="BoundaryPlanner"/>).</summary>
        public IReadOnlyList<BoundarySegment> SegmentsForLevel(int level)
        {
            var l = System.Math.Max(1, System.Math.Min(5, level));
            var list = new List<BoundarySegment>();
            foreach (var s in _segments) if (s.MinLevel <= l) list.Add(s);
            return list;
        }

        public IReadOnlyList<BoundarySegment> AllSegments => _segments;

        /// <summary>Everything shown at a building level 1..5.</summary>
        public IReadOnlyList<PropPlacement> ForLevel(int level) => _levels[System.Math.Max(1, System.Math.Min(5, level)) - 1];

        public int CountAt(int level) => ForLevel(level).Count;
    }

    /// <summary>Plans building-attached props (trees, benches, playgrounds, lamps, rooftop plant, entrance lamps,
    /// awnings, signs) from the lot layout, the massing and the zone. Pure and deterministic: every rule draws from
    /// its own fork of the design seed (by cell or volume), so adding a rule never moves the others.
    ///
    /// <para>Rules (ground props are planned once for all levels and gated by <see cref="PropPlacement.MinLevel"/>,
    /// so a building only gains props as it levels up; roof and facade props follow each level's massing):</para>
    /// <list type="bullet">
    /// <item>Garden: two trees on a jittered 2x2 grid (diagonal pair), shrubs in the other quarters (hedges and
    /// fences along the lot edge come from <see cref="BoundaryPlanner"/> as lane segments).</item>
    /// <item>Courtyard (per connected group): residential/mixed get a playground set (swing from 3 cells, slide
    /// from 4), a tree per cell (first always, others 60%), benches facing the cell centre, a picnic table from 3
    /// cells, a bin from 2.</item>
    /// <item>Plaza (per group): fountain (4+ cells; 2+ cells from level 3), per cell a planter, a bench and maybe an
    /// urban tree, lamps on every other cell, a bike rack for commercial/office/mixed, a bin.</item>
    /// <item>Walkway: a lamp on every other cell at the path edge, bollards on front-row cells (level 2), a bin.</item>
    /// <item>Parking: a tree (else a shrub) in the strip behind the bays of a served cell; never on a bay or a
    /// road cell.</item>
    /// <item>Roofs (flat/parapet): AC units and vents by exposed area, kept off parapets and rooftop boxes; one
    /// antenna and (5+ floors, not industrial) one water tank on the top roof. Terraces get planters and a bench.</item>
    /// <item>Facades: two lamps beside each visible front entrance; shop fronts get awnings over the shopfront bays
    /// and a sign at one end.</item>
    /// </list>
    /// Ground props never overlap ground-floor footprints (trees, lamps and play sets also keep clear of upper
    /// volumes and canopies), road cells, parking bays or each other.</summary>
    public static class PropPlanner
    {
        /// <summary>StyleOptions key: "off" disables props for one design.</summary>
        public const string OptionKey = "props";
        public const string OptionOff = "off";

        private const ulong SaltProps = 0x50524F5053UL; // "PROPS" (independent of the generator's streams)
        private const float Eps = 1e-3f;

        public static bool DisabledFor(BuildingConfig cfg)
            => cfg.StyleOptions != null && cfg.StyleOptions.TryGetValue(OptionKey, out var v) && v == OptionOff;

        public static PropPlan Plan(GeneratedBuilding b, PropOptions? options = null)
        {
            var m = new BuildingMassing[5];
            for (var l = 1; l <= 5; l++) m[l - 1] = b.ForLevel(l).Massing;
            return Plan(b.Config, b.Layout, b.Site, m, options);
        }

        /// <param name="massingByLevel">Massing for levels 1..5 (index = level - 1).</param>
        public static PropPlan Plan(BuildingConfig cfg, LotLayout layout, SitePlan? site, IReadOnlyList<BuildingMassing> massingByLevel, PropOptions? options = null)
        {
            if (cfg == null) throw new ArgumentNullException(nameof(cfg));
            if (layout == null) throw new ArgumentNullException(nameof(layout));
            if (massingByLevel == null || massingByLevel.Count != 5) throw new ArgumentException("need the massing of levels 1..5", nameof(massingByLevel));
            if (DisabledFor(cfg)) return PropPlan.Empty;
            var o = options ?? new PropOptions();
            site ??= SitePlan.Empty;
            var root = new DeterministicRandom(cfg.Seed).Fork(SaltProps);

            var ground = new List<PropPlacement>();
            if (o.Ground) ground = PlanGround(cfg, layout, site, massingByLevel, root.Fork(1), o);

            var levels = new PropPlacement[5][];
            for (var l = 1; l <= 5; l++)
            {
                var list = new List<PropPlacement>();
                foreach (var p in ground) if (p.MinLevel <= l) list.Add(p);
                var m = massingByLevel[l - 1];
                if (o.Roof) list.AddRange(PlanRoof(cfg, m, root, o));
                if (o.Facade) list.AddRange(PlanFacade(cfg, m, root.Fork(3), o));
                list.RemoveAll(p => p.MinLevel > l);
                var maxPerLot = PropOptions.Scaled(o.MaxPerLot, layout.Width, layout.Depth);
                if (list.Count > maxPerLot) list.RemoveRange(maxPerLot, list.Count - maxPerLot);
                levels[l - 1] = list.ToArray();
            }
            var segments = o.Boundaries ? BoundaryPlanner.Plan(cfg, layout, massingByLevel, o.Atlas).ToArray() : new BoundarySegment[0];
            return new PropPlan(levels, segments);
        }

        // ================================================================ ground

        private sealed class GroundPlacer
        {
            private readonly LotLayout _layout;
            private readonly List<RectXZ> _groundRects = new List<RectXZ>();
            private readonly List<RectXZ> _allRects = new List<RectXZ>();
            private readonly List<RectXZ> _stalls = new List<RectXZ>();
            private readonly List<RectXZ> _roads = new List<RectXZ>();
            public readonly List<PropPlacement> Placed = new List<PropPlacement>();
            public int Cap;

            public GroundPlacer(LotLayout layout, SitePlan site, IReadOnlyList<BuildingMassing> massing)
            {
                _layout = layout;
                foreach (var m in massing)
                    foreach (var v in m.Volumes)
                    {
                        if (v.Height <= Eps) continue;
                        if (v.BaseY < Eps) AddUnique(_groundRects, v.Footprint);
                        AddUnique(_allRects, v.Footprint);
                    }
                foreach (var s in site.Spots) _stalls.Add(StallRect(s));
                for (var z = 0; z < layout.Depth; z++)
                    for (var x = 0; x < layout.Width; x++)
                        if (layout[x, z] == CellFunction.Road) _roads.Add(LotLayout.CellRect(x, z));
            }

            private static void AddUnique(List<RectXZ> list, RectXZ r) { if (!list.Contains(r)) list.Add(r); }

            public bool TryAdd(PropKind k, float x, float z, float yaw, int minLevel, DeterministicRandom rng, float age = 0f)
            {
                if (Placed.Count >= Cap) return false;
                float r = PropKinds.Radius(k), trunk = PropKinds.TrunkRadius(k);
                var lot = _layout.Bounds;
                const float edge = 0.2f;
                if (x < lot.MinX + trunk + edge || x > lot.MaxX - trunk - edge || z < lot.MinZ + trunk + edge || z > lot.MaxZ - trunk - edge) return false;
                int cx = (int)(x / LotLayout.CellSize), cz = (int)(z / LotLayout.CellSize);
                if (!_layout.InBounds(cx, cz) || !AllowsGroundProps(_layout[cx, cz])) return false;
                foreach (var rd in _roads) if (Dist(rd, x, z) < trunk + 0.3f) return false;
                var wall = PropKinds.IsTree(k) ? r - 0.5f : r;
                foreach (var g in _groundRects) if (Dist(g, x, z) < wall) return false;
                if (PropKinds.IsTall(k)) foreach (var a in _allRects) if (Dist(a, x, z) < wall) return false;
                var stallClear = PropKinds.IsTree(k) ? trunk : r;
                foreach (var s in _stalls) if (Dist(s, x, z) < stallClear) return false;
                foreach (var p in Placed)
                {
                    var sep = PropKinds.IsTree(k) && PropKinds.IsTree(p.Kind) ? r + p.Radius : trunk + PropKinds.TrunkRadius(p.Kind);
                    float dx = p.Position.X - x, dz = p.Position.Z - z;
                    if (dx * dx + dz * dz < sep * sep) return false;
                }
                Placed.Add(new PropPlacement(k, PropAnchor.Ground, new Vec3(x, 0f, z), yaw, minLevel, (byte)rng.Range(0, 256), age));
                return true;
            }
        }

        /// <summary>Cell functions that may carry ground props.</summary>
        public static bool AllowsGroundProps(CellFunction f)
            => f == CellFunction.Garden || f == CellFunction.Courtyard || f == CellFunction.Plaza || f == CellFunction.Walkway || f == CellFunction.Parking;

        /// <summary>A parking bay's rectangle (aisle edge to <see cref="SiteLanes.StallDepth"/> into the cell).</summary>
        public static RectXZ StallRect(ParkingSpot s)
        {
            var into = -s.Facing;
            var far1 = s.AisleA + into * SiteLanes.StallDepth;
            var far2 = s.AisleB + into * SiteLanes.StallDepth;
            var min = Vec3.Min(Vec3.Min(s.AisleA, s.AisleB), Vec3.Min(far1, far2));
            var max = Vec3.Max(Vec3.Max(s.AisleA, s.AisleB), Vec3.Max(far1, far2));
            return new RectXZ(min.X, min.Z, max.X, max.Z);
        }

        /// <summary>Distance from a point to a rectangle (0 inside).</summary>
        public static float Dist(RectXZ r, float x, float z)
        {
            var dx = System.Math.Max(System.Math.Max(r.MinX - x, 0f), x - r.MaxX);
            var dz = System.Math.Max(System.Math.Max(r.MinZ - z, 0f), z - r.MaxZ);
            return (float)System.Math.Sqrt(dx * dx + dz * dz);
        }

        private static readonly float[] QuarterX = { 2f, 6f, 2f, 6f };
        private static readonly float[] QuarterZ = { 2f, 2f, 6f, 6f };

        private static bool Residential(ZoneKind z) => z == ZoneKind.Residential || z == ZoneKind.MixedUse;
        private static bool Commercialish(ZoneKind z) => z == ZoneKind.Commercial || z == ZoneKind.Office || z == ZoneKind.MixedUse;

        /// <summary>Yaw (degrees) of LayoutGrid direction k (0 -x, 1 +x, 2 -z, 3 +z) and of its opposite.</summary>
        private static float YawOf(int k) { switch (k) { case 0: return 270f; case 1: return 90f; case 2: return 180f; default: return 0f; } }
        private static float YawTowards(int k) => YawOf(k ^ 1);

        private static List<PropPlacement> PlanGround(BuildingConfig cfg, LotLayout layout, SitePlan site, IReadOnlyList<BuildingMassing> massing, DeterministicRandom rng, PropOptions o)
        {
            var open = 0;
            for (var z = 0; z < layout.Depth; z++) for (var x = 0; x < layout.Width; x++) if (AllowsGroundProps(layout[x, z])) open++;
            var pl = new GroundPlacer(layout, site, massing) { Cap = System.Math.Min(PropOptions.Scaled(o.MaxGround, layout.Width, layout.Depth), 6 + 3 * open) };
            if (open == 0) return pl.Placed;
            int w = layout.Width;
            var conifer = cfg.Zone == ZoneKind.Industrial ? 0.4f : 0.2f;
            PropKind Tree(DeterministicRandom r) => r.Chance(conifer) ? PropKind.TreeConifer : PropKind.TreeDeciduous;
            float Age(DeterministicRandom r) => r.Range(0.3f, 0.55f);

            // ---- courtyards first (play sets need the most room), then plazas, gardens, walkways, parking
            foreach (var comp in LayoutGrid.Components(layout, f => f == CellFunction.Courtyard))
            {
                var r = rng.Fork(0x6300UL + (ulong)comp[0]);
                var used = new HashSet<int>();
                if (Residential(cfg.Zone))
                {
                    var play = new[] { PropKind.PlaygroundSet, PropKind.Swing, PropKind.Slide };
                    var minCells = new[] { 1, 3, 4 };
                    for (var p = 0; p < play.Length; p++)
                    {
                        if (comp.Count < minCells[p] || used.Count >= comp.Count) continue;
                        var start = r.Range(0, comp.Count);
                        for (var t = 0; t < comp.Count; t++)
                        {
                            var c = comp[(start + t) % comp.Count];
                            if (used.Contains(c)) continue;
                            var ctr = SiteLanes.Center(c % w, c / w);
                            if (pl.TryAdd(play[p], ctr.X + r.Range(-0.5f, 0.5f), ctr.Z + r.Range(-0.5f, 0.5f), 90f * r.Range(0, 4), p + 1, r)) { used.Add(c); break; }
                        }
                    }
                }
                for (var k = 0; k < comp.Count; k++)
                {
                    var c = comp[k];
                    var ctr = SiteLanes.Center(c % w, c / w);
                    var kind = Tree(r);
                    float jx = r.Range(-1.2f, 1.2f), jz = r.Range(-1.2f, 1.2f), yaw = r.Range(0f, 360f), age = Age(r);
                    var want = k == 0 || r.Chance(0.6f);
                    if (want && !used.Contains(c)) pl.TryAdd(kind, ctr.X + jx, ctr.Z + jz, yaw, 1, r, age);
                    if (k % 2 == 0 || comp.Count == 1)
                    {
                        var side = r.Range(0, 4);
                        for (var t = 0; t < 4; t++)
                        {
                            var s = (side + t) % 4;
                            var d = SiteLanes.Direction(s);
                            if (pl.TryAdd(PropKind.Bench, ctr.X + d.X * 2.8f, ctr.Z + d.Z * 2.8f, YawTowards(s), 1, r)) break;
                        }
                    }
                }
                if (comp.Count >= 3)
                {
                    var c = comp[r.Range(0, comp.Count)];
                    var ctr = SiteLanes.Center(c % w, c / w);
                    pl.TryAdd(PropKind.PicnicTable, ctr.X + 2.3f, ctr.Z - 2.3f, 90f * r.Range(0, 2), 2, r);
                }
                if (comp.Count >= 2)
                {
                    var c = comp[r.Range(0, comp.Count)];
                    var ctr = SiteLanes.Center(c % w, c / w);
                    pl.TryAdd(PropKind.TrashBin, ctr.X - 3.0f, ctr.Z + 3.0f, 0f, 2, r);
                }
            }

            foreach (var comp in LayoutGrid.Components(layout, f => f == CellFunction.Plaza))
            {
                var r = rng.Fork(0x6500UL + (ulong)comp[0]);
                if (comp.Count >= 2)
                {
                    float sx = 0f, sz = 0f;
                    foreach (var c in comp) { var cc = SiteLanes.Center(c % w, c / w); sx += cc.X; sz += cc.Z; }
                    float fx = sx / comp.Count, fz = sz / comp.Count;
                    int cx = (int)(fx / LotLayout.CellSize), cz = (int)(fz / LotLayout.CellSize);
                    if (!layout.InBounds(cx, cz) || !comp.Contains(cz * w + cx))
                    {
                        var mid = SiteLanes.Center(comp[comp.Count / 2] % w, comp[comp.Count / 2] / w);
                        fx = mid.X; fz = mid.Z;
                    }
                    pl.TryAdd(PropKind.Fountain, fx, fz, 0f, comp.Count >= 4 ? 1 : 3, r);
                }
                for (var k = 0; k < comp.Count; k++)
                {
                    var c = comp[k];
                    var ctr = SiteLanes.Center(c % w, c / w);
                    var corner = r.Range(0, 4); // planter corner; lamp and tree take the others
                    float Cx(int q, float off) => ctr.X + ((q & 1) == 0 ? -1f : 1f) * (4f - off);
                    float Cz(int q, float off) => ctr.Z + ((q & 2) == 0 ? -1f : 1f) * (4f - off);
                    pl.TryAdd(PropKind.Planter, Cx(corner, 1.3f), Cz(corner, 1.3f), 0f, 1, r);
                    var side = r.Range(0, 4);
                    for (var t = 0; t < 4; t++)
                    {
                        var s = (side + t) % 4;
                        var d = SiteLanes.Direction(s);
                        if (pl.TryAdd(PropKind.Bench, ctr.X + d.X * 2.8f, ctr.Z + d.Z * 2.8f, YawTowards(s), k % 2 == 0 ? 1 : 2, r)) break;
                    }
                    if (k % 2 == 0) pl.TryAdd(PropKind.StreetLamp, Cx(corner ^ 1, 0.8f), Cz(corner ^ 1, 0.8f), 0f, 1, r);
                    var treeYaw = r.Range(0f, 360f); var age = Age(r);
                    if (r.Chance(0.4f)) pl.TryAdd(PropKind.TreeDeciduous, Cx(corner ^ 3, 2.2f), Cz(corner ^ 3, 2.2f), treeYaw, 2, r, age);
                }
                {
                    var c = comp[r.Range(0, comp.Count)];
                    var ctr = SiteLanes.Center(c % w, c / w);
                    if (Commercialish(cfg.Zone))
                    {
                        var s = r.Range(0, 4);
                        var d = SiteLanes.Direction(s);
                        pl.TryAdd(PropKind.BikeRack, ctr.X + d.X * 1.4f + d.Z * 2.4f, ctr.Z + d.Z * 1.4f + d.X * 2.4f, YawOf(s) + 90f, 2, r);
                    }
                    pl.TryAdd(PropKind.TrashBin, ctr.X - 1.6f, ctr.Z - 3.2f, 0f, 1, r);
                }
            }

            for (var i = 0; i < layout.Width * layout.Depth; i++)
            {
                int x = i % w, z = i / w;
                if (layout[x, z] != CellFunction.Garden) continue;
                var r = rng.Fork(0x6100UL + (ulong)i);
                var ox = x * LotLayout.CellSize; var oz = z * LotLayout.CellSize;
                var order = r.Range(0, 2) == 0 ? new[] { 0, 3, 1, 2 } : new[] { 1, 2, 0, 3 };
                var trees = 0;
                for (var t = 0; t < 4; t++)
                {
                    var q = order[t];
                    float px = ox + QuarterX[q] + r.Range(-0.7f, 0.7f), pz = oz + QuarterZ[q] + r.Range(-0.7f, 0.7f);
                    var kind = Tree(r); float yaw = r.Range(0f, 360f), age = Age(r);
                    // The first tree that fits shows from level 1 (a quarter next to a wall may be too tight for a
                    // crown), a second one from level 2; quarters without a tree get a shrub.
                    if (trees < 2 && pl.TryAdd(kind, px, pz, yaw, trees == 0 ? 1 : 2, r, age)) { trees++; continue; }
                    pl.TryAdd(PropKind.Shrub, px, pz, yaw, t < 3 ? 1 : 3, r);
                }
                // (hedges along the lot edge are net lanes now: BoundaryPlanner)
            }

            foreach (var comp in LayoutGrid.Components(layout, f => f == CellFunction.Walkway))
            {
                var r = rng.Fork(0x6700UL + (ulong)comp[0]);
                for (var k = 0; k < comp.Count; k++)
                {
                    var c = comp[k];
                    int x = c % w, z = c / w;
                    var ctr = SiteLanes.Center(x, z);
                    if ((x + z) % 2 == 0)
                    {
                        // the path edge: a side towards open ground first, then any side that is not walkway
                        int best = -1;
                        for (var pass = 0; pass < 2 && best < 0; pass++)
                            for (var s = 0; s < 4 && best < 0; s++)
                            {
                                int nx = x + LayoutGrid.Dx[s], nz = z + LayoutGrid.Dz[s];
                                var nf = layout.InBounds(nx, nz) ? layout[nx, nz] : CellFunction.Empty;
                                if (nf == CellFunction.Walkway || (nz < 0)) continue; // not the street side
                                if (pass == 0 && (nf == CellFunction.Building || nf == CellFunction.Road || !layout.InBounds(nx, nz))) continue;
                                best = s;
                            }
                        var d = best >= 0 ? SiteLanes.Direction(best) : Vec3.Zero;
                        pl.TryAdd(PropKind.StreetLamp, ctr.X + d.X * 3.2f, ctr.Z + d.Z * 3.2f, best >= 0 ? YawTowards(best) : 0f, 1, r);
                    }
                    if (z == 0)
                        for (var b = 0; b < 2; b++)
                            pl.TryAdd(PropKind.Bollard, x * LotLayout.CellSize + 2f + 4f * b, 0.6f, 0f, 2, r);
                }
                {
                    var c = comp[0];
                    var ctr = SiteLanes.Center(c % w, c / w);
                    pl.TryAdd(PropKind.TrashBin, ctr.X + 3.0f, ctr.Z + 1.5f, 0f, 2, r);
                }
            }

            for (var i = 0; i < layout.Width * layout.Depth; i++)
            {
                int x = i % w, z = i / w;
                if (layout[x, z] != CellFunction.Parking) continue;
                var r = rng.Fork(0x6900UL + (ulong)i);
                var ctr = SiteLanes.Center(x, z);
                var f = i < site.ParkingFacing.Count ? site.ParkingFacing[i] : (sbyte)-1;
                var want = r.Chance(f >= 0 ? 0.45f : 0.3f);
                float yaw = r.Range(0f, 360f), age = Age(r);
                if (!want) continue;
                float px = ctr.X, pz = ctr.Z;
                if (f >= 0)
                {
                    var into = -SiteLanes.Direction(f);
                    px += into.X * 2.8f; pz += into.Z * 2.8f; // the 2.5 m strip behind the bays
                }
                if (!pl.TryAdd(PropKind.TreeDeciduous, px, pz, yaw, 2, r, age))
                    pl.TryAdd(PropKind.Shrub, px, pz, yaw, 2, r);
            }
            return pl.Placed;
        }

        // ================================================================ roofs

        private static bool FlatRoof(MassVolume v)
            => (v.Roof == RoofIds.Flat || v.Roof == RoofIds.Parapet || v.Roof == RoofIds.Terrace)
               && v.Floors >= 1 && v.Role != VolumeRole.Crown && v.Role != VolumeRole.Canopy && v.Height > Eps;

        /// <summary>Exposed parts of a volume's roof (minus whatever stands on it).</summary>
        public static List<RectXZ> ExposedRoof(BuildingMassing m, MassVolume v)
        {
            var holes = new List<RectXZ>();
            foreach (var w in m.Volumes)
                if (!ReferenceEquals(w, v) && System.Math.Abs(w.BaseY - v.TopY) < Eps && RectOps.Overlaps(w.Footprint, v.Footprint)) holes.Add(w.Footprint);
            return RectOps.Subtract(v.Footprint, holes);
        }

        private static ulong Key(MassVolume v)
        {
            unchecked
            {
                var h = (ulong)(long)System.Math.Round(v.Footprint.MinX * 10f);
                h = h * 1000003UL + (ulong)(long)System.Math.Round(v.Footprint.MinZ * 10f);
                h = h * 1000003UL + (ulong)(long)System.Math.Round(v.Footprint.MaxX * 10f);
                h = h * 1000003UL + (ulong)(long)System.Math.Round(v.Footprint.MaxZ * 10f);
                h = h * 1000003UL + (ulong)(long)System.Math.Round(v.TopY * 10f);
                return h;
            }
        }

        private static ulong KeyXZ(MassVolume v)
        {
            unchecked
            {
                var h = (ulong)(long)System.Math.Round(v.Footprint.MinX * 10f);
                h = h * 1000003UL + (ulong)(long)System.Math.Round(v.Footprint.MinZ * 10f);
                h = h * 1000003UL + (ulong)(long)System.Math.Round(v.Footprint.MaxX * 10f);
                return h * 1000003UL + (ulong)(long)System.Math.Round(v.Footprint.MaxZ * 10f);
            }
        }

        private static bool TryAddRoof(List<PropPlacement> list, int cap, PropKind k, RectXZ piece, float margin, float y, DeterministicRandom r, int attempts = 8)
        {
            if (list.Count >= cap) return false;
            var rad = PropKinds.Radius(k);
            float m = margin + rad;
            if (piece.Width < 2f * m + 0.1f || piece.Depth < 2f * m + 0.1f) { for (var a = 0; a < attempts; a++) { r.NextFloat(); r.NextFloat(); } return false; }
            var placedOk = false;
            float yaw = 90f * r.Range(0, 4);
            var variant = (byte)r.Range(0, 256);
            for (var a = 0; a < attempts; a++)
            {
                float x = piece.MinX + m + r.NextFloat() * (piece.Width - 2f * m);
                float z = piece.MinZ + m + r.NextFloat() * (piece.Depth - 2f * m);
                if (placedOk) continue; // keep the draw count fixed
                var clash = false;
                foreach (var p in list)
                {
                    if (p.Anchor != PropAnchor.Roof || System.Math.Abs(p.Position.Y - y) > 0.5f) continue;
                    float dx = p.Position.X - x, dz = p.Position.Z - z, sep = rad + p.Radius + 0.3f;
                    if (dx * dx + dz * dz < sep * sep) { clash = true; break; }
                }
                if (clash) continue;
                list.Add(new PropPlacement(k, PropAnchor.Roof, new Vec3(x, y, z), yaw, 1, variant));
                placedOk = true;
            }
            return placedOk;
        }

        private static List<PropPlacement> PlanRoof(BuildingConfig cfg, BuildingMassing m, DeterministicRandom root, PropOptions o)
        {
            var list = new List<PropPlacement>();
            var cap = o.MaxRoofPerLevel;
            var roofRng = root.Fork(2);
            var once = root.Fork(4); // level-independent decisions
            var wantAntenna = once.Chance(0.6f);
            var wantTank = once.Chance(0.5f);

            MassVolume? top = null;
            foreach (var v in m.Volumes) if (FlatRoof(v) && (top == null || v.TopY > top.TopY + Eps)) top = v;

            // Building-wide pieces first (antenna, tank) on the top roof, then per-volume plant.
            if (top != null && top.Roof != RoofIds.Terrace)
            {
                var r = roofRng.Fork(0xA000UL + Key(top));
                var pieces = ExposedRoof(m, top);
                RectXZ? biggest = null;
                foreach (var p in pieces) if (biggest == null || p.Area > biggest.Value.Area) biggest = p;
                var margin = top.Roof == RoofIds.Parapet ? 0.6f : 0.9f;
                if (biggest != null)
                {
                    if (wantAntenna && m.TotalHeight >= 9f) TryAddRoof(list, cap, PropKind.RoofAntenna, biggest.Value, margin, top.TopY, r);
                    if (wantTank && cfg.Zone != ZoneKind.Industrial && top.Floors + FloorsBelow(m, top) >= 5)
                        TryAddRoof(list, cap, PropKind.RoofWaterTank, biggest.Value, margin, top.TopY, r);
                }
            }

            foreach (var v in m.Volumes)
            {
                if (!FlatRoof(v)) continue;
                var r = roofRng.Fork(Key(v));
                var pieces = ExposedRoof(m, v);
                if (v.Roof == RoofIds.Terrace)
                {
                    foreach (var p in pieces)
                    {
                        if (p.Width < 4f || p.Depth < 4f) continue;
                        TryAddRoof(list, cap, PropKind.Planter, p, 0.4f, v.TopY, r);
                        TryAddRoof(list, cap, PropKind.Planter, p, 0.4f, v.TopY, r);
                        TryAddRoof(list, cap, PropKind.Bench, p, 0.6f, v.TopY, r);
                    }
                    continue;
                }
                var margin = v.Roof == RoofIds.Parapet ? 0.6f : 0.9f;
                foreach (var p in pieces)
                {
                    var area = p.Area;
                    if (area < 16f) continue;
                    var nAc = System.Math.Min(3, (area >= 24f ? 1 : 0) + (int)(area / 90f));
                    var nVent = area >= 40f ? 1 + (area >= 150f ? 1 : 0) : 0;
                    for (var a = 0; a < nAc; a++) TryAddRoof(list, cap, PropKind.RoofAC, p, margin, v.TopY, r);
                    for (var a = 0; a < nVent; a++) TryAddRoof(list, cap, PropKind.RoofVent, p, margin, v.TopY, r);
                }
            }
            return list;
        }

        private static int FloorsBelow(BuildingMassing m, MassVolume v)
        {
            var n = 0;
            var cx = (v.Footprint.MinX + v.Footprint.MaxX) * 0.5f; var cz = (v.Footprint.MinZ + v.Footprint.MaxZ) * 0.5f;
            foreach (var w in m.Volumes)
                if (!ReferenceEquals(w, v) && w.TopY <= v.BaseY + Eps && w.Role != VolumeRole.Canopy && RectOps.ContainsPoint(w.Footprint, cx, cz, Eps)) n += w.Floors;
            return n;
        }

        // ================================================================ facades

        private static bool InsideOtherGroundVolume(BuildingMassing m, MassVolume self, Vec3 p)
        {
            foreach (var w in m.Volumes)
                if (!ReferenceEquals(w, self) && w.BaseY < 1.0f && w.Height > Eps && RectOps.ContainsPoint(w.Footprint, p.X, p.Z, -Eps)) return true;
            return false;
        }

        private static List<PropPlacement> PlanFacade(BuildingConfig cfg, BuildingMassing m, DeterministicRandom root, PropOptions o)
        {
            var list = new List<PropPlacement>();
            var atlas = o.Atlas ?? new StandardAtlasLayout(256);
            var cap = o.MaxFacadePerLevel;
            foreach (var v in m.Volumes)
            {
                if (v.BaseY >= Eps || v.Floors < 1 || v.Role == VolumeRole.Canopy || v.Role == VolumeRole.Crown || v.Height <= Eps) continue;
                var spec = FacadeSpec.Parse(v.Facade);
                if (spec.Kind == FacadeKind.Plain || spec.Kind == FacadeKind.Mechanical) continue;
                var face = WallFace.Of(v.Footprint, FaceSide.Front);
                var L = face.Length;
                if (L < 3f) continue;
                var r = root.Fork(KeyXZ(v)); // footprint only: the ground storey is the same at every level
                var n = MeshBuilder.TileCount(L, atlas.TileWorldSize(spec.StoreyKind(true)).X);
                var bw = L / n;
                var ent = n / 2;
                var uC = (ent + 0.5f) * bw;
                var gh = MassingMesher.GroundStoreyHeight(v);
                var useAwnings = r.Chance(0.65f);
                var signEnd = r.Range(0, 2);
                // The door must be visible: open ground (or the street) right in front of it.
                if (InsideOtherGroundVolume(m, v, face.Point(uC, 0f, 0.8f))) continue;

                if (bw >= 2.4f && gh >= 2.8f)
                    for (var s = -1; s <= 1; s += 2)
                    {
                        if (list.Count >= cap) break;
                        var p = face.Point(uC + s * (bw * 0.5f - 0.35f), System.Math.Min(2.5f, gh - 0.6f), 0.12f);
                        list.Add(new PropPlacement(PropKind.EntranceLamp, PropAnchor.Facade, p, 180f, 1, (byte)r.Range(0, 256)));
                    }

                if (spec.Kind != FacadeKind.Shop) continue;
                if (useAwnings)
                {
                    var added = 0;
                    var variant = (byte)r.Range(0, 256); // one awning model per shop front
                    for (var i = 0; i < n && added < 4; i++)
                    {
                        if (i == ent || list.Count >= cap) continue;
                        var u = (i + 0.5f) * bw;
                        if (InsideOtherGroundVolume(m, v, face.Point(u, 0f, 0.8f))) continue;
                        list.Add(new PropPlacement(PropKind.Awning, PropAnchor.Facade, face.Point(u, System.Math.Max(2.6f, gh - 0.7f), 0.15f), 180f, added < 2 ? 1 : 2, variant));
                        added++;
                    }
                }
                if (n >= 2 && list.Count < cap)
                {
                    var i = signEnd == 0 ? 0 : n - 1;
                    if (i != ent)
                    {
                        var u = signEnd == 0 ? 0.6f : L - 0.6f;
                        if (!InsideOtherGroundVolume(m, v, face.Point(u, 0f, 0.8f)))
                            list.Add(new PropPlacement(PropKind.ShopSign, PropAnchor.Facade, face.Point(u, System.Math.Max(2.4f, gh - 1.2f), 0.12f), 180f, 1, (byte)r.Range(0, 256)));
                    }
                }
            }
            return list;
        }
    }
}
