using System;

namespace Architecte.Core.Textures
{
    /// <summary>Linear-ish RGB colour in 0..1 (values are authored in sRGB and written as-is).</summary>
    internal readonly struct Col
    {
        public readonly float R, G, B;
        public Col(float r, float g, float b) { R = r; G = g; B = b; }
        public static Col Hex(int rgb) => new Col(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f);
        public static Col operator *(Col c, float s) => new Col(c.R * s, c.G * s, c.B * s);
        public static Col operator *(Col a, Col b) => new Col(a.R * b.R, a.G * b.G, a.B * b.B);
        public static Col operator +(Col a, Col b) => new Col(a.R + b.R, a.G + b.G, a.B + b.B);
        public static Col Lerp(Col a, Col b, float t) => new Col(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t);
        public float Luma => R * 0.299f + G * 0.587f + B * 0.114f;
    }

    /// <summary>Everything one texel of a tile carries before it is split into albedo / normal / mask.</summary>
    internal struct Sample
    {
        public float R, G, B;
        /// <summary>Relief height in metres (0 = wall face; negative = recessed). Converted to normals.</summary>
        public float Height;
        public float Metallic;
        /// <summary>1 = unoccluded.</summary>
        public float Occlusion;
        /// <summary>1 on window glass that may light up at night.</summary>
        public float Emissive;
        public float Smoothness;
        /// <summary>Colour-variation channel weights (0..1, sum &lt;= 1): how much of this texel the game tints with
        /// colour channel 0 (walls), 1 (trim and frames) and 2 (roof). 0 everywhere = untinted (glass, paving...).
        /// They never change the painted colour; <see cref="ColorVariation"/> turns them into the control mask.</summary>
        public float C0, C1, C2;

        /// <summary>Copy that belongs entirely to colour channel <paramref name="channel"/> (0..2); -1 = untinted.</summary>
        public Sample In(int channel)
        {
            var o = this;
            o.C0 = channel == 0 ? 1f : 0f; o.C1 = channel == 1 ? 1f : 0f; o.C2 = channel == 2 ? 1f : 0f;
            return o;
        }

        public static Sample Make(Col c, float height, float metallic, float smoothness, float emissive = 0f, float occlusion = 1f)
            => new Sample { R = c.R, G = c.G, B = c.B, Height = height, Metallic = metallic, Smoothness = smoothness, Emissive = emissive, Occlusion = occlusion };

        public Col Color
        {
            get => new Col(R, G, B);
            set { R = value.R; G = value.G; B = value.B; }
        }

        /// <summary>Darken colour and occlusion together (baked shadow).</summary>
        public void Shade(float f, float aoWeight = 1f)
        {
            R *= f; G *= f; B *= f;
            Occlusion *= 1f - (1f - f) * aoWeight;
        }

        /// <summary>Blend <paramref name="o"/> over <paramref name="s"/> with coverage t. t &gt;= 1 copies
        /// exactly (so fully covered texels are bit-identical to the overlay: flat glass stays flat).</summary>
        public static void Over(ref Sample s, in Sample o, float t)
        {
            if (t <= 0f) return;
            if (t >= 1f) { s = o; return; }
            s.R += (o.R - s.R) * t; s.G += (o.G - s.G) * t; s.B += (o.B - s.B) * t;
            s.Height += (o.Height - s.Height) * t;
            s.Metallic += (o.Metallic - s.Metallic) * t;
            s.Occlusion += (o.Occlusion - s.Occlusion) * t;
            s.Emissive += (o.Emissive - s.Emissive) * t;
            s.Smoothness += (o.Smoothness - s.Smoothness) * t;
            s.C0 += (o.C0 - s.C0) * t; s.C1 += (o.C1 - s.C1) * t; s.C2 += (o.C2 - s.C2) * t;
        }

        /// <summary>Blend only the colour channels (e.g. a stain or blind seen through glass).</summary>
        public void Tint(Col c, float t)
        {
            if (t <= 0f) return;
            if (t > 1f) t = 1f;
            R += (c.R - R) * t; G += (c.G - G) * t; B += (c.B - B) * t;
        }
    }

    /// <summary>Geometry of the tile being painted: world size in metres and the texel grid of the
    /// padded-out inner region (the part the UV rectangle covers).</summary>
    internal sealed class TileContext
    {
        public readonly float W, H;   // metres
        public readonly int N;        // inner texels per edge
        public readonly float PxX, PxY; // metres per texel
        public readonly uint Seed;

        public TileContext(float w, float h, int n, uint seed)
        {
            W = w; H = h; N = n; Seed = seed;
            PxX = w / n; PxY = h / n;
        }

