using System.Collections.Generic;
using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Geometry;
using Architecte.Core.Layout;
using Architecte.Core.Massing;
using Architecte.Core.Math;

namespace Architecte.Core.Styles
{
    /// <summary>Default style, close to the look of CS2's own growables: a calm contemporary European /
    /// North-American mix. Plain extruded blocks on the Building cells, regular punched windows with
    /// balconies (WallWindowedAlt) in a per-building pattern, modest cornices, parapets and rooftop plant on
    /// medium/high density, pitched gable or hip roofs on low-density houses (detached, with side gaps).</summary>
    public sealed class VanillaStyle : StyleBase
    {
        public const string StyleId = "vanilla";
        public override string Id => StyleId;
        public override string DisplayName => "Vanilla";
        public override string Description => "Calm contemporary blocks like the game's own growables: punched windows, balconies, flat roofs with parapets, pitched roofs on low density.";

        protected override MesherOptions MeshOptions => new MesherOptions { CorniceHeight = 0.45f, CorniceOutset = 0.15f };

        public override BuildingMassing BuildMassing(BuildingConfig config, LotLayout layout, LevelEnvelope envelope, DeterministicRandom rng)
        {
            var b = rng.Fork(1);           // level-independent base decisions, fixed draw order
            var frac = rng.Fork(2).NextFloat();
            var low = config.Density == Density.Low;
            var lowHouse = low && (config.Zone == ZoneKind.Residential);

            var sideGap = b.Range(0.8f, 1.6f);
            var frontYard = b.Range(0.0f, 1.5f);
            var resFloorH = b.Range(3.0f, 3.2f);
            var pattern = PickPattern(b, FacadePattern.Windowed, FacadePattern.AltColumns2, FacadePattern.AltColumns3, FacadePattern.AltEnds, FacadePattern.AltFloors);
            var boxes = DrawBoxFractions(b);

            var rects = lowHouse
                ? Footprints(layout, LotEdgeInset + frontYard, LotEdgeInset, sideGap)
                : Footprints(layout, LotEdgeInset, LotEdgeInset, 0f);
            var deltas = new int[rects.Count];
            var roofPick = new float[rects.Count];
            for (var i = 0; i < rects.Count; i++)
            {
                deltas[i] = i > 0 && b.Chance(0.35f) ? -1 : 0;
                roofPick[i] = b.NextFloat();
            }

            var zp = ZoneProfile.For(config.Zone, resFloorH);
            var floors = ChooseFloors(envelope, frac);
            if (config.Zone == ZoneKind.Industrial && floors > 3) floors = 3;

            var m = new BuildingMassing();
            MassVolume? mainTop = null;
            // v3 houses: long house rows (terraces, courts of terraces) are drawn as separate homes, each with its own
            // roof; older generator versions keep one roof per footprint rectangle (unchanged geometry).
            var units = lowHouse && config.GeneratorVersion >= AutoLayoutGenerator.PlotGrowthVersion
                && BlockArchetypes.For(config.Width, config.Depth, config.Zone, config.Density) == BlockArchetypes.Kind.Houses
                ? HouseUnits(rects, layout.Bounds, rng.Fork(7))
                : null;
            if (units != null)
            {
                for (var k = 0; k < units.Count; k++)
                {
                    var u = units[k];
                    // one eaves height for the whole group of houses: gable ends then never stand inside a taller
                    // neighbour (the per-rectangle storey step of the single-roof path is not used here)
                    var f = System.Math.Max(1, floors);
                    var facade = new FacadeSpec(zp.Facade, FacadePattern.Windowed, false, true);
                    var top = AddGroundBlock(m, u.Rect, f, zp, VolumeRole.Base, facade, u.Roof ?? HouseRoof(u.Rect, roofPick[u.Parent]));
                    if (k == 0) mainTop = top;
                }
                return m;
            }
            for (var i = 0; i < rects.Count; i++)
            {
                var r = rects[i];
                var f = System.Math.Max(1, floors + deltas[i]);
                string roof;
                if (lowHouse) roof = HouseRoof(r, roofPick[i]);
                else roof = config.Zone == ZoneKind.Industrial ? RoofIds.Flat : RoofIds.Parapet;
                var facade = new FacadeSpec(zp.Facade, lowHouse ? FacadePattern.Windowed : pattern, false, lowHouse);
                var top = AddGroundBlock(m, r, f, zp, VolumeRole.Base, facade, roof);
                if (i == 0) mainTop = top;
            }
            if (!low && mainTop != null) AddRoofBoxes(m, mainTop, boxes);
            return m;
        }

