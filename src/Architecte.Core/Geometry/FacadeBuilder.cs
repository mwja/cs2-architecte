using System.Collections.Generic;
using Architecte.Core.Math;
using Architecte.Core.Textures;

namespace Architecte.Core.Geometry
{
    /// <summary>One horizontal storey band of a facade.</summary>
    public readonly struct Storey
    {
        public readonly float Y0, Y1;
        /// <summary>0 = lowest storey of the volume.</summary>
        public readonly int Index;
        /// <summary>Target bay width in metres for this storey (usually the tile's world width).</summary>
        public readonly float BayWidth;
        public Storey(float y0, float y1, int index, float bayWidth) { Y0 = y0; Y1 = y1; Index = index; BayWidth = bayWidth; }
    }

    /// <summary>A region of a face hidden by something touching it (an adjacent volume), in face coordinates.</summary>
    public readonly struct FaceOccluder
    {
        public readonly float U0, U1, Y0, Y1;
        public FaceOccluder(float u0, float u1, float y0, float y1) { U0 = u0; U1 = u1; Y0 = y0; Y1 = y1; }
    }

    /// <summary>Chooses the atlas tile for one bay of one storey.</summary>
    public delegate SurfaceKind FacadeTileSelector(int storey, int bay, int bayCount);

    /// <summary>Builds facades as a grid of bays x storeys, one quad per tile (never UV-wrapped).</summary>
    public static class FacadeBuilder
    {
        /// <summary>Emit the visible part of a facade. Bays are laid out over the whole face length so windows
        /// stay aligned between storeys; where occluders hide part of a storey only the visible pieces of each
        /// bay are emitted, mapped to the matching part of the tile. Storeys are split at occluder tops and
        /// bottoms so a partially covered storey is cut exactly. Returns the number of quads emitted.</summary>
        /// <remarks>With a <paramref name="relief"/> context, bays that are fully visible (whole bay, whole storey, not a
        /// squeezed narrow face) and whose tile has an opening are built by <see cref="FacadeRelief"/> instead.</remarks>
        public static int Build(MeshBuilder mb, WallFace face, IReadOnlyList<Storey> storeys, FacadeTileSelector select, IReadOnlyList<FaceOccluder>? occluders = null,
            ReliefContext? relief = null)
        {
            var quads = 0;
            var L = face.Length;
            if (L <= Intervals.Eps) return 0;
            var occ = occluders ?? System.Array.Empty<FaceOccluder>();
            var breaks = new List<float>();
            var cover = new List<(float a, float b)>();
            foreach (var st in storeys)
            {
                if (st.Y1 - st.Y0 <= Intervals.Eps) continue;
                var n = MeshBuilder.TileCount(L, st.BayWidth);
                var bw = L / n;
                // Very narrow faces: show the middle part of one tile instead of squashing a whole window.
                float sSpan = 1f;
                if (n == 1 && st.BayWidth > 0f && L < 0.6f * st.BayWidth) sSpan = L / st.BayWidth;
                float sOff = 0.5f - sSpan * 0.5f;

                breaks.Clear();
                breaks.Add(st.Y0);
                foreach (var o in occ)
                {
                    if (o.Y0 > st.Y0 + Intervals.Eps && o.Y0 < st.Y1 - Intervals.Eps) breaks.Add(o.Y0);
                    if (o.Y1 > st.Y0 + Intervals.Eps && o.Y1 < st.Y1 - Intervals.Eps) breaks.Add(o.Y1);
                }
                breaks.Add(st.Y1);
                breaks.Sort();

                var h = st.Y1 - st.Y0;
                for (var k = 0; k + 1 < breaks.Count; k++)
                {
                    float y0 = breaks[k], y1 = breaks[k + 1];
                    if (y1 - y0 <= Intervals.Eps) continue;
                    cover.Clear();
                    foreach (var o in occ)
                        if (o.Y0 <= y0 + Intervals.Eps && o.Y1 >= y1 - Intervals.Eps) cover.Add((o.U0, o.U1));
                    var visible = Intervals.Subtract(0f, L, cover);
                    float t0 = (y0 - st.Y0) / h, t1 = (y1 - st.Y0) / h;
                    foreach (var (va, vb) in visible)
                    {
                        var first = System.Math.Max(0, (int)System.Math.Floor(va / bw + 1e-4f));
                        var last = System.Math.Min(n - 1, (int)System.Math.Ceiling(vb / bw - 1e-4f) - 1);
                        for (var i = first; i <= last; i++)
                        {
                            float b0 = i * bw, b1 = i == n - 1 ? L : (i + 1) * bw;
                            float a = System.Math.Max(va, b0), b = System.Math.Min(vb, b1);
                            if (b - a <= Intervals.Eps) continue;
                            float s0 = sOff + sSpan * (a - b0) / (b1 - b0), s1 = sOff + sSpan * (b - b0) / (b1 - b0);
                            var kind = select(st.Index, i, n);
                            if (relief != null && sSpan >= 1f && a <= b0 + Intervals.Eps && b >= b1 - Intervals.Eps
                                && y0 <= st.Y0 + Intervals.Eps && y1 >= st.Y1 - Intervals.Eps
                                && FacadeRelief.TryEmitBay(mb, face, b0, b1, st.Y0, st.Y1, kind, relief))
                            {
                                quads++;
                                continue;
                            }
                            mb.AddQuad(face.Point(a, y0), face.Point(b, y0), face.Point(b, y1), face.Point(a, y1), kind, s0, t0, s1, t1);
                            quads++;
                        }
                    }
                }
            }
            return quads;
        }