        public float U(float x) => x / W;
        public float V(float y) => y / H;

        /// <summary>Lattice period giving features of about <paramref name="feature"/> metres along an edge of <paramref name="extent"/> metres.</summary>
        public static int Period(float extent, float feature)
        {
            int p = (int)(extent / feature + 0.5f);
            return p < 1 ? 1 : p;
        }

        /// <summary>Periodic fBm with features of ~featureMetres (isotropic in metres).</summary>
        public float Fbm(float x, float y, float featureMetres, int octaves, uint salt, float gain = 0.5f)
            => Noise.Fbm(x / W, y / H, Period(W, featureMetres), Period(H, featureMetres), octaves, Seed ^ salt, gain);

        /// <summary>Periodic fBm stretched: separate feature sizes along x and y.</summary>
        public float FbmXY(float x, float y, float featureX, float featureY, int octaves, uint salt, float gain = 0.5f)
            => Noise.Fbm(x / W, y / H, Period(W, featureX), Period(H, featureY), octaves, Seed ^ salt, gain);

        public float Value(float x, float y, float featureMetres, uint salt)
            => Noise.Value(x / W, y / H, Period(W, featureMetres), Period(H, featureMetres), Seed ^ salt);

        public Noise.WorleyResult Worley(float x, float y, float featureMetres, uint salt, float jitter = 0.9f)
            => Noise.Worley(x / W, y / H, Period(W, featureMetres), Period(H, featureMetres), Seed ^ salt, jitter);

        /// <summary>Anti-aliased coverage of an axis-aligned rectangle at texel centre (x, y).</summary>
        public float Box(float x, float y, float x0, float y0, float x1, float y1)
        {
            float cx = System.Math.Min(x - x0, x1 - x) / PxX + 0.5f;
            if (cx <= 0f) return 0f;
            float cy = System.Math.Min(y - y0, y1 - y) / PxY + 0.5f;
            if (cy <= 0f) return 0f;
            return Clamp01(cx) * Clamp01(cy);
        }

        /// <summary>Coverage of a vertical line of width w at x = lx (no wrap).</summary>
        public float LineX(float x, float lx, float w) => Clamp01((w * 0.5f - System.Math.Abs(x - lx)) / PxX + 0.5f);
        public float LineY(float y, float ly, float w) => Clamp01((w * 0.5f - System.Math.Abs(y - ly)) / PxY + 0.5f);

        /// <summary>Coverage of vertical lines of width w repeating every <paramref name="period"/> metres
        /// starting at x = 0 (so a line straddles the tile edge and wraps).</summary>
        public float RepeatX(float x, float period, float w, float offset = 0f)
        {
            float d = Frac((x - offset) / period) * period;
            d = System.Math.Min(d, period - d);
            return Clamp01((w * 0.5f - d) / PxX + 0.5f);
        }

        public float RepeatY(float y, float period, float w, float offset = 0f)
        {
            float d = Frac((y - offset) / period) * period;
            d = System.Math.Min(d, period - d);
            return Clamp01((w * 0.5f - d) / PxY + 0.5f);
        }

        public static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
        public static float Frac(float v) => v - (float)System.Math.Floor(v);
        public static float Smooth(float e0, float e1, float v)
        {
            float t = Clamp01((v - e0) / (e1 - e0));
            return t * t * (3f - 2f * t);
        }
    }

    /// <summary>Rasterises one tile: shades every inner texel, derives normals from the height field and
    /// writes albedo / normal / mask into the atlas images, filling the padding by edge extension.</summary>
    internal static class TileRasterizer
    {
        internal delegate void ShadeFn(float x, float y, ref Sample s);

        /// <summary>Normal-map strength multiplier applied to metre-space slopes.</summary>
        public const float NormalStrength = 1.0f;

