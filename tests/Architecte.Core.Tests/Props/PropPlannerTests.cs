using System.Collections.Generic;
using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Geometry;
using Architecte.Core.Layout;
using Architecte.Core.Massing;
using Architecte.Core.Math;
using Architecte.Core.Props;
using Architecte.Core.Styles;

namespace Architecte.Core.Tests.Props
{
    public class PropPlannerTests
    {
        private static readonly BuildingGenerator Gen = new BuildingGenerator();
        private static readonly GenerationOptions Fast = new GenerationOptions { IncludeMeshes = false, IncludeLods = false };

        /// <summary>Rows front (z = 0) first, digits = CellFunction (1 B, 2 W, 3 P, 4 C, 5 G, 6 Z, 7 R).</summary>
        private static BuildingConfig Manual(string style, ZoneKind zone, Density density, ulong seed, string rows)
        {
            var r = rows.Split('/');
            var cells = new CellFunction[r[0].Length * r.Length];
            for (var z = 0; z < r.Length; z++)
                for (var x = 0; x < r[z].Length; x++)
                    cells[z * r[0].Length + x] = (CellFunction)(r[z][x] - '0');
            return new BuildingConfig
            {
                Id = "t", Name = "t", StyleId = style, Zone = zone, Density = density, Seed = seed,
                Width = r[0].Length, Depth = r.Length, LayoutMode = LayoutMode.Manual, Cells = cells,
            };
        }

        private static BuildingConfig Auto(string style, ZoneKind zone, Density density, int w, int d, ulong seed) => new BuildingConfig
        {
            Id = "a", Name = "a", StyleId = style, Zone = zone, Density = density, Width = w, Depth = d, Seed = seed,
        };

        private static IEnumerable<BuildingConfig> Matrix()
        {
            yield return Manual("vanilla", ZoneKind.Residential, Density.High, 77, "11111/14441/14441/12221/33333");
            yield return Manual("vanilla", ZoneKind.Commercial, Density.Low, 12, "111735/111735/111777/222333");
            yield return Manual("metro-podium", ZoneKind.MixedUse, Density.Medium, 5, "6666/6666/1111/5555");
            yield return Manual("metro-terrace", ZoneKind.Residential, Density.High, 9, "2112/5115/5445/5555");
            yield return Manual("vanilla", ZoneKind.Office, Density.High, 3, "666111/666111/737111/737555");
            foreach (var style in new[] { "vanilla", "metro-podium", "metro-terrace" })
                foreach (var zone in new[] { ZoneKind.Residential, ZoneKind.Commercial, ZoneKind.MixedUse, ZoneKind.Office, ZoneKind.Industrial })
                    for (ulong seed = 1; seed <= 4; seed++)
                        yield return Auto(style, zone, zone == ZoneKind.Industrial ? Density.Medium : Density.High, 3 + (int)seed, 2 + (int)seed, seed * 31);
        }

        private static (GeneratedBuilding b, PropPlan p) Run(BuildingConfig c)
        {
            var b = Gen.Generate(c, Fast);
            return (b, PropPlanner.Plan(b));
        }

        [Fact]
        public void Deterministic()
        {
            foreach (var c in Matrix().Take(12))
            {
                var p1 = Run(c).p; var p2 = Run(c).p;
                for (var l = 1; l <= 5; l++) Assert.Equal(p1.ForLevel(l).ToArray(), p2.ForLevel(l).ToArray());
            }
        }

        [Fact]
        public void SeedChangesThePlan()
        {
            var a = Manual("vanilla", ZoneKind.Residential, Density.High, 1, "11111/14441/14441/15551/55555");
            var b = Manual("vanilla", ZoneKind.Residential, Density.High, 2, "11111/14441/14441/15551/55555");
            Assert.NotEqual(Run(a).p.ForLevel(5).ToArray(), Run(b).p.ForLevel(5).ToArray());
        }

