using System.Collections.Generic;
using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Geometry;
using Architecte.Core.Layout;
using Architecte.Core.Massing;
using Architecte.Core.Math;

namespace Architecte.Core.Styles
{
    /// <summary>Parisian Haussmann block (styles study): limestone ashlar over a rusticated base with shops, tall French
    /// windows with wrought-iron guard rails, continuous wrought-iron balconies on the 2nd floor and on the top floor
    /// (5th when there are six or more storeys), a stone cornice, and a zinc mansard with dormers and chimney stacks on
    /// the party walls. The whole footprint rises (no setbacks); walls stand on the lot sides like a Paris street row.</summary>
    public sealed class HaussmannStyle : StyleBase
    {
        // (blank party walls on the lot sides: the mansard ends in party gables there, like a Paris street row)
        public const string StyleId = "haussmann";
        public override string Id => StyleId;
        public override bool UsesPartyWalls => true;
        public override string DisplayName => "Haussmann (Paris)";
        public override string Description => "Paris stone blocks: limestone, wrought-iron balconies on the 2nd and 5th floors, zinc mansard roofs with dormers.";

        public const float GroundStorey = 4.4f, UpperStorey = 3.2f;
        /// <summary>Paris height limit: ground + five floors + the mansard (higher only with the design's own floor range).</summary>
        public const int MaxFloors = 7;

        /// <summary>Historic height limit: when the zone's default floors (L1 minimum .. L5 maximum) go past
        /// <paramref name="max"/>, they are compressed linearly into [min(L1 min, max(3, max - 3)), max], so the block still grows
        /// between levels (high density: about 4 / 5 / 7). A design's own floor range is used as it is.</summary>
        internal static int CapFloors(BuildingConfig config, int floors, int max)
        {
            if (FloorRange.IsPinned(config)) return floors;
            int lo = LevelProgression.GetEnvelope(config.Zone, config.Density, 1).MinFloors;
            int hi = LevelProgression.GetEnvelope(config.Zone, config.Density, 5).MaxFloors;
            if (hi <= max) return floors;
            int lo2 = System.Math.Min(lo, System.Math.Max(3, max - 3));
            var t = (float)(floors - lo) / System.Math.Max(1, hi - lo);
            var f = lo2 + (int)System.Math.Floor(t * (max - lo2) + 0.5f);
            return System.Math.Max(1, System.Math.Min(max, f));
        }

        private static readonly VanillaStyle VanillaMassing = new VanillaStyle();

        protected override MesherOptions MeshOptions => new MesherOptions
        {
            CorniceHeight = 0.62f, CorniceOutset = 0.34f,
            SlabBandHeight = 0.32f, SlabBandOutset = 0.12f,
            Pitched = new PitchedRoofs.Options
            {
                Slope = 2.75f, MaxRise = 3.1f, Overhang = 0f, GableOnLotSides = true,
                UpperSlope = 0.32f, UpperMaxRise = 1.4f, Dormers = true, Chimneys = true,
            },
        };

        public override BuildingMassing BuildMassing(BuildingConfig config, LotLayout layout, LevelEnvelope envelope, DeterministicRandom rng)
        {
            if (config.Zone == ZoneKind.Industrial) return VanillaMassing.BuildMassing(config, layout, envelope, rng);
            var frac = rng.Fork(2).NextFloat();
            var rects = HaussmannStyle.RowFootprints(config, layout);
            var floors = CapFloors(config, ChooseFloors(envelope, frac), MaxFloors);
            var m = new BuildingMassing();
            var (sl, sr) = DecoratedSides(config);
            foreach (var r in rects) AddRow(m, r, floors, config.Zone, RoofIds.HipUnion, BalconyStoreys(floors), FacadePattern.AltAll, streetLeft: sl, streetRight: sr);
            return m;
        }