        /// <param name="weights">Optional full-resolution colour-channel weight planes (3 floats per atlas texel,
        /// interleaved), filled for this tile like the other maps (padding by edge extension).</param>
        public static void Paint(TextureSet set, StandardAtlasLayout layout, SurfaceKind kind, TileContext ctx, ShadeFn shade, bool wrapY, float[]? weights = null)
        {
            int n = ctx.N;
            var cr = new float[n * n]; var cg = new float[n * n]; var cb = new float[n * n];
            var h = new float[n * n]; var me = new float[n * n]; var ao = new float[n * n];
            var em = new float[n * n]; var sm = new float[n * n];
            var w0 = new float[n * n]; var w1 = new float[n * n]; var w2 = new float[n * n];
            for (int j = 0; j < n; j++)
            {
                float y = ctx.H - (j + 0.5f) * ctx.PxY;
                for (int i = 0; i < n; i++)
                {
                    float x = (i + 0.5f) * ctx.PxX;
                    var s = new Sample { Occlusion = 1f };
                    shade(x, y, ref s);
                    int k = j * n + i;
                    cr[k] = s.R; cg[k] = s.G; cb[k] = s.B; h[k] = s.Height;
                    me[k] = s.Metallic; ao[k] = s.Occlusion; em[k] = s.Emissive; sm[k] = s.Smoothness;
                    w0[k] = s.C0; w1[k] = s.C1; w2[k] = s.C2;
                }
            }

            // Normals (Sobel on the height field). X always wraps (facades repeat sideways); Y wraps
            // unless the tile is a one-off band (shopfront, entrance, trim).
            var nr = new byte[n * n]; var ng = new byte[n * n]; var nb = new byte[n * n];
            float invX = 1f / (8f * ctx.PxX), invY = 1f / (8f * ctx.PxY);
            for (int j = 0; j < n; j++)
            {
                int jm = j - 1, jp = j + 1;
                if (wrapY) { if (jm < 0) jm = n - 1; if (jp >= n) jp = 0; }
                else { if (jm < 0) jm = 0; if (jp >= n) jp = n - 1; }
                int rowM = jm * n, row0 = j * n, rowP = jp * n;
                for (int i = 0; i < n; i++)
                {
                    int im = i == 0 ? n - 1 : i - 1, ip = i == n - 1 ? 0 : i + 1;
                    float gx = (h[rowM + ip] + 2f * h[row0 + ip] + h[rowP + ip]) - (h[rowM + im] + 2f * h[row0 + im] + h[rowP + im]);
                    // "up" = towards row j-1 (image top); OpenGL convention: +Y (green) points up the tile.
                    float gy = (h[rowM + im] + 2f * h[rowM + i] + h[rowM + ip]) - (h[rowP + im] + 2f * h[rowP + i] + h[rowP + ip]);
                    int k = row0 + i;
                    if (gx == 0f && gy == 0f) { nr[k] = 128; ng[k] = 128; nb[k] = 255; continue; }
                    float nx = -gx * invX * NormalStrength, ny = -gy * invY * NormalStrength;
                    float inv = 1f / (float)System.Math.Sqrt(nx * nx + ny * ny + 1f);
                    nr[k] = QSigned(nx * inv); ng[k] = QSigned(ny * inv); nb[k] = QSigned(inv);
                }
            }

            var (tx, ty, ts) = layout.TilePixels(kind);
            int pad = StandardAtlasLayout.PaddingPixels;
            var A = set.Albedo.Pixels; var Nm = set.Normal.Pixels; var M = set.Mask.Pixels;
            int stride = set.Albedo.Width;
            for (int py = 0; py < ts; py++)
            {
                int sj = py - pad; if (sj < 0) sj = 0; else if (sj >= n) sj = n - 1;
                for (int px = 0; px < ts; px++)
                {
                    int si = px - pad; if (si < 0) si = 0; else if (si >= n) si = n - 1;
                    int k = sj * n + si;
                    int o = ((ty + py) * stride + tx + px) * 4;
                    A[o] = Q(cr[k]); A[o + 1] = Q(cg[k]); A[o + 2] = Q(cb[k]); A[o + 3] = 255;
                    Nm[o] = nr[k]; Nm[o + 1] = ng[k]; Nm[o + 2] = nb[k]; Nm[o + 3] = 255;
                    M[o] = Q(me[k]); M[o + 1] = Q(ao[k]); M[o + 2] = QFloor(em[k]); M[o + 3] = Q(sm[k]);
                    if (weights != null)
                    {
                        int wo = ((ty + py) * stride + tx + px) * 3;
                        weights[wo] = w0[k]; weights[wo + 1] = w1[k]; weights[wo + 2] = w2[k];
                    }
                }
            }
        }

        /// <summary>0..1 → 0..255, rounded.</summary>
        public static byte Q(float v)
        {
            int i = (int)(v * 255f + 0.5f);
            return (byte)(i < 0 ? 0 : (i > 255 ? 255 : i));
        }

        /// <summary>0..1 → 0..255, floored: only exactly 1.0 reaches 255 (used for the window mask).</summary>
        public static byte QFloor(float v)
        {
            if (!(v > 0f)) return 0;
            int i = (int)(v * 255f);
            return (byte)(i > 255 ? 255 : i);
        }

        /// <summary>-1..1 → 0..255 with 0 → 128 exactly (so flat = 128,128,255).</summary>
        public static byte QSigned(float v)
        {
            int i = (int)System.Math.Floor(v * 127.5f + 128f);
            return (byte)(i < 0 ? 0 : (i > 255 ? 255 : i));
        }
    }
}
