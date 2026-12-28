using System.Collections.Generic;
using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Layout;
using Architecte.Core.Math;
using Architecte.Core.Props;

namespace Architecte.Core.Tests.Props
{
    public class BoundaryPlannerTests
    {
        private static readonly BuildingGenerator Gen = new BuildingGenerator();
        private static readonly GenerationOptions Fast = new GenerationOptions { IncludeMeshes = false, IncludeLods = false };

        /// <summary>Rows front (z = 0) first, digits = CellFunction (0 empty, 1 B, 2 W, 3 P, 4 C, 5 G, 6 Z, 7 R).</summary>
        private static BuildingConfig Manual(ZoneKind zone, Density density, ulong seed, string rows, string style = "vanilla")
        {
            var r = rows.Split('/');
            var cells = new CellFunction[r[0].Length * r.Length];
            for (var z = 0; z < r.Length; z++)
                for (var x = 0; x < r[z].Length; x++)
                    cells[z * r[0].Length + x] = (CellFunction)(r[z][x] - '0');
            return new BuildingConfig
            {
                Id = "b", Name = "b", StyleId = style, Zone = zone, Density = density, Seed = seed,
                Width = r[0].Length, Depth = r.Length, LayoutMode = LayoutMode.Manual, Cells = cells,
            };
        }

        private static IEnumerable<BuildingConfig> Matrix()
        {
            for (ulong seed = 1; seed <= 6; seed++)
            {
                yield return Manual(ZoneKind.Residential, Density.Low, seed, "5555/1111/1111/5555");
                yield return Manual(ZoneKind.Residential, Density.Medium, seed, "52725/51715/55755/55555");
                yield return Manual(ZoneKind.Residential, Density.High, seed, "11111/14441/14441/12221/33333");
                yield return Manual(ZoneKind.MixedUse, Density.Medium, seed, "1111/1111/5445/5555", "metro-podium");
                yield return Manual(ZoneKind.Industrial, Density.Medium, seed, "111735/111735/111777/222333");
                yield return Manual(ZoneKind.Industrial, Density.Medium, seed, "7111/7111/7333/0000");
                yield return new BuildingConfig { Id = "a", Name = "a", StyleId = "vanilla", Zone = ZoneKind.Residential, Density = Density.Low, Width = 3 + (int)seed % 3, Depth = 3 + (int)seed % 4, Seed = seed * 7 };
                yield return new BuildingConfig { Id = "a", Name = "a", StyleId = "metro-terrace", Zone = ZoneKind.Industrial, Density = Density.Medium, Width = 4 + (int)seed % 3, Depth = 3 + (int)seed % 3, Seed = seed * 13 };
            }
        }

        private static (GeneratedBuilding b, PropPlan p) Run(BuildingConfig c)
        {
            var b = Gen.Generate(c, Fast);
            return (b, PropPlanner.Plan(b));
        }

        private static IEnumerable<Vec3> Samples(BoundarySegment s)
        {
            var n = System.Math.Max(2, (int)(s.Length / 0.25f));
            for (var i = 0; i <= n; i++) yield return Vec3.Lerp(s.Start, s.End, i / (float)n);
        }

        [Fact]
        public void Segments_NeverOnRoadOrBuildingCells_OrInsideFootprints()
        {
            var total = 0;
            foreach (var c in Matrix())
            {
                var (b, p) = Run(c);
                var ground = Enumerable.Range(1, 5).SelectMany(l => b.ForLevel(l).Massing.Volumes).Where(v => v.BaseY < 1e-3f && v.Height > 1e-3f).Select(v => v.Footprint).ToList();
                foreach (var s in p.AllSegments)
                {
                    total++;
                    Assert.NotEqual(s.StartNode, s.EndNode);
                    Assert.True(s.Length >= 0.5f);
                    foreach (var q in Samples(s))
                    {
                        Assert.Equal(0f, q.Y);
                        Assert.InRange(q.X, 0f, b.Layout.Width * 8f);
                        Assert.InRange(q.Z, 0f, b.Layout.Depth * 8f);
                        var f = b.Layout[System.Math.Min(b.Layout.Width - 1, (int)(q.X / 8f)), System.Math.Min(b.Layout.Depth - 1, (int)(q.Z / 8f))];
                        Assert.True(f != CellFunction.Road && f != CellFunction.Building, $"{s} crosses a {f} cell at {q}");
                        foreach (var g in ground) Assert.True(PropPlanner.Dist(g, q.X, q.Z) > 0.1f, $"{s} touches building {g}");
                    }
                }
            }
            Assert.True(total > 50, $"only {total} segments");
        }