        private static string HouseRoof(RectXZ r, float pick)
        {
            var small = r.Width <= 14f && r.Depth <= 14f;
            return small && pick < 0.4f ? RoofIds.Hip : (r.Width >= r.Depth ? RoofIds.GableX : RoofIds.GableZ);
        }

        private readonly struct HouseUnit
        {
            public readonly RectXZ Rect;
            public readonly int Parent;
            public readonly string? Roof; // null: the parent's house roof
            public HouseUnit(RectXZ rect, int parent, string? roof) { Rect = rect; Parent = parent; Roof = roof; }
        }

        /// <summary>Minimum length (m) of a footprint rectangle that is drawn as a row of houses.</summary>
        public const float HouseRowMinLength = 30f;

        /// <summary>Splits long, narrow footprint rectangles (house rows) into house units of 7.5..11 m: every unit
        /// gets its own gable facing the street side of its row (or one shared ridge with a step per pair), and pairs
        /// alternate a small set-back, so a terrace or a court of terraces reads as several homes. Short rectangles stay
        /// one unit with the usual house roof. Draws only from its own rng (the style's base draws are untouched).</summary>
        private static List<HouseUnit> HouseUnits(List<RectXZ> rects, RectXZ lot, DeterministicRandom r)
        {
            var unitW = r.Range(7.5f, 11f);
            var pair = r.Chance(0.5f) ? 2 : 1;           // semi-detached pairs or a plain terrace
            var gableFront = r.Chance(0.6f);             // a gable per house facing the street side, else a ridge per pair
            var step = r.Range(0.5f, 1.2f);              // set-back of every other pair
            var list = new List<HouseUnit>();
            for (var i = 0; i < rects.Count; i++)
            {
                var rc = rects[i];
                var alongX = rc.Width >= rc.Depth;
                float len = alongX ? rc.Width : rc.Depth, thick = alongX ? rc.Depth : rc.Width;
                // the side the row faces: the street for rows along x, the lot's middle for rows along z; it must be free
                // (the set-backs are cut from it), else the rectangle is part of a bigger house and stays whole
                var faceMin = alongX || (rc.MinX + rc.MaxX) * 0.5f > (lot.MinX + lot.MaxX) * 0.5f;
                var faceSide = alongX ? FaceSide.Front : faceMin ? FaceSide.Left : FaceSide.Right;
                // a row, or a stepped pair of a row (touching the next pair on a short side): semi-detached halves
                var row = len >= HouseRowMinLength && len >= 1.7f * thick;
                var shortA = alongX ? FaceSide.Left : FaceSide.Front;
                var shortB = alongX ? FaceSide.Right : FaceSide.Back;
                var pairOfRow = len >= 14f && len < HouseRowMinLength && thick <= 25f && (HasNeighbour(rects, i, shortA) || HasNeighbour(rects, i, shortB));
                if (!(row || pairOfRow) || HasNeighbour(rects, i, faceSide))
                {
                    list.Add(new HouseUnit(rc, i, null));
                    continue;
                }
                var n = System.Math.Max(2, (int)(len / unitW + 0.5f));
                var uw = len / n;
                for (var j = 0; j < n; j++)
                {
                    var odd = (j / pair) % 2 == 1;
                    var inset = odd ? step : 0f;
                    RectXZ u;
                    if (alongX)
                        u = new RectXZ(rc.MinX + j * uw, rc.MinZ + inset, rc.MinX + (j + 1) * uw, rc.MaxZ);
                    else
                        u = faceMin
                            ? new RectXZ(rc.MinX + inset, rc.MinZ + j * uw, rc.MaxX, rc.MinZ + (j + 1) * uw)
                            : new RectXZ(rc.MinX, rc.MinZ + j * uw, rc.MaxX - inset, rc.MinZ + (j + 1) * uw);
                    string roof = gableFront
                        ? (alongX ? RoofIds.GableZ : RoofIds.GableX)
                        : (alongX ? RoofIds.GableX : RoofIds.GableZ);
                    list.Add(new HouseUnit(u, i, roof));
                }
            }
            return list;
        }
    }
}
