using System.Collections.Generic;
using Architecte.Core.Generation;
using Architecte.Core.Geometry;
using Architecte.Core.Math;
using Architecte.Core.Textures;

namespace Architecte.Core.Preview
{
    /// <summary>Design thumbnails drawn on the CPU (no Unity), so they can be made anywhere: the mod (library
    /// cards, editor preview, prefab icon), the preview tool and tests. Front-left aerial view, road side nearest.</summary>
    public static class ThumbnailRenderer
    {
        public static readonly Rgba32 GroundColour = new Rgba32(120, 128, 110);

        /// <summary>One image with the given levels side by side (e.g. 1, 3, 5), or a single level.</summary>
        public static TextureImage Render(GeneratedBuilding b, TextureImage? albedo, IReadOnlyList<int> levels, int width, int height, int supersample = 2)
        {
            var meshes = new List<MeshData>();
            foreach (var l in levels)
            {
                var m = b.ForLevel(l).Lod0;
                if (m != null) meshes.Add(m);
            }
            return RenderRow(meshes, albedo, b.Layout.Width * LotLayoutCell, b.Layout.Depth * LotLayoutCell, 6f, width, height, supersample);
        }

        private const float LotLayoutCell = Layout.LotLayout.CellSize;

        public static TextureImage RenderRow(IReadOnlyList<MeshData> meshes, TextureImage? albedo, float lotW, float lotD, float gap, int width, int height, int supersample = 2)
        {
            var r = new SoftwareRenderer(width, height, supersample);
            var step = lotW + gap;
            var max = new Vec3(0, 0, 0);
            foreach (var m in meshes) { var (_, mx) = m.Bounds(); max = Vec3.Max(max, mx); }
            var count = System.Math.Max(1, meshes.Count);
            var totalW = step * count - gap;
            r.FrameBounds(new Vec3(0, 0, 0), new Vec3(totalW, System.Math.Max(max.Y, 8f), lotD));
            r.DrawGround(-30, -30, totalW + 30, lotD + 30, GroundColour);
            for (var i = 0; i < meshes.Count; i++) r.Draw(meshes[i], albedo, new Vec3(i * step, 0, 0));
            return r.Resolve();
        }
    }
}