        [Fact]
        public void NodeIds_OnePerPosition_CornersShared()
        {
            foreach (var c in Matrix())
            {
                var segs = Run(c).p.AllSegments;
                var pos = new Dictionary<int, Vec3>();
                foreach (var s in segs)
                    foreach (var (id, q) in new[] { (s.StartNode, s.Start), (s.EndNode, s.End) })
                    {
                        if (pos.TryGetValue(id, out var prev)) Assert.True((prev - q).Length < 1e-3f, $"node {id} at two places");
                        else pos[id] = q;
                    }
                Assert.Equal(pos.Count, pos.Values.Select(v => (System.Math.Round(v.X, 2), System.Math.Round(v.Z, 2))).Distinct().Count());
            }
            // garden all around the back: the left, back and right runs join at both back corners
            var p = Run(Manual(ZoneKind.Residential, Density.Low, 3, "5555/1111/1111/5555")).p;
            var corner = p.AllSegments.SelectMany(s => new[] { (s.StartNode, s.Start), (s.EndNode, s.End) })
                .Where(t => System.Math.Abs(t.Item2.X - BoundaryPlanner.Inset) < 1e-3f && System.Math.Abs(t.Item2.Z - (32f - BoundaryPlanner.Inset)) < 1e-3f).ToList();
            Assert.Equal(2, corner.Count);
            Assert.Equal(corner[0].Item1, corner[1].Item1);
        }

        [Fact]
        public void Deterministic()
        {
            foreach (var c in Matrix().Take(16))
                Assert.Equal(Run(c).p.AllSegments.ToArray(), Run(c).p.AllSegments.ToArray());
        }

        [Fact]
        public void Residential_StreetHedge_HasEntranceGap_AndComesAtLevel2()
        {
            var (b, p) = Run(Manual(ZoneKind.Residential, Density.Low, 5, "5555/1111/1111"));
            var front = p.AllSegments.Where(s => System.Math.Abs(s.Start.Z - BoundaryPlanner.Inset) < 1e-3f && System.Math.Abs(s.End.Z - BoundaryPlanner.Inset) < 1e-3f).ToList();
            Assert.NotEmpty(front);
            Assert.All(front, s => Assert.Equal(2, s.MinLevel));
            Assert.DoesNotContain(p.SegmentsForLevel(1), s => front.Contains(s));
            var entrances = BoundaryPlanner.Entrances(b.ForLevel(5).Massing, new Architecte.Core.Textures.StandardAtlasLayout(256));
            Assert.NotEmpty(entrances);
            foreach (var ex in entrances)
                Assert.DoesNotContain(front, s => System.Math.Min(s.Start.X, s.End.X) < ex && System.Math.Max(s.Start.X, s.End.X) > ex);
        }

        [Fact]
        public void Industrial_FencesParkingEdges_CommercialHasNone()
        {
            var ind = Run(Manual(ZoneKind.Industrial, Density.Medium, 1, "111735/111735/111777/222333")).p.AllSegments;
            Assert.NotEmpty(ind);
            Assert.All(ind, s => Assert.Equal(BoundaryKind.FenceIndustrial, s.Kind));
            Assert.Contains(ind, s => s.Start.Z > 31f && s.End.Z > 31f); // back edge over the parking row
            Assert.Empty(Run(Manual(ZoneKind.Commercial, Density.Low, 1, "111735/111735/111777/222333")).p.AllSegments);
            Assert.Empty(Run(Manual(ZoneKind.Office, Density.High, 1, "5555/1111/5555")).p.AllSegments);
        }

        [Fact]
        public void PropsOff_NoSegments()
        {
            var c = Manual(ZoneKind.Residential, Density.Low, 5, "5555/1111/1111/5555");
            c.StyleOptions[PropPlanner.OptionKey] = PropPlanner.OptionOff;
            Assert.Empty(Run(c).p.AllSegments);
        }
    }
}
