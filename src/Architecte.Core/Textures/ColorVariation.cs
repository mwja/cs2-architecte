using System;
using System.Collections.Generic;
using System.Globalization;

namespace Architecte.Core.Textures
{
    /// <summary>An sRGB colour (0..1 per channel), as the game's colour variation sets and colour pickers hold it.</summary>
    public readonly struct TintColor : IEquatable<TintColor>
    {
        public readonly float R, G, B;
        public TintColor(float r, float g, float b) { R = r; G = g; B = b; }

        public static TintColor FromHex(int rgb) => new TintColor(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f);
        internal static TintColor From(Col c) => new TintColor(c.R, c.G, c.B);

        public float this[int c] => c == 0 ? R : c == 1 ? G : B;
        public float Max => System.Math.Max(R, System.Math.Max(G, B));

        public TintColor Scale(float s) => new TintColor(Clamp01(R * s), Clamp01(G * s), Clamp01(B * s));
        public TintColor Scale(float r, float g, float b) => new TintColor(Clamp01(R * r), Clamp01(G * g), Clamp01(B * b));

        /// <summary>"#rrggbb" (lower case).</summary>
        public string ToHex() => "#" + Byte(R).ToString("x2", CultureInfo.InvariantCulture) + Byte(G).ToString("x2", CultureInfo.InvariantCulture) + Byte(B).ToString("x2", CultureInfo.InvariantCulture);

        /// <summary>Parses "#rrggbb" or "rrggbb".</summary>
        public static bool TryParseHex(string? s, out TintColor c)
        {
            c = default;
            if (s == null) return false;
            s = s.Trim();
            if (s.StartsWith("#", StringComparison.Ordinal)) s = s.Substring(1);
            if (s.Length != 6 || !int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return false;
            c = FromHex(v);
            return true;
        }

        public bool Equals(TintColor o) => Byte(R) == Byte(o.R) && Byte(G) == Byte(o.G) && Byte(B) == Byte(o.B);
        public override bool Equals(object? obj) => obj is TintColor o && Equals(o);
        public override int GetHashCode() => (Byte(R) << 16) | (Byte(G) << 8) | Byte(B);
        public override string ToString() => ToHex();

        private static int Byte(float v) { int i = (int)(v * 255f + 0.5f); return i < 0 ? 0 : i > 255 ? 255 : i; }
        private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
    }

    /// <summary>The three colours of one game colour variation set: channel 0 walls, 1 trim and frames, 2 roof.</summary>
    public sealed class TintSet
    {
        public const int Channels = 3;
        private readonly TintColor[] _c;

        public TintSet(TintColor wall, TintColor trim, TintColor roof) { _c = new[] { wall, trim, roof }; }

        public TintColor Wall => _c[0];
        public TintColor Trim => _c[1];
        public TintColor Roof => _c[2];
        public TintColor this[int channel] => _c[channel];

        public TintSet With(int channel, TintColor c)
        {
            var a = (TintColor[])_c.Clone();
            a[channel] = c;
            return new TintSet(a[0], a[1], a[2]);
        }

        public override string ToString() => $"wall {Wall} trim {Trim} roof {Roof}";
    }

    /// <summary>The game's colour variation for our atlases ("colour mask" pipeline), modelled in pure code.
    ///
    /// <para>The game tints a mesh that has ColorProperties per texel: <c>albedo_lin x mix(1, colour_i_lin, mask_i)</c>
    /// over the three channels of the _ControlMask (R, G, B = channel 0, 1, 2; colours converted to linear before they
    /// reach the shader, Game.Rendering.BatchDataSystem). We model the mix as
    /// <c>F = (1 - sum w_i) + sum w_i colour_i</c> (identical to sequential lerps where the channels don't overlap,
    /// i.e. everywhere except anti-aliased borders between two tinted surfaces).</para>
    ///
    /// <para>So that a design looks exactly as before with the theme's default colours, the albedo becomes "neutral":
    /// <c>neutral_lin = old_lin / F(default colours)</c>, computed with the control mask as the GPU will sample it
    /// (downsampled by <see cref="ControlDownsample"/>, then bilinear), so borders between tinted and untinted surfaces
    /// (brick and mortar, wall and window frame) don't get a halo. The default colour of a channel is the palette
    /// colour (walls Wall, trim TrimColor, roof RoofColor) brightened by a data-driven headroom factor (the 99.5th
    /// percentile of how much brighter than the palette colour that channel's texels get, capped at white), so the
    /// neutral albedo of a tinted surface sits around 0.85 and almost nothing clips.</para></summary>
    public static class ColorVariation
    {
        /// <summary>Control mask resolution divisor (atlas 1024 -> control 512).</summary>
        public const int ControlDownsample = 2;

        /// <summary>Percentile of the per-texel brightness ratio used for the default colour's headroom.</summary>
        private const float HeadroomPercentile = 0.995f;

        // ---------------------------------------------------------------- colour space

        public static float ToLinear(float srgb)
        {
            if (srgb <= 0.04045f) return srgb / 12.92f;
            return (float)System.Math.Pow((srgb + 0.055f) / 1.055f, 2.4);
        }

        public static float ToSrgb(float lin)
        {
            if (lin <= 0f) return 0f;
            if (lin <= 0.0031308f) return lin * 12.92f;
            return 1.055f * (float)System.Math.Pow(lin, 1.0 / 2.4) - 0.055f;
        }

        private static readonly float[] s_ByteToLinear = BuildLut();
        private static float[] BuildLut()
        {
            var t = new float[256];
            for (int i = 0; i < 256; i++) t[i] = ToLinear(i / 255f);
            return t;
        }

        private static byte LinearToByte(float lin)
        {
            if (!(lin > 0f)) return 0;
            if (lin >= 1f) return 255;
            int i = (int)(ToSrgb(lin) * 255f + 0.5f);
            return (byte)(i > 255 ? 255 : i);
        }

        // ---------------------------------------------------------------- generation

        /// <summary>Turns a legacy-painted set (Albedo = final colours) plus the full-resolution channel weights into
        /// the colour-variation form: Control (RGB weights, A 255, 1/<see cref="ControlDownsample"/> resolution),
        /// DefaultTints and a neutral Albedo. LegacyAlbedo keeps the original.</summary>
        internal static void Build(TextureSet set, float[] weights, ThemePalette p)
        {
            var albedo = set.Albedo;
            int w = albedo.Width, h = albedo.Height;
            var refs = new[] { TintColor.From(p.Wall), TintColor.From(p.TrimColor), TintColor.From(p.RoofColor) };
            var defaults = new TintColor[3];
            for (int ch = 0; ch < 3; ch++) defaults[ch] = refs[ch].Scale(Headroom(albedo.Pixels, weights, ch, refs[ch]));
            var tints = new TintSet(defaults[0], defaults[1], defaults[2]);

            var control = Downsample(weights, w, h, ControlDownsample);
            var sampled = SampleControl(control, w, h);
            var neutral = new TextureImage(w, h);
            var src = albedo.Pixels; var dst = neutral.Pixels;
            var lin = LinearTints(tints);
            for (int i = 0, k = 0; i < src.Length; i += 4, k += 3)
            {
                float w0 = sampled[k], w1 = sampled[k + 1], w2 = sampled[k + 2];
                float rest = 1f - w0 - w1 - w2;
                for (int c = 0; c < 3; c++)
                {
                    float f = rest + w0 * lin[0, c] + w1 * lin[1, c] + w2 * lin[2, c];
                    float a = s_ByteToLinear[src[i + c]];
                    dst[i + c] = f > 1e-6f ? LinearToByte(a / f) : (byte)255;
                }
                dst[i + 3] = src[i + 3];
            }
            set.LegacyAlbedo = albedo;
            set.Albedo = neutral;
            set.Control = control;
            set.DefaultTints = tints;
        }

        /// <summary>Headroom factor of one channel: the 99.5th percentile of max_c(albedo_c / ref_c) over the texels
        /// fully in that channel, at least 1 and at most what keeps the colour at or below white.</summary>
        private static float Headroom(byte[] px, float[] weights, int ch, TintColor reference)
        {
            float cap = reference.Max > 0f ? 1f / reference.Max : 1f;
            var hist = new int[512]; // ratio 0..4 in 1/128 steps
            int n = 0;
            for (int i = 0, k = 0; i < px.Length; i += 4, k += 3)
            {
                if (weights[k + ch] < 0.99f) continue;
                float r = 0f;
                for (int c = 0; c < 3; c++)
                {
                    float rc = reference[c];
                    if (rc > 0.02f) r = System.Math.Max(r, px[i + c] / 255f / rc);
                }
                int b = (int)(r * 128f); if (b > 511) b = 511;
                hist[b]++; n++;
            }
            if (n == 0) return 1f;
            int target = (int)(n * HeadroomPercentile), acc = 0, bin = 0;
            for (; bin < 512; bin++) { acc += hist[bin]; if (acc > target) break; }
            float s = (bin + 1) / 128f;
            return s < 1f ? 1f : s > cap ? cap : s;
        }

        private static float[,] LinearTints(TintSet t)
        {
            var lin = new float[3, 3];
            for (int ch = 0; ch < 3; ch++)
                for (int c = 0; c < 3; c++)
                    lin[ch, c] = ToLinear(t[ch][c]);
            return lin;
        }

        /// <summary>Box-downsampled control mask: RGB = channel weights 0..255, A = 255.</summary>
        internal static TextureImage Downsample(float[] weights, int w, int h, int f)
        {
            int cw = w / f, chh = h / f;
            var o = new TextureImage(cw, chh);
            var px = o.Pixels;
            float inv = 1f / (f * f);
            for (int y = 0; y < chh; y++)
                for (int x = 0; x < cw; x++)
                {
                    float a = 0f, b = 0f, c = 0f;
                    for (int dy = 0; dy < f; dy++)
                        for (int dx = 0; dx < f; dx++)
                        {
                            int k = ((y * f + dy) * w + x * f + dx) * 3;
                            a += weights[k]; b += weights[k + 1]; c += weights[k + 2];
                        }
                    int o4 = (y * cw + x) * 4;
                    px[o4] = TileRasterizer.Q(a * inv); px[o4 + 1] = TileRasterizer.Q(b * inv); px[o4 + 2] = TileRasterizer.Q(c * inv); px[o4 + 3] = 255;
                }
            return o;
        }

        /// <summary>The control mask as the GPU samples it at every texel centre of a w x h image (bilinear,
        /// clamped at the edges): 3 floats (channel weights 0..1) per texel.</summary>
        public static float[] SampleControl(TextureImage control, int w, int h)
        {
            int cw = control.Width, chh = control.Height;
            var px = control.Pixels;
            var o = new float[w * h * 3];
            float sx = (float)cw / w, sy = (float)chh / h;
            for (int y = 0; y < h; y++)
            {
                float v = (y + 0.5f) * sy - 0.5f;
                int y0 = (int)System.Math.Floor(v); float ty = v - y0;
                int ya = Clamp(y0, chh), yb = Clamp(y0 + 1, chh);
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) * sx - 0.5f;
                    int x0 = (int)System.Math.Floor(u); float tx = u - x0;
                    int xa = Clamp(x0, cw), xb = Clamp(x0 + 1, cw);
                    int k = (y * w + x) * 3;
                    for (int c = 0; c < 3; c++)
                    {
                        float p00 = px[(ya * cw + xa) * 4 + c], p10 = px[(ya * cw + xb) * 4 + c];
                        float p01 = px[(yb * cw + xa) * 4 + c], p11 = px[(yb * cw + xb) * 4 + c];
                        float top = p00 + (p10 - p00) * tx, bot = p01 + (p11 - p01) * tx;
                        o[k + c] = (top + (bot - top) * ty) / 255f;
                    }
                }
            }
            return o;
        }

