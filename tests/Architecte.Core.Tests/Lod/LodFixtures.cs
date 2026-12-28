using System.Collections.Generic;
using Architecte.Core.Geometry;
using Architecte.Core.Layout;
using Architecte.Core.Massing;
using Architecte.Core.Math;
using Architecte.Core.Textures;

namespace Architecte.Core.Tests.Lod
{
    /// <summary>Massing fixtures plus a synthetic "detailed" LOD0 (one quad per 3 m x 3.2 m bay, roof quads
    /// per 4 m, lot ground) so LOD triangle counts can be compared fairly without the style module.</summary>
    internal static class LodFixtures
    {
        public sealed class Fixture
        {
            public string Name = "";
            public BuildingMassing Massing = new BuildingMassing();
            public LotLayout Layout = new LotLayout(1, 1);
        }

        public static MassVolume Vol(float x0, float z0, float x1, float z1, float y0, float y1, int floors, VolumeRole role = VolumeRole.Base) =>
            new MassVolume { Footprint = new RectXZ(x0, z0, x1, z1), BaseY = y0, TopY = y1, Floors = floors, FloorHeight = floors > 0 ? (y1 - y0) / floors : 3.2f, Role = role };

        private static Fixture Make(string name, int w, int d, CellFunction fill, params MassVolume[] vols)
        {
            var f = new Fixture { Name = name, Layout = new LotLayout(w, d) };
            for (var z = 0; z < d; z++) for (var x = 0; x < w; x++) f.Layout[x, z] = fill;
            foreach (var v in vols)
            {
                f.Massing.Volumes.Add(v);
                for (var z = 0; z < d; z++) for (var x = 0; x < w; x++)
                {
                    var c = LotLayout.CellRect(x, z);
                    if (c.MinX >= v.Footprint.MinX && c.MaxX <= v.Footprint.MaxX && c.MinZ >= v.Footprint.MinZ && c.MaxZ <= v.Footprint.MaxZ) f.Layout[x, z] = CellFunction.Building;
                }
            }
            return f;
        }

        public static Fixture SingleBox() => Make("single box", 2, 3, CellFunction.Walkway, Vol(2, 2, 14, 20, 0, 9.6f, 3));

        public static Fixture PodiumTower()
        {
            var f = Make("podium+tower", 5, 5, CellFunction.Plaza,
                Vol(0, 0, 40, 40, 0, 10.5f, 3, VolumeRole.Podium),
                Vol(12, 12, 28, 28, 10.5f, 10.5f + 25 * 3.2f, 25, VolumeRole.Tower));
            return f;
        }

        public static Fixture Terraced() => Make("terraced 4-tier", 4, 6, CellFunction.Garden,
            Vol(0, 0, 32, 48, 0, 6.4f, 2), Vol(0, 12, 32, 48, 6.4f, 12.8f, 2, VolumeRole.Setback),
            Vol(0, 24, 32, 48, 12.8f, 19.2f, 2, VolumeRole.Setback), Vol(0, 36, 32, 48, 19.2f, 25.6f, 2, VolumeRole.Setback));

        public static Fixture LShape()
        {
            var f = Make("L-shape", 4, 5, CellFunction.Parking, Vol(0, 0, 32, 12, 0, 12.8f, 4), Vol(0, 12, 12, 40, 0, 12.8f, 4));
            f.Layout[3, 4] = CellFunction.Garden;
            return f;
        }

        public static Fixture Courtyard() => Make("courtyard ring", 6, 6, CellFunction.Courtyard,
            Vol(0, 0, 48, 12, 0, 16, 5), Vol(0, 36, 48, 48, 0, 16, 5), Vol(0, 12, 12, 36, 0, 16, 5), Vol(36, 12, 48, 36, 0, 16, 5));

        public static Fixture Tower30() => Make("30-storey tower", 4, 4, CellFunction.Plaza,
            Vol(4, 4, 28, 28, 0, 96, 30, VolumeRole.Tower), Vol(10, 10, 22, 22, 96, 100, 0, VolumeRole.Crown),
            Vol(4, 0, 28, 4, 4.0f, 4.3f, 0, VolumeRole.Canopy));

