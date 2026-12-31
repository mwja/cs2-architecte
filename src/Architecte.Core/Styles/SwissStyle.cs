using System.Collections.Generic;
using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Geometry;
using Architecte.Core.Layout;
using Architecte.Core.Massing;
using Architecte.Core.Math;

namespace Architecte.Core.Styles
{
    /// <summary>Styles study: Swiss Mehrfamilienhaus. Rendered blocks with a front garden strip and side
    /// gaps, one eaves height for all wings, a single pitched roof over the whole footprint (hips or gables, via
    /// <see cref="PitchedRoofs"/>) or a flat roof with a recessed attic storey (Attikageschoss).</summary>
    public sealed class SwissStyle : StyleBase
    {
        public const string StyleId = "swiss";
        public override string Id => StyleId;
        public override string DisplayName => "Swiss";
        public override string Description => "Swiss apartment blocks: render, shutters, balconies, hipped / gabled roofs or an attic storey.";

        /// <summary>Style option forcing the roof: "hip", "gable", "attika" (else drawn per design).</summary>
        public const string RoofOptionKey = "roof";

        protected override MesherOptions MeshOptions => new MesherOptions
        {
            CorniceHeight = 0.3f, CorniceOutset = 0.1f,
            Pitched = new PitchedRoofs.Options { Slope = 0.62f, MaxRise = 5.0f, Overhang = 0.9f },
        };

        public override BuildingMassing BuildMassing(BuildingConfig config, LotLayout layout, LevelEnvelope envelope, DeterministicRandom rng)
        {
            var b = rng.Fork(1);
            var frac = rng.Fork(2).NextFloat();
            var front = b.Range(1.5f, 3.0f);
            var side = b.Range(1.0f, 2.0f);
            var floorH = b.Range(2.9f, 3.05f);
            var roofRoll = b.NextFloat();
            var pattern = PickPattern(b, FacadePattern.AltColumns2, FacadePattern.AltColumns3, FacadePattern.AltEnds, FacadePattern.AltAll);
            string roof = roofRoll < 0.45f ? "hip" : roofRoll < 0.75f ? "gable" : "attika";
            if (config.StyleOptions != null && config.StyleOptions.TryGetValue(RoofOptionKey, out var forced)) roof = forced;

            var rects = Footprints(layout, LotEdgeInset + front, LotEdgeInset + 1.0f, side);
            var zp = ZoneProfile.For(config.Zone, floorH);
            var floors = HaussmannStyle.CapFloors(config, ChooseFloors(envelope, frac), 6);
            if (!FloorRange.IsPinned(config)) floors = System.Math.Max(2, floors);
            var m = new BuildingMassing();
            var facade = new FacadeSpec(zp.Facade == FacadeKind.Residential ? FacadeKind.Residential : zp.Facade, pattern);
            var attika = roof == "attika" && floors >= 3;
            var roofId = roof == "gable" ? RoofIds.GableUnion : roof == "hip" ? RoofIds.HipUnion : RoofIds.Parapet;
            foreach (var r in rects)
            {
                // recessed top storey (Attikageschoss): 2 m back from the long faces; a wing too small for one keeps
                // all its floors under a parapet roof
                var alongX = r.Width >= r.Depth;
                var a = alongX ? new RectXZ(r.MinX + 0.8f, r.MinZ + 2.2f, r.MaxX - 0.8f, r.MaxZ - 1.6f)
                               : new RectXZ(r.MinX + 2.2f, r.MinZ + 0.8f, r.MaxX - 1.6f, r.MaxZ - 0.8f);
                var hasAttika = attika && a.Width >= 4f && a.Depth >= 4f;
                var t = AddGroundBlock(m, r, hasAttika ? floors - 1 : floors, zp, VolumeRole.Base, facade, hasAttika ? RoofIds.Terrace : roofId);
                if (hasAttika)
                    m.Volumes.Add(Volume(a, t.TopY, 1, zp.FloorHeight, zp.FloorHeight, VolumeRole.Setback, zp.Use,
                        new FacadeSpec(FacadeKind.Residential, FacadePattern.AltAll).ToId(), RoofIds.Flat));
            }
            return m;
        }
    }
}