        private static int Clamp(int i, int n) => i < 0 ? 0 : i >= n ? n - 1 : i;

        /// <summary>What the game shows for a neutral albedo, its control mask and one colour set (the shader model of
        /// this class): a new sRGB albedo image. Used by the preview renderer and the tests.</summary>
        public static TextureImage Apply(TextureImage neutral, TextureImage control, TintSet tints)
        {
            int w = neutral.Width, h = neutral.Height;
            var sampled = SampleControl(control, w, h);
            var lin = LinearTints(tints);
            var o = new TextureImage(w, h);
            var src = neutral.Pixels; var dst = o.Pixels;
            for (int i = 0, k = 0; i < src.Length; i += 4, k += 3)
            {
                float w0 = sampled[k], w1 = sampled[k + 1], w2 = sampled[k + 2];
                float rest = 1f - w0 - w1 - w2;
                for (int c = 0; c < 3; c++)
                {
                    float f = rest + w0 * lin[0, c] + w1 * lin[1, c] + w2 * lin[2, c];
                    dst[i + c] = LinearToByte(s_ByteToLinear[src[i + c]] * f);
                }
                dst[i + 3] = src[i + 3];
            }
            return o;
        }

        // ---------------------------------------------------------------- variation sets

        /// <summary>Hue, saturation and value jitter (percent, the game's ColorProperties.m_VariationRanges) per
        /// variety. Off = none: every building shows exactly the design's colours.</summary>
        public static (int Hue, int Saturation, int Value) Ranges(ColorVariety v)
        {
            switch (v)
            {
                case ColorVariety.Subtle: return (1, 4, 4);
                case ColorVariety.Varied: return (2, 8, 8);
                default: return (0, 0, 0);
            }
        }