        /// <summary>Horizontal trim band (slab edge / cornice) projecting <paramref name="outset"/> from the face:
        /// outer face, top and soffit, plus optional end caps. ext* lengthen the band past u0/u1 (to close
        /// convex corners).</summary>
        public static void AddBand(MeshBuilder mb, WallFace face, float u0, float u1, float y0, float y1, float outset, SurfaceKind kind,
            float extStart = 0f, float extEnd = 0f, bool capStart = false, bool capEnd = false, float topT0 = 0f, float topT1 = 0.25f)
        {
            float a = u0 - extStart, b = u1 + extEnd;
            if (b - a <= Intervals.Eps || y1 - y0 <= Intervals.Eps) return;
            mb.AddWallStrip(face, a, b, y0, y1, kind, outset, stretchV: true);
            if (outset <= Intervals.Eps) return;
            // Top (facing up) and soffit (facing down); tile t runs across the projection.
            var tw = mb.Atlas.TileWorldSize(kind).X;
            var n = MeshBuilder.TileCount(b - a, tw);
            var bw = (b - a) / n;
            for (var i = 0; i < n; i++)
            {
                float p = a + i * bw, q = i == n - 1 ? b : a + (i + 1) * bw;
                mb.AddQuad(face.Point(p, y1, outset), face.Point(q, y1, outset), face.Point(q, y1, 0f), face.Point(p, y1, 0f), kind, 0f, topT0, 1f, topT1);
                mb.AddQuad(face.Point(p, y0, 0f), face.Point(q, y0, 0f), face.Point(q, y0, outset), face.Point(p, y0, outset), kind, 0f, 0f, 1f, 0.25f);
            }
            if (capStart)
                mb.AddQuad(face.Point(a, y0, 0f), face.Point(a, y0, outset), face.Point(a, y1, outset), face.Point(a, y1, 0f), kind, 0f, 0f, 0.1f, 1f);
            if (capEnd)
                mb.AddQuad(face.Point(b, y0, outset), face.Point(b, y0, 0f), face.Point(b, y1, 0f), face.Point(b, y1, outset), kind, 0f, 0f, 0.1f, 1f);
        }

        /// <summary>Parapet / railing standing on the roof edge of a face: outer face (continuing the wall plane),
        /// inner face (facing the roof) and a top cap. trimStart/trimEnd shorten the inner face and cap (used at
        /// corners so caps of perpendicular parapets do not overlap). capStart/capEnd close open ends.</summary>
        public static void AddParapet(MeshBuilder mb, WallFace face, float u0, float u1, float y, float height, float thickness,
            SurfaceKind outerKind, SurfaceKind innerKind, SurfaceKind capKind, float trimStart = 0f, float trimEnd = 0f, bool capStart = false, bool capEnd = false, float capT0 = 0f, float capT1 = 0.5f)
        {
            if (u1 - u0 <= Intervals.Eps || height <= Intervals.Eps) return;
            var yTop = y + height;
            mb.AddWallStrip(face, u0, u1, y, yTop, outerKind);
            float a = u0 + trimStart, b = u1 - trimEnd;
            if (b - a <= Intervals.Eps) return;
            // Inner face: the same plane moved inwards, seen from the roof (u reversed).
            var inner = new WallFace(face.Side, face.Point(face.Length, 0f, -thickness), face.U * -1f, face.Normal * -1f, face.Length);
            mb.AddWallStrip(inner, face.Length - b, face.Length - a, y, yTop, innerKind);
            var tw = mb.Atlas.TileWorldSize(capKind).X;
            var n = MeshBuilder.TileCount(b - a, tw);
            var bw = (b - a) / n;
            for (var i = 0; i < n; i++)
            {
                float p = a + i * bw, q = i == n - 1 ? b : a + (i + 1) * bw;
                mb.AddQuad(face.Point(p, yTop, 0f), face.Point(q, yTop, 0f), face.Point(q, yTop, -thickness), face.Point(p, yTop, -thickness), capKind, 0f, capT0, 1f, capT1);
            }
            if (capStart)
                mb.AddQuad(face.Point(u0, y, -thickness), face.Point(u0, y, 0f), face.Point(u0, yTop, 0f), face.Point(u0, yTop, -thickness), capKind, 0f, 0f, 0.1f, 1f);
            if (capEnd)
                mb.AddQuad(face.Point(u1, y, 0f), face.Point(u1, y, -thickness), face.Point(u1, yTop, -thickness), face.Point(u1, yTop, 0f), capKind, 0f, 0f, 0.1f, 1f);
        }
    }
}