        /// <summary>Street-row footprints: the building rects inset from the front and back lot edges, flush with the lot
        /// sides (party walls) except on decorated sides (<see cref="StyleBase.DecoratedSides"/>), which stand
        /// <see cref="StyleBase.DecoratedSideInset"/> in so the side gets the full facade (windows, balconies, cornice, a
        /// hipped roof side with dormers) inside the lot. Rects are never made narrower than 4 m.</summary>
        internal static List<RectXZ> RowFootprints(BuildingConfig config, LotLayout layout)
        {
            var rects = Footprints(layout, LotEdgeInset, LotEdgeInset, 0f);
            var (left, right) = DecoratedSides(config);
            if (!left && !right) return rects;
            var lot = layout.Bounds;
            for (var i = 0; i < rects.Count; i++)
            {
                var r = rects[i];
                float l = left && r.MinX <= lot.MinX + 1e-3f ? DecoratedSideInset : 0f;
                float rr = right && r.MaxX >= lot.MaxX - 1e-3f ? DecoratedSideInset : 0f;
                if (r.Width - l - rr < 4f) continue;
                rects[i] = RectOps.Inset(r, l, 0f, rr, 0f);
            }
            return rects;
        }

        /// <summary>Storeys (0 = ground) with the continuous balcony: the 2nd floor and the top floor once there are five
        /// or more storeys (the 5th on a six-storey block, the 4th on a five-storey one).</summary>
        public static HashSet<int> BalconyStoreys(int floors)
        {
            var s = new HashSet<int>();
            if (floors >= 2) s.Add(System.Math.Min(2, floors - 1));
            if (floors >= 5) s.Add(floors - 1);
            return s;
        }

        /// <summary>A stack of volumes on one footprint: a tall ground storey (shops for commercial, office and mixed use,
        /// else homes with the entrance), then runs of upper storeys, those in <paramref name="alt"/> drawn with
        /// <paramref name="altPattern"/> (all bays alternate = continuous balcony). The top volume carries the roof.</summary>
        internal static void AddRow(BuildingMassing m, RectXZ r, int floors, ZoneKind zone, string roof, HashSet<int> alt, FacadePattern altPattern,
            float groundH = GroundStorey, float upperH = UpperStorey, FacadePattern basePattern = FacadePattern.Windowed, bool blankParty = true,
            bool streetLeft = false, bool streetRight = false)
        {
            string Id(FacadeKind k, FacadePattern p) => new FacadeSpec(k, p, false, blankParty) { StreetLeft = streetLeft, StreetRight = streetRight }.ToId();
            floors = System.Math.Max(1, floors);
            var zp = ZoneProfile.For(zone, upperH);
            var shops = zone == ZoneKind.Commercial || zone == ZoneKind.MixedUse || zone == ZoneKind.Office;
            var groundUse = zone == ZoneKind.Office ? FloorUse.Office : shops ? FloorUse.Commercial : FloorUse.Residential;
            var ground = Volume(r, 0f, 1, groundH, groundH, VolumeRole.Base, groundUse,
                Id(shops ? FacadeKind.Shop : FacadeKind.Residential, FacadePattern.Windowed), floors == 1 ? roof : RoofIds.None);
            m.Volumes.Add(ground);
            var y = ground.TopY;
            var f = 1;
            while (f < floors)
            {
                var isAlt = alt.Contains(f);
                var n = 1;
                while (f + n < floors && alt.Contains(f + n) == isAlt) n++;
                var last = f + n >= floors;
                var v = Volume(r, y, n, upperH, upperH, VolumeRole.Base, zp.Use,
                    Id(FacadeKind.Residential, isAlt ? altPattern : basePattern), last ? roof : RoofIds.None);
                m.Volumes.Add(v);
                y = v.TopY;
                f += n;
            }
        }
    }

    /// <summary>German Gründerzeit Altbau (styles study): the Haussmann stack (tall shop or home ground storey, whole
    /// footprint rising on the lot sides) drawn in pastel render with stucco surrounds and hoods, iron balconies in a
    /// per-design pattern (corner bays, every third bay or the 2nd floor), a moulded cornice and a steep red tiled roof
    /// with dormers.</summary>
    public sealed class AltbauStyle : StyleBase
    {
        public const string StyleId = "altbau";
        public override string Id => StyleId;
        public override bool UsesPartyWalls => true;
        public override string DisplayName => "Altbau (German)";
        public override string Description => "Gründerzeit blocks: pastel render, stucco window surrounds, iron balconies, steep tiled roofs with dormers.";