        [Fact]
        public void GroundProps_ClearOfBuildingsRoadsAndParkingBays_InsideTheLot()
        {
            var checkedProps = 0;
            foreach (var c in Matrix())
            {
                var (b, p) = Run(c);
                var lot = b.Layout.Bounds;
                var stalls = b.Site.Spots.Select(PropPlanner.StallRect).ToList();
                var ground = new List<RectXZ>();
                var all = new List<RectXZ>();
                for (var l = 1; l <= 5; l++)
                    foreach (var v in b.ForLevel(l).Massing.Volumes)
                    {
                        if (v.Height <= 0.001f) continue;
                        all.Add(v.Footprint);
                        if (v.BaseY < 0.001f) ground.Add(v.Footprint);
                    }
                foreach (var pr in p.ForLevel(5).Where(x => x.Anchor == PropAnchor.Ground))
                {
                    checkedProps++;
                    float x = pr.Position.X, z = pr.Position.Z, trunk = PropKinds.TrunkRadius(pr.Kind);
                    Assert.Equal(0f, pr.Position.Y);
                    Assert.InRange(x, lot.MinX + trunk, lot.MaxX - trunk);
                    Assert.InRange(z, lot.MinZ + trunk, lot.MaxZ - trunk);
                    var cell = b.Layout[(int)(x / 8f), (int)(z / 8f)];
                    Assert.True(PropPlanner.AllowsGroundProps(cell), $"{pr} on {cell}");
                    foreach (var g in ground) Assert.True(PropPlanner.Dist(g, x, z) >= trunk, $"{pr} inside building {g}");
                    if (PropKinds.IsTall(pr.Kind)) foreach (var a in all) Assert.True(PropPlanner.Dist(a, x, z) >= trunk, $"{pr} under volume {a}");
                    foreach (var s in stalls) Assert.True(PropPlanner.Dist(s, x, z) >= trunk - 1e-4f, $"{pr} on parking bay {s}");
                    for (var cz = 0; cz < b.Layout.Depth; cz++)
                        for (var cx = 0; cx < b.Layout.Width; cx++)
                            if (b.Layout[cx, cz] == CellFunction.Road) Assert.True(PropPlanner.Dist(LotLayout.CellRect(cx, cz), x, z) >= trunk, $"{pr} on road");
                }
            }
            Assert.True(checkedProps > 100, $"only {checkedProps} ground props checked");
        }

        [Fact]
        public void GroundProps_DoNotOverlapEachOther()
        {
            foreach (var c in Matrix())
            {
                var g = Run(c).p.ForLevel(5).Where(x => x.Anchor == PropAnchor.Ground).ToList();
                for (var i = 0; i < g.Count; i++)
                    for (var j = i + 1; j < g.Count; j++)
                    {
                        var sep = PropKinds.IsTree(g[i].Kind) && PropKinds.IsTree(g[j].Kind) ? g[i].Radius + g[j].Radius
                            : PropKinds.TrunkRadius(g[i].Kind) + PropKinds.TrunkRadius(g[j].Kind);
                        float dx = g[i].Position.X - g[j].Position.X, dz = g[i].Position.Z - g[j].Position.Z;
                        Assert.True(dx * dx + dz * dz >= sep * sep - 1e-3f, $"{g[i]} overlaps {g[j]}");
                    }
            }
        }

        [Fact]
        public void Caps_AreRespected()
        {
            var o = new PropOptions();
            foreach (var c in Matrix())
            {
                var (b, p) = Run(c);
                var open = Enumerable.Range(0, b.Layout.Width * b.Layout.Depth).Count(i => PropPlanner.AllowsGroundProps(b.Layout[i % b.Layout.Width, i / b.Layout.Width]));
                for (var l = 1; l <= 5; l++)
                {
                    var list = p.ForLevel(l);
                    Assert.True(list.Count <= PropOptions.Scaled(o.MaxPerLot, b.Layout.Width, b.Layout.Depth));
                    Assert.True(list.Count(x => x.Anchor == PropAnchor.Ground) <= System.Math.Min(PropOptions.Scaled(o.MaxGround, b.Layout.Width, b.Layout.Depth), 6 + 3 * open));
                    Assert.True(list.Count(x => x.Anchor == PropAnchor.Roof) <= o.MaxRoofPerLevel);
                    Assert.True(list.Count(x => x.Anchor == PropAnchor.Facade) <= o.MaxFacadePerLevel);
                    Assert.True(list.Count(x => x.Kind == PropKind.RoofAntenna) <= 1);
                    Assert.True(list.Count(x => x.Kind == PropKind.RoofWaterTank) <= 1);
                    Assert.True(list.Count(x => x.Kind == PropKind.Fountain) <= b.Layout.Count(CellFunction.Plaza) / 2 + 1);
                }
            }
        }

        [Fact]
        public void TinyCap_IsRespected()
        {
            var c = Manual("vanilla", ZoneKind.Residential, Density.High, 3, "11111/14441/14441/15551/55555");
            var b = Gen.Generate(c, Fast);
            var p = PropPlanner.Plan(b, new PropOptions { MaxPerLot = 5 });
            for (var l = 1; l <= 5; l++) Assert.True(p.ForLevel(l).Count <= 5);
        }

        [Fact]
        public void GroundProps_OnlyGrowWithLevel()
        {
            foreach (var c in Matrix().Take(20))
            {
                var p = Run(c).p;
                for (var l = 1; l < 5; l++)
                {
                    var lower = p.ForLevel(l).Where(x => x.Anchor == PropAnchor.Ground).ToList();
                    var upper = p.ForLevel(l + 1).Where(x => x.Anchor == PropAnchor.Ground).ToList();
                    Assert.All(lower, x => Assert.Contains(x, upper));
                    Assert.All(p.ForLevel(l), x => Assert.True(x.MinLevel <= l));
                }
            }
        }

