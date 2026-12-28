using System.Collections.Generic;
using Architecte.Core.Geometry;
using Architecte.Core.Math;
using Architecte.Core.Props;
using Architecte.Core.Textures;

namespace Architecte.Preview
{
    /// <summary>Preview-only stand-ins for planned props (the game shows the real vanilla prefabs): coloured
    /// boxes sized roughly like the prop, so placements can be checked in the PNGs.</summary>
    public static class PropMarkers
    {
        public static MeshData Build(IReadOnlyList<PropPlacement> props)
        {
            var m = new MeshData();
            foreach (var p in props)
            {
                var c = Colour(p.Kind);
                var r = p.Radius;
                float x = p.Position.X, y = p.Position.Y, z = p.Position.Z;
                switch (p.Kind)
                {
                    case PropKind.TreeDeciduous:
                        Box(m, x, z, 0.25f, 0.25f, y, y + 2.5f, new Rgba32(110, 80, 50));
                        Box(m, x, z, r * 0.8f, r * 0.8f, y + 2.5f, y + 6.5f, c);
                        break;
                    case PropKind.TreeConifer:
                        Box(m, x, z, 0.25f, 0.25f, y, y + 1.5f, new Rgba32(110, 80, 50));
                        Box(m, x, z, r * 0.7f, r * 0.7f, y + 1.5f, y + 4.5f, c);
                        Box(m, x, z, r * 0.35f, r * 0.35f, y + 4.5f, y + 8f, c);
                        break;
                    case PropKind.StreetLamp:
                        Box(m, x, z, 0.12f, 0.12f, y, y + 5f, new Rgba32(60, 60, 60));
                        Box(m, x, z, 0.35f, 0.35f, y + 5f, y + 5.4f, c);
                        break;
                    case PropKind.EntranceLamp:
                    case PropKind.ShopSign:
                        Box(m, x, z, 0.3f, 0.3f, y - 0.3f, y + 0.3f, c);
                        break;
                    case PropKind.Awning:
                        Box(m, x, z - 0.6f, 1.6f, 0.6f, y - 0.2f, y, c);
                        break;
                    default:
                        Box(m, x, z, r * 0.8f, r * 0.8f, y, y + Height(p.Kind), c);
                        break;
                }
            }
            return m;
        }

        /// <summary>Hedge / fence runs as thin walls (hedges green, fences grey).</summary>
        public static MeshData BuildSegments(IReadOnlyList<BoundarySegment> segments)
        {
            var m = new MeshData();
            foreach (var s in segments)
            {
                var hedge = s.Kind == BoundaryKind.Hedge;
                var c = hedge ? new Rgba32(50, 120, 40) : new Rgba32(150, 150, 160);
                float h = hedge ? 1.1f : 1.6f, t = hedge ? 0.35f : 0.08f;
                float x0 = System.Math.Min(s.Start.X, s.End.X), x1 = System.Math.Max(s.Start.X, s.End.X);
                float z0 = System.Math.Min(s.Start.Z, s.End.Z), z1 = System.Math.Max(s.Start.Z, s.End.Z);
                Box(m, (x0 + x1) * 0.5f, (z0 + z1) * 0.5f, (x1 - x0) * 0.5f + t, (z1 - z0) * 0.5f + t, 0f, h, c);
            }
            return m;
        }

        private static float Height(PropKind k)
        {
            switch (k)
            {
                case PropKind.Bench: case PropKind.Planter: case PropKind.Bollard: case PropKind.TrashBin: case PropKind.BikeRack: return 0.9f;
                case PropKind.Shrub: case PropKind.Hedge: return 1.2f;
                case PropKind.Swing: case PropKind.PlaygroundSet: case PropKind.Slide: return 2.5f;
                case PropKind.RoofAntenna: return 4f;
                case PropKind.RoofWaterTank: return 3.5f;
                case PropKind.Fountain: return 1.2f;
                default: return 1.4f;
            }
        }

        private static Rgba32 Colour(PropKind k)
        {
            switch (k)
            {
                case PropKind.TreeDeciduous: return new Rgba32(60, 150, 50);
                case PropKind.TreeConifer: return new Rgba32(30, 100, 50);
                case PropKind.Shrub: case PropKind.Hedge: return new Rgba32(120, 200, 80);
                case PropKind.Bench: case PropKind.PicnicTable: return new Rgba32(150, 90, 40);
                case PropKind.Swing: case PropKind.PlaygroundSet: case PropKind.Slide: return new Rgba32(230, 50, 50);
                case PropKind.StreetLamp: case PropKind.EntranceLamp: return new Rgba32(255, 230, 40);
                case PropKind.Planter: return new Rgba32(240, 140, 30);
                case PropKind.Fountain: return new Rgba32(40, 120, 255);
                case PropKind.RoofAC: case PropKind.RoofVent: return new Rgba32(40, 220, 230);
                case PropKind.RoofAntenna: case PropKind.RoofWaterTank: return new Rgba32(30, 60, 200);
                case PropKind.Awning: case PropKind.ShopSign: return new Rgba32(230, 40, 200);
                default: return new Rgba32(250, 250, 250);
            }
        }

        private static void Box(MeshData m, float cx, float cz, float hx, float hz, float y0, float y1, Rgba32 c)
        {
            var p = new[]
            {
                new Vec3(cx - hx, y0, cz - hz), new Vec3(cx + hx, y0, cz - hz), new Vec3(cx + hx, y0, cz + hz), new Vec3(cx - hx, y0, cz + hz),
                new Vec3(cx - hx, y1, cz - hz), new Vec3(cx + hx, y1, cz - hz), new Vec3(cx + hx, y1, cz + hz), new Vec3(cx - hx, y1, cz + hz),
            };
            int[][] faces = { new[] { 4, 5, 6, 7 }, new[] { 0, 1, 5, 4 }, new[] { 1, 2, 6, 5 }, new[] { 2, 3, 7, 6 }, new[] { 3, 0, 4, 7 } };
            foreach (var f in faces)
            {
                var b = m.VertexCount;
                foreach (var i in f) m.AddVertex(p[i], Vec3.Up, new Vec4(1, 0, 0, 1), new Vec2(0, 0), c);
                // both windings: the preview renderer culls back faces
                m.AddTriangle(b, b + 1, b + 2); m.AddTriangle(b, b + 2, b + 3);
                m.AddTriangle(b, b + 2, b + 1); m.AddTriangle(b, b + 3, b + 2);
            }
        }
    }
}
