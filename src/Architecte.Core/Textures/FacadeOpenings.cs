using System.Collections.Generic;

namespace Architecte.Core.Textures
{
    /// <summary>Rectangle in tile coordinates: s across the tile (0 = left edge seen from outside), t up the tile
    /// (0 = bottom), both 0..1 of the tile's nominal world size (<see cref="IAtlasLayout.TileWorldSize"/>).</summary>
    public readonly struct TileRect
    {
        public readonly float S0, T0, S1, T1;
        public TileRect(float s0, float t0, float s1, float t1) { S0 = s0; T0 = t0; S1 = s1; T1 = t1; }
        public float Width => S1 - S0;
        public float Height => T1 - T0;
        public override string ToString() => $"[{S0:0.###},{T0:0.###}]-[{S1:0.###},{T1:0.###}]";
    }

    /// <summary>What sits in front of / around an opening (built as geometry at LOD0).</summary>
    public enum OpeningExtra : byte
    {
        None = 0,
        /// <summary>Juliet balcony: slab under the French window plus a solid balustrade (hides the painted railing).</summary>
        Balcony = 1,
        /// <summary>Timber planter box under the window (front face shows the painted planter).</summary>
        Planter = 2,
        /// <summary>Canopy over a door.</summary>
        Canopy = 3,
    }

    /// <summary>One opening painted into a facade tile, so the mesher can recess it and put the glass on the
    /// window submesh. Everything comes from the same numbers the texture painter uses (<see cref="SurfacePainter"/>
    /// reads the shared constants below), so the geometry lines up with the painted frames exactly.</summary>
    public sealed class TileOpening
    {
        /// <summary>The opening (outer edge of the frame).</summary>
        public TileRect Rect;
        /// <summary>Glass panes (between frame and bars), inside <see cref="Rect"/>.</summary>
        public List<TileRect> Panes = new List<TileRect>();
        /// <summary>Recess of the frame plane behind the wall face, metres.</summary>
        public float Depth;
        /// <summary>A protruding sill: the painted sill band [Rect.S0 - SillOverhang, Rect.S1 + SillOverhang] x
        /// [Rect.T0 - SillHeight, Rect.T0] is extruded <see cref="SillProjection"/> metres.</summary>
        public bool Sill;
        public float SillProjection = 0.06f, SillHeightMetres = 0.06f, SillOverhangMetres = 0.06f;
        public OpeningExtra Extra;
        /// <summary>Tile region of the extra element's front face (balcony slab, planter box, canopy).</summary>
        public TileRect ExtraRect;
        /// <summary>Projection of the extra element from the wall, metres.</summary>
        public float ExtraDepth;
        /// <summary>Balcony balustrade height above the slab, metres.</summary>
        public float BalustradeHeight;
        /// <summary>Tile region the balustrade panels show: the painted railing over the window, so the panel reads
        /// as a glass balustrade with balusters.</summary>
        public TileRect BalustradeRect;
        /// <summary>True for a door: the opening reaches (nearly) the floor; no bottom reveal face is needed
        /// when it starts at t = 0.</summary>
        public bool Door;
        /// <summary>The extra spans the whole bay and joins its neighbours (continuous balcony): end caps only at the
        /// ends of the face.</summary>
        public bool Continuous;
    }

    /// <summary>Per-theme opening geometry of the facade tiles (WallWindowed, WallWindowedAlt, Shopfront, Entrance,
    /// CurtainWall). Null for tiles without openings.</summary>
    public sealed class FacadeOpenings
    {
        // Shared with SurfacePainter (keep the painter on these constants).
        public const float ShopPilaster = 0.18f, ShopGlassBottom = 0.4f, ShopGlassTop = 3.4f, ShopTransom = 2.95f;
        public const float ShopFrame = 0.06f, ShopFrameTop = 0.08f, ShopBar = 0.06f;
        public const float DoorBottom = 0.15f, DoorTransom = 2.55f, DoorTop = 2.95f, DoorHalfWidth = 1.0f;
        public const float DoorFrameSide = 0.09f, DoorFrameBottom = 0.12f, DoorFrameTop = 0.08f, DoorMullion = 0.12f, DoorTransomBar = 0.1f;
        public const float CanopyBottom = 3.02f, CanopyTop = 3.22f, CanopyInset = 0.55f;
        public const float CurtainSpandrelTop = 0.9f, CurtainMullion = 0.07f, CurtainMidMullion = 0.05f, CurtainTransom = 0.10f, CurtainSpandrelBar = 0.06f;