        [Fact]
        public void Rules_GardensGetTrees_CourtyardsGetPlay_PlazasGetFountains()
        {
            var res = Run(Manual("vanilla", ZoneKind.Residential, Density.Medium, 4, "11111/14441/14441/15551/55555")).p.ForLevel(1);
            Assert.Contains(res, x => PropKinds.IsTree(x.Kind));
            Assert.Contains(res, x => x.Kind == PropKind.PlaygroundSet);
            Assert.Contains(res, x => x.Kind == PropKind.Bench);

            var plaza = Run(Manual("vanilla", ZoneKind.Commercial, Density.Low, 4, "6666/6666/1111")).p;
            Assert.Contains(plaza.ForLevel(1), x => x.Kind == PropKind.Fountain);
            Assert.Contains(plaza.ForLevel(1), x => x.Kind == PropKind.Planter);
            Assert.Contains(plaza.ForLevel(2), x => x.Kind == PropKind.BikeRack);

            // offices get no playground
            var office = Run(Manual("vanilla", ZoneKind.Office, Density.High, 4, "11111/14441/14441/11111")).p.ForLevel(5);
            Assert.DoesNotContain(office, x => x.Kind == PropKind.PlaygroundSet || x.Kind == PropKind.Swing || x.Kind == PropKind.Slide);
        }

        [Fact]
        public void ParkingCells_TreesOnlyBehindTheBays()
        {
            var c = Manual("vanilla", ZoneKind.Commercial, Density.Low, 12, "111735/111735/111777/222333");
            for (ulong seed = 1; seed <= 30; seed++)
            {
                c.Seed = seed;
                var (b, p) = Run(c);
                var stalls = b.Site.Spots.Select(PropPlanner.StallRect).ToList();
                Assert.NotEmpty(stalls);
                foreach (var pr in p.ForLevel(5).Where(x => x.Anchor == PropAnchor.Ground))
                    foreach (var s in stalls) Assert.False(RectOps.ContainsPoint(s, pr.Position.X, pr.Position.Z), $"{pr} on a bay");
            }
        }

        [Fact]
        public void RoofProps_StandOnExposedRoof_AwayFromEdgesAndBoxes()
        {
            var any = 0;
            foreach (var c in Matrix())
            {
                var (b, p) = Run(c);
                for (var l = 1; l <= 5; l++)
                {
                    var m = b.ForLevel(l).Massing;
                    foreach (var pr in p.ForLevel(l).Where(x => x.Anchor == PropAnchor.Roof))
                    {
                        any++;
                        var host = m.Volumes.Where(v => System.Math.Abs(v.TopY - pr.Position.Y) < 1e-3f && v.Role != VolumeRole.Crown)
                            .SelectMany(v => PropPlanner.ExposedRoof(m, v))
                            .Any(piece => RectOps.ContainsPoint(piece.Inset(pr.Radius + 0.3f), pr.Position.X, pr.Position.Z));
                        Assert.True(host, $"{pr} not on an exposed roof at level {l}");
                        // never inside a volume (rooftop boxes, towers)
                        foreach (var v in m.Volumes)
                            Assert.False(RectOps.ContainsPoint(v.Footprint, pr.Position.X, pr.Position.Z, -1e-3f) && pr.Position.Y > v.BaseY + 1e-3f && pr.Position.Y < v.TopY - 1e-3f, $"{pr} inside {v.Role}");
                    }
                }
            }
            Assert.True(any > 20, $"only {any} roof props");
        }

        [Fact]
        public void FacadeProps_OnFrontWallsOfGroundVolumes()
        {
            var lamps = 0;
            foreach (var c in Matrix())
            {
                var (b, p) = Run(c);
                for (var l = 1; l <= 5; l++)
                {
                    var m = b.ForLevel(l).Massing;
                    foreach (var pr in p.ForLevel(l).Where(x => x.Anchor == PropAnchor.Facade))
                    {
                        if (pr.Kind == PropKind.EntranceLamp) lamps++;
                        Assert.Equal(180f, pr.Yaw);
                        Assert.Contains(m.Volumes, v => v.BaseY < 1e-3f && System.Math.Abs(v.Footprint.MinZ - pr.Position.Z) < 0.2f
                            && pr.Position.X >= v.Footprint.MinX && pr.Position.X <= v.Footprint.MaxX && pr.Position.Y < v.TopY);
                    }
                }
            }
            Assert.True(lamps > 20);
        }

        [Fact]
        public void OptionOff_NoProps()
        {
            var c = Manual("vanilla", ZoneKind.Residential, Density.High, 3, "11111/14441/14441/15551/55555");
            c.StyleOptions[PropPlanner.OptionKey] = PropPlanner.OptionOff;
            var p = Run(c).p;
            for (var l = 1; l <= 5; l++) Assert.Empty(p.ForLevel(l));
        }

        [Fact]
        public void Variants_AreSpread()
        {
            var p = Run(Manual("vanilla", ZoneKind.Residential, Density.High, 3, "55555/55555/55555/11111")).p.ForLevel(5);
            Assert.True(p.Select(x => x.Variant % 4).Distinct().Count() >= 3);
        }
    }
}
