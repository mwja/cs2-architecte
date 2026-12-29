using System.Collections.Generic;
using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Geometry;
using Architecte.Core.Layout;
using Architecte.Core.Massing;
using Architecte.Core.Math;

namespace Architecte.Core.Styles
{
    /// <summary>Dense-downtown style (an original take on the feel of big-city podium-and-tower blocks):
    /// a lot-filling podium of 2-5 floors with a commercial base on the street front, and on top one or two
    /// slender towers set back from the street edge. Towers step in every N floors and end in a glazed crown
    /// with plant. Without <see cref="LevelEnvelope.AllowTower"/> only a short set-back stub may rise above
    /// the podium, so low levels read as "podium only" and later levels grow the towers in place.</summary>
    public sealed class MetroPodiumStyle : StyleBase
    {
        public const string StyleId = "metro-podium";
        public override string Id => StyleId;
        public override string DisplayName => "Metro Podium";
        public override string Description => "Downtown podium with a commercial street base and slender set-back towers with stepped tops and crowns.";

        protected override MesherOptions MeshOptions => new MesherOptions { CorniceHeight = 0.4f, CorniceOutset = 0.12f, ParapetHeight = 1.1f };

        /// <summary>Floors allowed above the podium when towers are not allowed.</summary>
        public const int StubFloorsWithoutTower = 3;

        public override bool SupportsMassingToggle => true;

        public override BuildingMassing BuildMassing(BuildingConfig config, LotLayout layout, LevelEnvelope envelope, DeterministicRandom rng)
        {
            var b = rng.Fork(1);
            var frac = rng.Fork(2).NextFloat();

            // ---- level-independent plan
            var podiumPref = b.Range(2, 6);                 // 2..5
            var twoTowerRoll = b.NextFloat();
            var towerWRoll = b.NextFloat();
            var towerDRoll = b.NextFloat();
            var towerXRoll = b.NextFloat();
            var towerZRoll = b.NextFloat();
            var setbackEvery = b.Range(7, 13);
            var resPattern = PickPattern(b, FacadePattern.AltFloors, FacadePattern.AltColumns2, FacadePattern.AltEnds);
            var podPattern = PickPattern(b, FacadePattern.Windowed, FacadePattern.AltColumns3, FacadePattern.AltColumns2);
            var crownRoll = b.NextFloat();
            var boxes = DrawBoxFractions(b);

            var rects = Footprints(layout, LotEdgeInset, LotEdgeInset, 0f);
            // Vertical massing: no towers, so the podium is the whole building and simply gains floors.
            var towers = IsVertical(config)
                ? new List<RectXZ>()
                : PlanTowers(rects.Count > 0 ? rects[0] : default, rects.Count > 0, twoTowerRoll, towerWRoll, towerDRoll, towerXRoll, towerZRoll);

            // ---- level
            var zp = ZoneProfile.For(config.Zone, 3.2f);
            var floors = ChooseFloors(envelope, frac);
            int podiumFloors, upperFloors;
            if (towers.Count == 0) { podiumFloors = floors; upperFloors = 0; }
            else
            {
                podiumFloors = System.Math.Min(floors, podiumPref);
                upperFloors = floors - podiumFloors;
                // A pinned floor range (the player's choice) is built as asked, even before towers are allowed.
                if (!envelope.AllowTower && !envelope.FloorsPinned && upperFloors > StubFloorsWithoutTower) upperFloors = StubFloorsWithoutTower;
            }
            if (config.Zone == ZoneKind.Industrial) { podiumFloors = System.Math.Min(podiumFloors, 3); upperFloors = 0; }

            var m = new BuildingMassing();
            var podiumRole = envelope.AllowPodium || upperFloors > 0 ? VolumeRole.Podium : VolumeRole.Base;
            var commercialBase = config.Zone != ZoneKind.Residential && config.Zone != ZoneKind.Industrial;
            var podZp = zp;
            if (config.Zone == ZoneKind.Commercial || config.Zone == ZoneKind.MixedUse)
                podZp = new ZoneProfile(zp.Use, ZoneProfile.ShopGroundHeight, zp.FloorHeight, zp.Facade, config.Zone == ZoneKind.MixedUse);
            MassVolume? mainTop = null;
            for (var i = 0; i < rects.Count; i++)
            {
                var facade = new FacadeSpec(commercialBase && !podZp.SplitShopGround ? (config.Zone == ZoneKind.Office ? FacadeKind.Office : FacadeKind.Shop) : zp.Facade,
                    podPattern, wrap: commercialBase && i == 0);
                var top = AddGroundBlock(m, rects[i], podiumFloors, podZp, podiumRole, facade, RoofIds.Parapet);
                if (i == 0) mainTop = top;
            }
            if (mainTop == null) return m;

            if (upperFloors <= 0 || towers.Count == 0)
            {
                AddRoofBoxes(m, mainTop, boxes);
                return m;
            }

            var tall = envelope.AllowTower;
            var towerUse = config.Zone == ZoneKind.Residential || config.Zone == ZoneKind.MixedUse ? FloorUse.Residential
                : config.Zone == ZoneKind.Office ? FloorUse.Office : FloorUse.Commercial;
            var towerFh = towerUse == FloorUse.Residential ? 3.2f : 3.6f;
            var towerFacade = towerUse == FloorUse.Residential
                ? new FacadeSpec(FacadeKind.Residential, resPattern, false, true).ToId()
                : new FacadeSpec(FacadeKind.Curtain, FacadePattern.Windowed, false, true).ToId();
            var t = 0;
            foreach (var tr in towers)
            {
                // Second tower is a bit shorter, a third (wide lots only) shorter still.
                var tf = t == 0 ? upperFloors : System.Math.Max(1, (int)(upperFloors * (t == 1 ? 0.75f : 0.6f)));
                var baseY = mainTop.TopY;
                var fp = tr;
                var remaining = tf;
                var seg = 0;
                MassVolume? last = null;
                while (remaining > 0)
                {
                    var n = tall ? System.Math.Min(remaining, setbackEvery) : remaining;
                    if (seg > 0)
                    {
                        var inset = fp.Inset(1.2f);
                        if (inset.Width >= 7f && inset.Depth >= 7f) fp = inset;
                    }
                    var v = Volume(fp, baseY, n, towerFh, towerFh, seg == 0 ? (tall ? VolumeRole.Tower : VolumeRole.Setback) : VolumeRole.Setback,
                        towerUse, towerFacade, RoofIds.Parapet);
                    m.Volumes.Add(v);
                    last = v;
                    baseY = v.TopY;
                    remaining -= n;
                    seg++;
                }
                if (last != null)
                {
                    if (tall && tf >= 6)
                    {
                        var crownFp = last.Footprint.Inset(last.Footprint.Width >= 12f && last.Footprint.Depth >= 12f ? 2.0f : 1.2f);
                        var ch = 4.0f + crownRoll * 3f;
                        var crown = new MassVolume
                        {
                            Footprint = crownFp, BaseY = last.TopY, TopY = last.TopY + ch, Floors = 0, FloorHeight = ch,
                            Role = VolumeRole.Crown, Use = FloorUse.Service,
                            Facade = new FacadeSpec(crownRoll < 0.5f ? FacadeKind.Curtain : FacadeKind.Mechanical).ToId(), Roof = RoofIds.Parapet,
                        };
                        m.Volumes.Add(crown);
                        AddRoofBoxes(m, crown, boxes, 1, 1.0f, 2.2f);
                    }
                    else AddRoofBoxes(m, last, boxes, 1);
                }
                t++;
            }
            return m;
        }

