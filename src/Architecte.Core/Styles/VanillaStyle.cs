using Architecte.Core.Config;
using Architecte.Core.Generation;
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
            for (var i = 0; i < rects.Count; i++)
            {
                var r = rects[i];
                var f = System.Math.Max(1, floors + deltas[i]);
                string roof;
                if (lowHouse)
                {
                    var small = r.Width <= 14f && r.Depth <= 14f;
                    roof = small && roofPick[i] < 0.4f ? RoofIds.Hip : (r.Width >= r.Depth ? RoofIds.GableX : RoofIds.GableZ);
                }
                else roof = config.Zone == ZoneKind.Industrial ? RoofIds.Flat : RoofIds.Parapet;
                var facade = new FacadeSpec(zp.Facade, lowHouse ? FacadePattern.Windowed : pattern, false, lowHouse);
                var top = AddGroundBlock(m, r, f, zp, VolumeRole.Base, facade, roof);
                if (i == 0) mainTop = top;
            }
            if (!low && mainTop != null) AddRoofBoxes(m, mainTop, boxes);
            return m;
        }
    }
}