        /// <summary>The variation sets of a design: the first is always <paramref name="design"/> (its default or
        /// picked colours). Off = that one set. Subtle adds four close sets (walls a little lighter, darker, warmer,
        /// cooler; roof lighter/darker). Varied adds those plus theme-family palettes (paint colours for plaster,
        /// shades for brick, stone and concrete) and alternative trim colours.</summary>
        public static IReadOnlyList<TintSet> VariationSets(TintSet design, ColorVariety variety, string themeId)
        {
            var list = new List<TintSet> { design };
            if (variety == ColorVariety.Off) return list;
            var w = design.Wall; var t = design.Trim; var r = design.Roof;
            list.Add(new TintSet(w.Scale(1.06f), t, r.Scale(0.95f)));
            list.Add(new TintSet(w.Scale(0.93f), t, r.Scale(1.05f)));
            list.Add(new TintSet(w.Scale(1.03f, 1f, 0.95f), t, r));
            list.Add(new TintSet(w.Scale(0.97f, 1f, 1.04f), t, r.Scale(0.97f)));
            if (variety != ColorVariety.Varied) return list;

            var trims = new[] { t, t.Scale(1.08f), new TintColor(t.R * 0.6f + 0.36f, t.G * 0.6f + 0.36f, t.B * 0.6f + 0.36f), t.Scale(0.8f) };
            int ti = 0;
            foreach (var wall in WallPalette(themeId, w))
                list.Add(new TintSet(wall, trims[ti++ % trims.Length], ti % 2 == 0 ? r : r.Scale(0.92f)));
            return list;
        }

