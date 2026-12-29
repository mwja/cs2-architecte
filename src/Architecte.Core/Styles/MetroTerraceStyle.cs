using System.Collections.Generic;
using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Geometry;
using Architecte.Core.Layout;
using Architecte.Core.Massing;
using Architecte.Core.Math;

namespace Architecte.Core.Styles
{
    /// <summary>Stepped "wedding-cake" massing: tiers of a few floors that step back from the street (and a
    /// little from the back and open sides) as they rise. Each setback roof is a paved terrace with a railing;
    /// every tier gets its own window pattern; a corner bay rises one storey above the first setback at the
    /// street corner (corner emphasis) and the ground-floor shopfronts wrap around the corner.</summary>
    public sealed class MetroTerraceStyle : StyleBase
    {
        public const string StyleId = "metro-terrace";
        public override string Id => StyleId;
        public override string DisplayName => "Metro Terrace";
        public override string Description => "Terraced setbacks rising from the street, paved roof terraces, a different window rhythm per tier and an emphasised corner bay.";

        protected override MesherOptions MeshOptions => new MesherOptions { CorniceHeight = 0.35f, CorniceOutset = 0.1f };

        public override bool SupportsMassingToggle => true;

        private static readonly FacadePattern[] TierPatterns =
            { FacadePattern.AltColumns2, FacadePattern.AltFloors, FacadePattern.AltColumns3, FacadePattern.AltEnds };

        public override BuildingMassing BuildMassing(BuildingConfig config, LotLayout layout, LevelEnvelope envelope, DeterministicRandom rng)
        {
            var b = rng.Fork(1);
            var frac = rng.Fork(2).NextFloat();
            var tierFloors = config.Density == Density.High ? b.Range(3, 6) : b.Range(2, 4);
            var stepFront = b.Range(3.0f, 4.5f);
            var stepBack = b.Range(0.0f, 2.0f);
            var stepSide = b.Range(1.5f, 3.0f);
            var patternOffset = b.Range(0, TierPatterns.Length);
            var cornerLeftRoll = b.Chance(0.5f);
            var boxes = DrawBoxFractions(b);
            // Vertical massing: one tier, no setbacks (the RNG draws above still happen so other choices stay put).
            if (IsVertical(config)) tierFloors = int.MaxValue;

            var lot = layout.Bounds;
            var rects = Footprints(layout, LotEdgeInset, LotEdgeInset, 0f);
            var zp = ZoneProfile.For(config.Zone, 3.1f);
            var floors = ChooseFloors(envelope, frac);
            if (config.Zone == ZoneKind.Industrial && floors > 3) floors = 3;
            // Upper tiers step back further with lower coverage (the base footprint never changes).
            var cov = envelope.Coverage <= 0f ? 1f : System.Math.Min(1f, envelope.Coverage);
            var stepScale = 1f + (1f - cov) * 0.5f;

            var m = new BuildingMassing();
            MassVolume? mainTop = null;
            for (var i = 0; i < rects.Count; i++)
            {
                var r = rects[i];
                // Shallow blocks get smaller steps so about four setbacks fit before the 6 m minimum depth.
                var depthBudget = System.Math.Max(0f, (r.Depth - 7f) / 4f);
                var front = System.Math.Max(1.5f, System.Math.Min(stepFront, depthBudget * 0.75f));
                var back = System.Math.Min(stepBack, depthBudget * 0.25f);
                float ef = HasNeighbour(rects, i, FaceSide.Front) ? 0f : front * stepScale;
                float eb = HasNeighbour(rects, i, FaceSide.Back) ? 0f : back * stepScale;
                float el = HasNeighbour(rects, i, FaceSide.Left) || r.MinX <= lot.MinX + 1e-3f ? 0f : stepSide * stepScale;
                float er = HasNeighbour(rects, i, FaceSide.Right) || r.MaxX >= lot.MaxX - 1e-3f ? 0f : stepSide * stepScale;

                var tiers = new List<MassVolume>();
                var tierFps = new List<RectXZ>();
                var tierCounts = new List<int>();
                var fp = r;
                var baseY = 0f;
                var remaining = floors;
                var k = 0;
                while (remaining > 0)
                {
                    var n = System.Math.Min(tierFloors, remaining);
                    var hasNext = remaining - n > 0;
                    if (k > 0)
                    {
                        var next = RectOps.Inset(r, k * el, k * ef, k * er, k * eb);
                        if (next.Width >= 6f && next.Depth >= 6f) fp = next;
                    }
                    var roof = hasNext ? RoofIds.Terrace : RoofIds.Parapet;
                    MassVolume top;
                    if (k == 0)
                    {
                        var facade = new FacadeSpec(zp.Facade, TierPatterns[patternOffset], wrap: i == 0);
                        top = AddGroundBlock(m, fp, n, zp, VolumeRole.Base, facade, roof);
                    }
                    else
                    {
                        var kind = config.Zone == ZoneKind.Office ? (hasNext ? FacadeKind.Office : FacadeKind.Curtain)
                            : config.Zone == ZoneKind.Industrial ? FacadeKind.Industrial : FacadeKind.Residential;
                        var facade = new FacadeSpec(kind, TierPatterns[(patternOffset + k) % TierPatterns.Length]);
                        top = Volume(fp, baseY, n, zp.FloorHeight, zp.FloorHeight, VolumeRole.Setback, zp.Use, facade.ToId(), roof);
                        m.Volumes.Add(top);
                    }
                    tiers.Add(top); tierFps.Add(fp); tierCounts.Add(n);
                    baseY = top.TopY;
                    remaining -= n;
                    k++;
                }
                if (i == 0) mainTop = tiers[tiers.Count - 1];

                // Corner emphasis: a bay in front of the first setback rising one storey above it.
                if (i == 0 && tiers.Count >= 2 && r.Width >= 16f && tierFps[1].MinZ - tierFps[0].MinZ >= 1.5f)
                {
                    var leftOpen = r.MinX > lot.MinX + 1e-3f;
                    var rightOpen = r.MaxX < lot.MaxX - 1e-3f;
                    var left = leftOpen != rightOpen ? leftOpen : cornerLeftRoll;
                    var c = System.Math.Min(6f, r.Width / 3f);
                    var x0 = left ? r.MinX : r.MaxX - c;
                    var cfp = new RectXZ(x0, tierFps[0].MinZ, x0 + c, tierFps[1].MinZ);
                    var kind = config.Zone == ZoneKind.Office || config.Zone == ZoneKind.Commercial ? FacadeKind.Curtain : FacadeKind.Residential;
                    // A pinned floor range is a ceiling: the bay then stays level with the top tier instead of topping it.
                    var cornerFloors = envelope.FloorsPinned && tiers.Count == 2 ? tierCounts[1] : tierCounts[1] + 1;
                    var corner = Volume(cfp, tiers[0].TopY, cornerFloors, zp.FloorHeight, zp.FloorHeight, VolumeRole.Setback, zp.Use,
                        new FacadeSpec(kind, FacadePattern.AltAll).ToId(), RoofIds.Parapet);
                    m.Volumes.Add(corner);
                }
            }
            if (mainTop != null) AddRoofBoxes(m, mainTop, boxes);
            return m;
        }
    }
}