        private static readonly VanillaStyle VanillaMassing = new VanillaStyle();

        protected override MesherOptions MeshOptions => new MesherOptions
        {
            CorniceHeight = 0.55f, CorniceOutset = 0.3f,
            Pitched = new PitchedRoofs.Options
            {
                Slope = 1.15f, MaxRise = 4.6f, Overhang = 0.25f, GableOnLotSides = true, Dormers = true, Chimneys = true,
            },
        };

        public override BuildingMassing BuildMassing(BuildingConfig config, LotLayout layout, LevelEnvelope envelope, DeterministicRandom rng)
        {
            if (config.Zone == ZoneKind.Industrial) return VanillaMassing.BuildMassing(config, layout, envelope, rng);
            var b = rng.Fork(1);
            var frac = rng.Fork(2).NextFloat();
            var pick = b.NextFloat();
            var rects = HaussmannStyle.RowFootprints(config, layout);
            var floors = HaussmannStyle.CapFloors(config, ChooseFloors(envelope, frac), 6);
            var m = new BuildingMassing();
            // balconies: corner bays on every upper floor, every third bay, or a continuous run on the 2nd floor only
            HashSet<int> alt; FacadePattern altPattern, basePattern;
            if (pick < 0.4f) { alt = new HashSet<int>(); altPattern = FacadePattern.Windowed; basePattern = FacadePattern.AltEnds; }
            else if (pick < 0.75f) { alt = new HashSet<int>(); altPattern = FacadePattern.Windowed; basePattern = FacadePattern.AltColumns3; }
            else { alt = new HashSet<int> { System.Math.Min(2, System.Math.Max(1, floors - 1)) }; altPattern = FacadePattern.AltColumns2; basePattern = FacadePattern.Windowed; }
            var (sl, sr) = DecoratedSides(config);
            foreach (var r in rects) HaussmannStyle.AddRow(m, r, floors, config.Zone, RoofIds.HipUnion, alt, altPattern, 4.2f, 3.4f, basePattern, streetLeft: sl, streetRight: sr);
            return m;
        }
    }

    /// <summary>London terrace (styles study): the same stack with a lower ground storey (white stucco shopfronts and
    /// doors), yellow stock brick above, white sashes, tall first-floor windows with iron balconettes (the alternate tile
    /// on the 1st floor), a cornice, and a slate roof with dormers and chimney stacks on the party walls.</summary>
    public sealed class GeorgianStyle : StyleBase
    {
        public const string StyleId = "georgian";
        public override string Id => StyleId;
        public override bool UsesPartyWalls => true;
        public override string DisplayName => "Georgian (London)";
        public override string Description => "London terraces: stock brick, white stucco ground floors, sash windows, iron balconettes, slate roofs and chimneys.";

        private static readonly VanillaStyle VanillaMassing = new VanillaStyle();

        protected override MesherOptions MeshOptions => new MesherOptions
        {
            CorniceHeight = 0.4f, CorniceOutset = 0.2f,
            Pitched = new PitchedRoofs.Options
            {
                Slope = 1.0f, MaxRise = 3.6f, Overhang = 0.15f, GableOnLotSides = true, Dormers = true, Chimneys = true,
            },
        };

        public override BuildingMassing BuildMassing(BuildingConfig config, LotLayout layout, LevelEnvelope envelope, DeterministicRandom rng)
        {
            if (config.Zone == ZoneKind.Industrial) return VanillaMassing.BuildMassing(config, layout, envelope, rng);
            var frac = rng.Fork(2).NextFloat();
            var rects = HaussmannStyle.RowFootprints(config, layout);
            var floors = HaussmannStyle.CapFloors(config, ChooseFloors(envelope, frac), 5);
            var m = new BuildingMassing();
            var alt = new HashSet<int>();
            if (floors >= 2) alt.Add(1);
            var (sl, sr) = DecoratedSides(config);
            foreach (var r in rects) HaussmannStyle.AddRow(m, r, floors, config.Zone, RoofIds.HipUnion, alt, FacadePattern.AltAll, 3.7f, 3.1f, streetLeft: sl, streetRight: sr);
            return m;
        }
    }
}