        /// <summary>Extra wall colours of the "varied" variety, relative to the default wall colour where the material
        /// has its own colour (brick, stone, concrete) and as paint colours for plaster.</summary>
        private static IEnumerable<TintColor> WallPalette(string themeId, TintColor w)
        {
            switch (themeId)
            {
                case ProceduralTextureThemes.Vanilla:
                    // render paint: cream, white, pale yellow, light grey, sand, pale salmon, pale sage
                    foreach (var hex in new[] { 0xEDE3CC, 0xF2F0EA, 0xF0E2A8, 0xD8D8D2, 0xE2CDA6, 0xEBC6AE, 0xCFD6BE })
                        yield return ScaleLike(TintColor.FromHex(hex), w);
                    break;
                case ProceduralTextureThemes.MetroTerrace:
                    foreach (var hex in new[] { 0xE6D7BF, 0xD9D2C6, 0xE8CDB0, 0xCDC4B6 })
                        yield return ScaleLike(TintColor.FromHex(hex), w);
                    break;
                default:
                    // material with its own colour: shades and slight warm/cool shifts of it
                    yield return w.Scale(1.12f);
                    yield return w.Scale(0.86f);
                    yield return w.Scale(1.08f, 1.0f, 0.9f);
                    yield return w.Scale(0.92f, 0.98f, 1.06f);
                    yield return w.Scale(1.05f, 0.96f, 0.92f);
                    break;
            }
        }

        /// <summary>A paint colour brought to the default wall colour's brightness (the default carries the theme's
        /// headroom), so swapping paint doesn't make a design much lighter or darker.</summary>
        private static TintColor ScaleLike(TintColor paint, TintColor reference)
        {
            float lp = paint.R * 0.299f + paint.G * 0.587f + paint.B * 0.114f;
            float lr = reference.R * 0.299f + reference.G * 0.587f + reference.B * 0.114f;
            return lp > 0f ? paint.Scale(lr / lp) : paint;
        }
    }

    /// <summary>Per-design colour variety (style option <see cref="Styles.DesignColors.VarietyOptionKey"/>).</summary>
    public enum ColorVariety { Off, Subtle, Varied }
}