        /// <summary>Recess depths (metres): deeper than the painted reveal so they read from the game camera.</summary>
        public const float WindowDepth = 0.2f, ShopDepth = 0.28f, DoorDepth = 0.45f;

        private readonly TileOpening?[] _byKind = new TileOpening?[16];

        public string ThemeId { get; }

        private FacadeOpenings(string themeId) { ThemeId = themeId; }

        public TileOpening? this[SurfaceKind kind] => (int)kind < _byKind.Length ? _byKind[(int)kind] : null;

        private static readonly Dictionary<string, FacadeOpenings> Cache = new Dictionary<string, FacadeOpenings>();

        /// <summary>Openings for a texture theme (cached; unknown themes fall back to vanilla).</summary>
        public static FacadeOpenings ForTheme(string? themeId)
        {
            var id = themeId ?? ProceduralTextureThemes.Vanilla;
            lock (Cache)
            {
                if (Cache.TryGetValue(id, out var cached)) return cached;
                ThemePalette p;
                try { p = ProceduralTextureThemes.PaletteFor(id); }
                catch (System.ArgumentException) { p = ThemePalette.Vanilla(); }
                var o = Build(id, p, new StandardAtlasLayout(256));
                Cache[id] = o;
                return o;
            }
        }

        private static FacadeOpenings Build(string id, ThemePalette p, StandardAtlasLayout atlas)
        {
            var o = new FacadeOpenings(id);
            var ww = atlas.TileWorldSize(SurfaceKind.WallWindowed);
            o._byKind[(int)SurfaceKind.WallWindowed] = Window(p.Main, ww.X, ww.Y, p.Sills);

            var wa = atlas.TileWorldSize(SurfaceKind.WallWindowedAlt);
            var alt = Window(p.Alt, wa.X, wa.Y, p.AltKind == AltWindowKind.ArchedTall && p.Sills);
            float ax0 = wa.X * 0.5f - p.Alt.Width * 0.5f, ax1 = wa.X * 0.5f + p.Alt.Width * 0.5f, ay0 = p.Alt.Sill;
            switch (p.AltKind)
            {
                case AltWindowKind.JulietBalcony:
                    // Painted slab: [x0 - 0.15, x1 + 0.15] x [y0 - 0.09, y0]; railing up to y0 + 1.0.
                    alt.Extra = OpeningExtra.Balcony;
                    alt.ExtraRect = Rect(ax0 - 0.15f, ay0 - 0.09f, ax1 + 0.15f, ay0, wa.X, wa.Y);
                    alt.ExtraDepth = p.BalconyDepth;
                    alt.BalustradeHeight = 1.1f; // covers the painted railing (top rail at 1.0 + 0.02)
                    alt.BalustradeRect = Rect(ax0 - 0.13f, ay0, ax1 + 0.13f, ay0 + 1.05f, wa.X, wa.Y);
                    if (p.BalconyFullBay)
                    {
                        // whole-bay slab [0, W] x [y0 - 0.12, y0], railing over the whole tile
                        alt.Continuous = true;
                        alt.ExtraRect = Rect(0f, ay0 - 0.12f, wa.X, ay0, wa.X, wa.Y);
                        alt.BalustradeRect = Rect(0f, ay0, wa.X, ay0 + 1.05f, wa.X, wa.Y);
                    }
                    break;
                case AltWindowKind.PlanterTerrace:
                    // Painted planter box: [x0 - 0.12, x1 + 0.12] x [y0 - 0.05, y0 + 0.42].
                    alt.Extra = OpeningExtra.Planter;
                    alt.ExtraRect = Rect(ax0 - 0.12f, ay0 - 0.05f, ax1 + 0.12f, ay0 + 0.42f, wa.X, wa.Y);
                    alt.ExtraDepth = 0.45f;
                    break;
            }
            o._byKind[(int)SurfaceKind.WallWindowedAlt] = alt;

            var sf = atlas.TileWorldSize(SurfaceKind.Shopfront);
            o._byKind[(int)SurfaceKind.Shopfront] = Shopfront(sf.X, sf.Y);
            var en = atlas.TileWorldSize(SurfaceKind.Entrance);
            o._byKind[(int)SurfaceKind.Entrance] = Entrance(en.X, en.Y);
            var cw = atlas.TileWorldSize(SurfaceKind.CurtainWall);
            o._byKind[(int)SurfaceKind.CurtainWall] = Curtain(cw.X, cw.Y);
            return o;
        }

        private static TileRect Rect(float x0, float y0, float x1, float y1, float w, float h) => new TileRect(x0 / w, y0 / h, x1 / w, y1 / h);