        /// <summary>Tower footprints on the main podium rectangle: set back from the street edge, at least
        /// 1.5 m from the other podium edges. Empty when the podium is too small (then everything is podium).</summary>
        private static List<RectXZ> PlanTowers(RectXZ main, bool has, float twoRoll, float wRoll, float dRoll, float xRoll, float zRoll)
        {
            var list = new List<RectXZ>();
            if (!has) return list;
            const float margin = 1.5f;
            var front = System.Math.Min(5f, System.Math.Max(2.5f, main.Depth * 0.2f));
            var availW = main.Width - 2f * margin;
            var availD = main.Depth - front - margin;
            if (availW < 8f || availD < 8f) return list;
            var two = availW >= 34f && twoRoll < 0.6f;
            var count = two ? 2 : 1;
            // Podiums wider than any vanilla-sized lot (> 64 m of tower room: lots beyond 8 cells wide) get a row of
            // three towers, or two; narrower podiums keep the old rule, so existing designs are unchanged.
            if (availW >= WideTowerRowWidth) count = twoRoll < 0.6f ? 3 : 2;
            two = count > 1;
            var gap = 6f;
            var slot = two ? (availW - gap * (count - 1)) / count : availW;
            var w = Clamp(slot * (0.55f + 0.35f * wRoll), 8f, System.Math.Min(26f, slot));
            var d = Clamp(w * (0.85f + 0.4f * dRoll), 8f, System.Math.Min(26f, availD));
            var z0 = main.MinZ + front + zRoll * (availD - d);
            for (var k = 0; k < count; k++)
            {
                var slotMin = main.MinX + margin + k * (slot + gap);
                var at = count == 1 ? xRoll : count == 2 ? (k == 0 ? 0.25f : 0.75f) : (k == 0 ? 0.25f : k == 1 ? 0.5f : 0.75f);
                var x0 = slotMin + at * (slot - w);
                list.Add(new RectXZ(x0, z0, x0 + w, z0 + d));
            }
            return list;
        }

        /// <summary>Tower room (m) from which a podium gets a row of up to three towers (more than a 64 m lot allows).</summary>
        public const float WideTowerRowWidth = 70f;

        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);
    }
}