        public static IEnumerable<object[]> All()
        {
            yield return new object[] { "single" };
            yield return new object[] { "podium" };
            yield return new object[] { "terraced" };
            yield return new object[] { "lshape" };
            yield return new object[] { "courtyard" };
            yield return new object[] { "tower30" };
        }

        public static Fixture Get(string id)
        {
            switch (id)
            {
                case "single": return SingleBox();
                case "podium": return PodiumTower();
                case "terraced": return Terraced();
                case "lshape": return LShape();
                case "courtyard": return Courtyard();
                default: return Tower30();
            }
        }

        /// <summary>Naive detailed LOD0: every wall of every volume as bay x storey quads (no hidden-face
        /// removal, like a straightforward style would), roof in 4 m quads, one ground quad.</summary>
        public static MeshData DetailedLod0(Fixture f, IAtlasLayout atlas)
        {
            var m = new MeshData();
            var wall = atlas[SurfaceKind.WallWindowed];
            var roof = atlas[SurfaceKind.Roof];
            foreach (var v in f.Massing.Volumes)
            {
                var r = v.Footprint;
                float h = v.TopY - v.BaseY;
                int storeys = System.Math.Max(1, (int)System.Math.Round(h / 3.2f));
                // (left-bottom corner, right direction, width) per wall seen from outside.
                Wall(m, new Vec3(r.MinX, v.BaseY, r.MinZ), new Vec3(1, 0, 0), r.Width, h, storeys, new Vec3(0, 0, -1), wall);
                Wall(m, new Vec3(r.MaxX, v.BaseY, r.MaxZ), new Vec3(-1, 0, 0), r.Width, h, storeys, new Vec3(0, 0, 1), wall);
                Wall(m, new Vec3(r.MaxX, v.BaseY, r.MinZ), new Vec3(0, 0, 1), r.Depth, h, storeys, new Vec3(1, 0, 0), wall);
                Wall(m, new Vec3(r.MinX, v.BaseY, r.MaxZ), new Vec3(0, 0, -1), r.Depth, h, storeys, new Vec3(-1, 0, 0), wall);
                int nx = System.Math.Max(1, (int)System.Math.Round(r.Width / 4)), nz = System.Math.Max(1, (int)System.Math.Round(r.Depth / 4));
                for (var i = 0; i < nx; i++)
                    for (var k = 0; k < nz; k++)
                        Quad(m, new Vec3(r.MinX + r.Width * i / nx, v.TopY, r.MinZ + r.Depth * k / nz), new Vec3(r.Width / nx, 0, 0), new Vec3(0, 0, r.Depth / nz), Vec3.Up, roof);
            }
            var lot = f.Layout.Bounds;
            Quad(m, new Vec3(0, 0, 0), new Vec3(lot.Width, 0, 0), new Vec3(0, 0, lot.Depth), Vec3.Up, atlas[SurfaceKind.Paving]);
            return m;
        }

        private static void Wall(MeshData m, Vec3 origin, Vec3 right, float width, float height, int storeys, Vec3 n, AtlasRegion reg)
        {
            int bays = System.Math.Max(1, (int)System.Math.Round(width / 3f));
            for (var s = 0; s < storeys; s++)
                for (var b = 0; b < bays; b++)
                    Quad(m, origin + right * (width * b / bays) + Vec3.Up * (height * s / storeys), right * (width / bays), Vec3.Up * (height / storeys), n, reg);
        }

        /// <summary>Quad from corner o spanning u (screen right) and v (screen up); clockwise from outside.</summary>
        private static void Quad(MeshData m, Vec3 o, Vec3 u, Vec3 v, Vec3 n, AtlasRegion reg)
        {
            var t = u.Normalized;
            float w = Vec3.Dot(Vec3.Cross(n, t), v.Normalized) >= 0 ? 1 : -1;
            var tan = new Vec4(t.X, t.Y, t.Z, w);
            int a = m.AddVertex(o, n, tan, reg.Map(0, 0), Rgba32.White);
            int b = m.AddVertex(o + u, n, tan, reg.Map(1, 0), Rgba32.White);
            int c = m.AddVertex(o + u + v, n, tan, reg.Map(1, 1), Rgba32.White);
            int d = m.AddVertex(o + v, n, tan, reg.Map(0, 1), Rgba32.White);
            m.AddTriangle(a, d, c); m.AddTriangle(a, c, b);
        }
    }
}