        /// <summary>Same layout as SurfacePainter.Window: bay centred, frame inset, bars centred on column lines,
        /// transom bar centred TransomFromTop below the head.</summary>
        private static TileOpening Window(WindowSpec w, float tw, float th, bool sill)
        {
            float cx = tw * 0.5f;
            float x0 = cx - w.Width * 0.5f, x1 = cx + w.Width * 0.5f, y0 = w.Sill, y1 = y0 + w.Height;
            var o = new TileOpening { Rect = Rect(x0, y0, x1, y1, tw, th), Depth = WindowDepth, Sill = sill };
            float fw = w.FrameWidth, hb = w.BarWidth * 0.5f;
            int cols = System.Math.Max(1, w.Columns);
            float colW = w.Width / cols;
            var rows = new List<(float a, float b)>();
            if (w.TransomFromTop > 0f)
            {
                float ty = y1 - w.TransomFromTop;
                rows.Add((y0 + fw, ty - hb));
                rows.Add((ty + hb, y1 - fw));
            }
            else rows.Add((y0 + fw, y1 - fw));
            for (var c = 0; c < cols; c++)
            {
                float a = c == 0 ? x0 + fw : x0 + c * colW + hb;
                float b = c == cols - 1 ? x1 - fw : x0 + (c + 1) * colW - hb;
                foreach (var (ra, rb) in rows)
                    if (b - a > 0.02f && rb - ra > 0.02f) o.Panes.Add(Rect(a, ra, b, rb, tw, th));
            }
            return o;
        }

        private static TileOpening Shopfront(float W, float H)
        {
            float x0 = ShopPilaster, x1 = W - ShopPilaster, y0 = ShopGlassBottom, y1 = ShopGlassTop;
            var o = new TileOpening { Rect = Rect(x0, y0, x1, y1, W, H), Depth = ShopDepth };
            float mid = W * 0.5f, hb = ShopBar * 0.5f;
            float[] xs = { x0 + ShopFrame, mid - hb, mid + hb, x1 - ShopFrame };
            float[] ys = { y0 + ShopFrame, ShopTransom - hb, ShopTransom + hb, y1 - ShopFrameTop };
            for (var r = 0; r < 2; r++)
                for (var c = 0; c < 2; c++)
                    o.Panes.Add(Rect(xs[c * 2], ys[r * 2], xs[c * 2 + 1], ys[r * 2 + 1], W, H));
            return o;
        }

        private static TileOpening Entrance(float W, float H)
        {
            float cx = W * 0.5f, x0 = cx - DoorHalfWidth, x1 = cx + DoorHalfWidth;
            var o = new TileOpening
            {
                Rect = Rect(x0, DoorBottom, x1, DoorTop, W, H), Depth = DoorDepth, Door = true,
                Extra = OpeningExtra.Canopy, ExtraRect = Rect(CanopyInset, CanopyBottom, W - CanopyInset, CanopyTop, W, H), ExtraDepth = 1.0f,
            };
            float hm = DoorMullion * 0.5f, ht = DoorTransomBar * 0.5f;
            float l0 = x0 + DoorFrameSide, r1 = x1 - DoorFrameSide, b0 = DoorBottom + DoorFrameBottom, t1 = DoorTop - DoorFrameTop;
            o.Panes.Add(Rect(l0, b0, cx - hm, DoorTransom - ht, W, H));
            o.Panes.Add(Rect(cx + hm, b0, r1, DoorTransom - ht, W, H));
            // The painted mullion runs through the transom light too.
            o.Panes.Add(Rect(l0, DoorTransom + ht, cx - hm, t1, W, H));
            o.Panes.Add(Rect(cx + hm, DoorTransom + ht, r1, t1, W, H));
            return o;
        }

        /// <summary>Curtain wall: no recess (Depth 0), vision glass above the spandrel, two lights per bay.</summary>
        private static TileOpening Curtain(float W, float H)
        {
            var o = new TileOpening { Rect = new TileRect(0f, 0f, 1f, 1f), Depth = 0f };
            float half = W * 0.5f, hm = CurtainMullion * 0.5f, hmm = CurtainMidMullion * 0.5f;
            float b = CurtainSpandrelTop + CurtainSpandrelBar * 0.5f, t = H - CurtainTransom * 0.5f;
            o.Panes.Add(Rect(hm, b, half - hmm, t, W, H));
            o.Panes.Add(Rect(half + hmm, b, W - hm, t, W, H));
            return o;
        }
    }
}
