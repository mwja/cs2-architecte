using System;

namespace Architecte.Core.Textures
{
    /// <summary>Paints the content of every <see cref="SurfaceKind"/> tile for one theme. Coordinates are
    /// metres inside the tile: x from the left edge, y UP from the bottom edge (matches UV t), so the
    /// geometry below reads like an elevation drawing. Every periodic feature (joints, bricks, noise)
    /// is laid out so that the tile repeats seamlessly in x (and in y where the tile repeats).</summary>
    internal sealed class SurfacePainter
    {
        // Noise salts (arbitrary distinct constants).
        private const uint SPlaster1 = 0x1A2B3C01, SPlaster2 = 0x1A2B3C02, SPlaster3 = 0x1A2B3C03;
        private const uint SBrick = 0x2B3C4D01, SBrickN = 0x2B3C4D02, SStone = 0x3C4D5E01, SStoneN = 0x3C4D5E02;
        private const uint SBoard = 0x4D5E6F01, SBoardN = 0x4D5E6F02, SStreak = 0x5E6F7001, SGlass = 0x6F708101;
        private const uint SWindow = 0x70819201, SLeaf = 0x8192A301, SGravel = 0x92A3B401, SStain = 0xA3B4C501;
        private const uint SGrain = 0xB4C5D601, SPaver = 0xC5D6E701, SGrass = 0xD6E7F801, SShrub = 0xE7F80901;
        private const uint STile = 0xF8091A01, SMoss = 0x091A2B01, STrim = 0x1A2B3C11;

        private const float GlassRecess = -0.10f;
        private const float FrameRecess = -0.05f;

        private readonly ThemePalette P;
        private readonly TileContext C;

        public SurfacePainter(ThemePalette palette, TileContext ctx) { P = palette; C = ctx; }

        /// <summary>The shading function for a tile and whether its content repeats vertically.</summary>
        public TileRasterizer.ShadeFn For(SurfaceKind kind, out bool wrapY)
        {
            wrapY = true;
            switch (kind)
            {
                case SurfaceKind.WallPlain: return WallPlain;
                case SurfaceKind.WallWindowed: return WallWindowed;
                case SurfaceKind.WallWindowedAlt: return WallWindowedAlt;
                case SurfaceKind.Shopfront:
                    wrapY = false;
                    return P.Shop == ShopfrontKind.Historic ? ShopfrontHistoric : P.Shop == ShopfrontKind.Lobby ? (TileRasterizer.ShadeFn)ShopfrontLobby : Shopfront;
                case SurfaceKind.Entrance: wrapY = false; return Entrance;
                case SurfaceKind.CurtainWall: return CurtainWall;
                case SurfaceKind.Roof: return P.Roof == RoofKind.Gravel ? (TileRasterizer.ShadeFn)RoofGravel : RoofMembrane;
                case SurfaceKind.RoofPitched: return RoofPitched;
                case SurfaceKind.Trim: wrapY = false; return Trim;
                case SurfaceKind.Paving: return Paving;
                case SurfaceKind.Asphalt: return Asphalt;
                case SurfaceKind.Grass: return Grass;
                case SurfaceKind.Mechanical: return Mechanical;
                case SurfaceKind.FarFacade: return FarFacade;
                case SurfaceKind.Driveway: return Driveway;
                case SurfaceKind.ParkingBay: return ParkingBay;
                default: return (float x, float y, ref Sample s) => { s = Sample.Make(new Col(0.5f, 0.5f, 0.5f), 0f, 0f, 0.25f); };
            }
        }

        private static float Clamp01(float v) => TileContext.Clamp01(v);
        private static float Frac(float v) => TileContext.Frac(v);
        private static int Floor(float v) => (int)System.Math.Floor(v);

        // ------------------------------------------------------------------ wall materials

        /// <summary>Wall material at (x, y) in colour channel <paramref name="ch"/> (-1 = untinted). Brick mortar is
        /// always untinted (a light grey mortar can't be a multiple of a brick colour).</summary>
        private Sample WallAt(float x, float y, WallMaterial m, Col baseColor, int ch)
        {
            switch (m)
            {
                case WallMaterial.Brick: return Brick(x, y, baseColor, ch);
                case WallMaterial.StonePanels: return StonePanels(x, y, baseColor).In(ch);
                case WallMaterial.BoardConcrete: return BoardConcrete(x, y, baseColor).In(ch);
                case WallMaterial.SmoothConcrete: return SmoothConcrete(x, y, baseColor).In(ch);
                case WallMaterial.Ashlar: return Ashlar(x, y, baseColor, false).In(ch);
                case WallMaterial.Rusticated: return Ashlar(x, y, baseColor, true).In(ch);
                case WallMaterial.Clapboard: return Clapboard(x, y, baseColor).In(ch);
                default: return Plaster(x, y, baseColor).In(ch);
            }
        }

        /// <summary>Colour channels (game colour variation): 0 = walls, 1 = trim and window frames, 2 = roof.</summary>
        internal const int ChWall = 0, ChTrim = 1, ChRoof = 2, ChNone = -1;

        /// <summary>The ground floor is tinted with the walls only when it is the same material as the upper floors
        /// (a brick base under plaster keeps its own colour).</summary>
        private int GroundCh => P.GroundWall == P.UpperWall ? ChWall : ChNone;

        private Sample UpperWall(float x, float y) => WallAt(x, y, P.UpperWall, P.Wall, ChWall);
        private Sample GroundWall(float x, float y) => WallAt(x, y, P.GroundWall, P.Ground, GroundCh);

        private Sample Plaster(float x, float y, Col c)
        {
            float low = C.Fbm(x, y, 1.2f, 3, SPlaster1);
            float mid = C.Fbm(x, y, 0.25f, 2, SPlaster2);
            float grain = C.Value(x, y, 0.012f, SPlaster3);
            float f = 1f + P.WallVariation * (low * 0.8f + mid * 0.4f) + grain * 0.015f;
            return Sample.Make(c * f, mid * 0.0015f + grain * 0.0004f, 0f, 0.12f);
        }

        private Sample Brick(float x, float y, Col c, int ch)
        {
            int rows = System.Math.Max(2, (int)(C.H / 0.075f / 2f + 0.5f) * 2);
            int cols = System.Math.Max(1, (int)(C.W / 0.225f + 0.5f));
            float bh = C.H / rows, bw = C.W / cols;
            float fy = y / bh; int row = Floor(fy); float ly = (fy - row) * bh;
            float off = (row & 1) == 1 ? bw * 0.5f : 0f;
            int colsHere = cols;
            if (P.CommonBond && row % 6 == 0)
            {
                // header course: half-length brick ends, offset by a quarter
                bw *= 0.5f; colsHere = cols * 2; off = bw * 0.5f;
            }
            float fx = (x + off) / bw; int col = Floor(fx); float lx = (fx - col) * bw;
            uint hb = Noise.Hash(Noise.Wrap(col, colsHere), Noise.Wrap(row, rows), C.Seed ^ SBrick);
            const float mortar = 0.011f;
            float dx = System.Math.Min(lx, bw - lx), dy = System.Math.Min(ly, bh - ly);
            float inBrick = Clamp01((dx - mortar * 0.5f) / C.PxX + 0.5f) * Clamp01((dy - mortar * 0.5f) / C.PxY + 0.5f);
            float tone = 0.86f + 0.22f * Noise.To01(hb);
            if ((hb & 15u) == 0u) tone *= 0.78f;           // occasional dark clinker
            float warm = (Noise.To01(Noise.Mix(hb)) - 0.5f) * 0.06f;
            float n = C.Fbm(x, y, 0.05f, 2, SBrickN);
            var bc = new Col(c.R * (1f + warm), c.G, c.B * (1f - warm)) * (tone * (1f + 0.04f * n));
            var brick = Sample.Make(bc, 0.0008f * n, 0f, 0.18f).In(ch);
            var mortarS = Sample.Make(P.Mortar * (0.95f + 0.05f * n), -0.006f, 0f, 0.08f, 0f, 0.85f);
            Sample.Over(ref mortarS, brick, inBrick);
            return mortarS;
        }

        private Sample StonePanels(float x, float y, Col c)
        {
            int cols = TileContext.Period(C.W, 1.5f), rows = TileContext.Period(C.H, 1.6f);
            float pw = C.W / cols, ph = C.H / rows;
            uint hs = Noise.Hash(Noise.Wrap(Floor(x / pw), cols), Noise.Wrap(Floor(y / ph), rows), C.Seed ^ SStone);
            float tone = 1f + (Noise.To01(hs) - 0.5f) * 0.07f;
            float grain = C.Fbm(x, y, 0.06f, 2, SStoneN);
            float speck = C.Value(x, y, 0.01f, SStoneN + 1);
            float low = C.Fbm(x, y, 1.5f, 2, SStoneN + 2);
            var slab = Sample.Make(c * (tone * (1f + 0.025f * grain + 0.02f * speck + P.WallVariation * 0.6f * low)), 0.0005f * grain, 0f, 0.3f);
            float joint = System.Math.Max(C.RepeatX(x, pw, 0.012f), C.RepeatY(y, ph, 0.012f));
            if (joint > 0f) Sample.Over(ref slab, Sample.Make(c * 0.62f, -0.005f, 0f, 0.1f, 0f, 0.8f), joint);
            return slab;
        }

        private Sample BoardConcrete(float x, float y, Col c)
        {
            int boards = TileContext.Period(C.H, 0.15f);
            float bh = C.H / boards;
            uint hb = Noise.Hash(0, Noise.Wrap(Floor(y / bh), boards), C.Seed ^ SBoard);
            float tone = 1f + (Noise.To01(hb) - 0.5f) * 0.06f;
            float grainX = C.FbmXY(x, y, 0.6f, 0.025f, 2, SBoardN);
            float low = C.Fbm(x, y, 1.0f, 3, SBoardN + 1);
            float speck = C.Value(x, y, 0.012f, SBoardN + 2);
            var s = Sample.Make(c * (tone * (1f + 0.025f * grainX + P.WallVariation * low + 0.015f * speck)), 0.0008f * grainX, 0f, 0.2f);
            float seam = C.RepeatY(y, bh, 0.006f);
            if (seam > 0f) Sample.Over(ref s, Sample.Make(c * 0.88f, -0.0015f, 0f, 0.15f, 0f, 0.92f), seam);
            // tie holes on a 0.6 m x ~0.8 m grid
            int hc = TileContext.Period(C.W, 0.6f), hr = TileContext.Period(C.H, 0.8f);
            float cw = C.W / hc, chh = C.H / hr;
            float hx = (Frac(x / cw) - 0.5f) * cw, hy = (Frac(y / chh) - 0.5f) * chh;
            float d = (float)System.Math.Sqrt(hx * hx + hy * hy);
            float hole = Clamp01((0.014f - d) / C.PxX + 0.5f);
            if (hole > 0f) Sample.Over(ref s, Sample.Make(c * 0.55f, -0.006f, 0f, 0.1f, 0f, 0.7f), hole);
            return s;
        }

        /// <summary>Fair-faced (smooth) concrete: large formwork panels, faint joints, tie holes along the panel edges.</summary>
        private Sample SmoothConcrete(float x, float y, Col c)
        {
            int cols = TileContext.Period(C.W, 1.5f), rows = TileContext.Period(C.H, 1.6f);
            float pw = C.W / cols, ph = C.H / rows;
            uint hp = Noise.Hash(Noise.Wrap(Floor(x / pw), cols), Noise.Wrap(Floor(y / ph), rows), C.Seed ^ SStone);
            float tone = 1f + (Noise.To01(hp) - 0.5f) * 0.05f;
            float low = C.Fbm(x, y, 1.2f, 3, SPlaster1);
            float speck = C.Value(x, y, 0.01f, SPlaster3);
            var s = Sample.Make(c * (tone * (1f + P.WallVariation * low + 0.012f * speck)), 0.0004f * speck, 0f, 0.22f);
            float joint = System.Math.Max(C.RepeatX(x, pw, 0.007f), C.RepeatY(y, ph, 0.007f));
            if (joint > 0f) Sample.Over(ref s, Sample.Make(c * 0.8f, -0.003f, 0f, 0.15f, 0f, 0.9f), joint);
            // tie holes 0.12 m inside each panel edge, every 0.5 m
            int hc = TileContext.Period(C.W, 0.5f);
            float hcw = C.W / hc;
            float hx = (Frac(x / hcw) - 0.5f) * hcw;
            float ly = y - Floor(y / ph) * ph;
            float hy = System.Math.Min(System.Math.Abs(ly - 0.12f), System.Math.Abs(ly - (ph - 0.12f)));
            float d = (float)System.Math.Sqrt(hx * hx + hy * hy);
            float hole = Clamp01((0.013f - d) / C.PxX + 0.5f);
            if (hole > 0f) Sample.Over(ref s, Sample.Make(c * 0.6f, -0.005f, 0f, 0.1f, 0f, 0.75f), hole);
            return s;
        }

        /// <summary>Dressed stone (limestone ashlar): courses of about 0.5 m with fine joints and staggered blocks of about
        /// 1.1 m; rusticated = a stone base with deep V-grooved bed joints and no visible head joints.</summary>
        private Sample Ashlar(float x, float y, Col c, bool rusticated)
        {
            int rows = TileContext.Period(C.H, rusticated ? 0.4f : 0.53f);
            float ch = C.H / rows;
            int row = Floor(y / ch);
            int cols = TileContext.Period(C.W, 1.1f);
            float bw = C.W / cols, off = (row & 1) == 1 ? bw * 0.5f : 0f;
            int col = Floor((x + off) / bw);
            uint hs = Noise.Hash(Noise.Wrap(col, cols), Noise.Wrap(row, rows), C.Seed ^ SStone);
            float tone = 1f + (Noise.To01(hs) - 0.5f) * (rusticated ? 0.04f : 0.06f);
            float grain = C.Fbm(x, y, 0.05f, 2, SStoneN);
            float low = C.Fbm(x, y, 1.4f, 3, SStoneN + 2);
            float pore = C.Value(x, y, 0.008f, SStoneN + 1);
            var s = Sample.Make(c * (tone * (1f + 0.02f * grain + 0.012f * pore + P.WallVariation * 0.7f * low)), 0.0006f * grain, 0f, 0.18f);
            float ly = y - row * ch;
            if (rusticated)
            {
                // V-groove: dark at the joint, a lit upper chamfer and a shaded lower chamfer
                const float g = 0.05f;
                float d = System.Math.Min(ly, ch - ly);
                if (d < g)
                {
                    float t = d / g;
                    bool upper = ly < ch * 0.5f; // just above a bed joint: chamfer faces up (lit)
                    var gs = s;
                    gs.Shade(upper ? 0.92f + 0.1f * t : 0.55f + 0.4f * t, 0.6f);
                    gs.Height = -0.02f * (1f - t);
                    Sample.Over(ref s, gs, 1f);
                }
            }
            else
            {
                float joint = System.Math.Max(C.RepeatY(y, ch, 0.008f), C.RepeatX(x + off, bw, 0.006f) * Clamp01(System.Math.Min(ly, ch - ly) / 0.004f));
                if (joint > 0f) Sample.Over(ref s, Sample.Make(c * 0.8f, -0.003f, 0f, 0.1f, 0f, 0.9f), joint);
            }
            return s;
        }

        /// <summary>Painted timber lap siding (clapboard): 0.18 m boards, each shading darker towards its lower lip.</summary>
        private Sample Clapboard(float x, float y, Col c)
        {
            int boards = TileContext.Period(C.H, 0.18f);
            float bh = C.H / boards;
            float ly = Frac(y / bh);
            float grain = C.FbmXY(x, y, 0.8f, 0.02f, 2, SBoardN);
            var s = Sample.Make(c * ((0.86f + 0.14f * ly) * (1f + 0.02f * grain)), 0.012f * ly, 0f, 0.3f);
            float lip = Clamp01((0.012f - ly * bh) / C.PxY + 0.5f);
            if (lip > 0f) s.Shade(1f - 0.35f * lip, 0.7f);
            return s;
        }

        /// <summary>0..1 vertical streak pattern (rain-washed grime).</summary>
        private float Streaks(float x, float y) => 0.5f + 0.5f * C.FbmXY(x, y, 0.08f, 1.0f, 3, SStreak);

        // ------------------------------------------------------------------ glass & windows

        private Sample Glass(float x, float y, float u, float v, uint paneId, Col dark, Col sky, float blindChance, float paneW, float height)
        {
            float r1 = Noise.To01(paneId), r2 = Noise.To01(Noise.Mix(paneId ^ 0xA5A5A5A5u)), r3 = Noise.To01(Noise.Mix(paneId ^ 0x3C3C3C3Cu));
            // sky reflection: brighter towards the top, a soft diagonal sheen, low-frequency clouds
            float refl = 0.16f + 0.40f * v;
            float t = Frac(u * 0.55f + v * 0.9f + r1);
            float sheen = 1f - System.Math.Abs(t - 0.5f) * 2f;
            refl += TileContext.Smooth(0.62f, 1f, sheen) * 0.22f;
            refl += C.Fbm(x, y, 1.5f, 2, SGlass) * 0.08f;
            var c = Col.Lerp(dark, sky, Clamp01(refl));
            float bright = 0.9f + 0.2f * r2;
            float k = (r3 - 0.5f) * 0.12f;                 // warm / cool per pane
            c = new Col(c.R * (1f + k) * bright, c.G * bright, c.B * (1f - k) * bright);
            var s = Sample.Make(c, GlassRecess, 0f, 0.92f, 1f);

            float r4 = Noise.To01(Noise.Mix(paneId ^ 0x77777777u));
            if (r4 < blindChance * 0.65f)
            {
                // roller / venetian blind pulled down from the head
                float r5 = Noise.To01(Noise.Mix(paneId ^ 0x12345678u)), r6 = Noise.To01(Noise.Mix(paneId ^ 0x0F0F0F0Fu));
                float depth = 0.15f + 0.6f * r5;
                float cover = Clamp01((depth - (1f - v)) * height / C.PxY + 0.5f);
                if (cover > 0f)
                {
                    var bc = Col.Lerp(P.BlindA, P.BlindB, r6);
                    if (r6 > 0.5f && Frac(y / 0.035f) < 0.25f) bc = bc * 0.86f; // venetian slats
                    float bottomBar = Clamp01((0.03f - (depth - (1f - v)) * height) / C.PxY + 0.5f);
                    s.Tint(bc * (1f - 0.25f * bottomBar), 0.6f * cover);
                }
            }
            else if (r4 < blindChance)
            {
                // curtains drawn to the sides
                float r5 = Noise.To01(Noise.Mix(paneId ^ 0x55AA55AAu));
                float cw = 0.16f + 0.16f * r5;
                float du = System.Math.Min(u, 1f - u);
                float cover = Clamp01((cw - du) * paneW / C.PxX + 0.5f);
                if (cover > 0f)
                {
                    float fold = System.Math.Abs(Frac(u * paneW / 0.09f) - 0.5f) * 2f;
                    var cc = Col.Lerp(P.BlindA, P.BlindB, 0.3f + 0.4f * r5) * (0.82f + 0.18f * fold);
                    s.Tint(cc, 0.72f * cover);
                }
            }
            return s;
        }

        /// <summary>A window opening with frame, glazing bars, reveal shadow, optional sill/lintel.
        /// (cx, baseY) = bay centre x and storey floor y, in tile metres.</summary>
        private void Window(ref Sample s, float x, float y, float cx, float baseY, WindowSpec w, uint winId, bool sill, bool lintel, float blindChance = 0f)
        {
            float x0 = cx - w.Width * 0.5f, x1 = cx + w.Width * 0.5f;
            float y0 = baseY + w.Sill, y1 = y0 + w.Height;
            if (P.WindowSurround || P.WindowHood)
            {
                if (x < x0 - 0.32f || x > x1 + 0.32f || y < y0 - 1.0f || y > y1 + 0.42f) return;
                Surround(ref s, x, y, x0, x1, y0, y1);
            }
            else if (x < x0 - 0.2f || x > x1 + 0.2f || y < y0 - 1.0f || y > y1 + (P.Head == WindowHeadKind.SegmentalArch ? 0.5f : 0.25f)) return;

            if (lintel && P.Head == WindowHeadKind.SegmentalArch)
                ArchHead(ref s, x, y, x0, x1, y1, 0.13f, 0.17f, false);
            else if (lintel)
            {
                float lc = C.Box(x, y, x0 - 0.07f, y1, x1 + 0.07f, y1 + 0.17f);
                if (lc > 0f) Sample.Over(ref s, Sample.Make(P.Lintel * (1f + 0.03f * C.Fbm(x, y, 0.08f, 2, SStoneN)), 0.008f, 0f, 0.25f).In(ChTrim), lc);
            }
            if (sill)
            {
                float sx0 = x0 - 0.06f, sx1 = x1 + 0.06f, sBot = y0 - 0.06f;
                if (y < sBot && x > sx0 && x < sx1)
                {
                    float t = sBot - y;
                    float shadow = 1f - 0.28f * Clamp01(1f - t / 0.05f);
                    float streak = P.Dirt * 0.12f * Clamp01(1f - t / 0.9f) * Streaks(x, y);
                    float edgeFade = Clamp01(System.Math.Min(x - sx0, sx1 - x) / 0.05f);
                    s.Shade(1f - (1f - shadow * (1f - streak)) * edgeFade, 0.5f);
                }
                float sc = C.Box(x, y, sx0, sBot, sx1, y0 + 0.004f);
                if (sc > 0f) Sample.Over(ref s, Sample.Make(P.Sill * (1f + 0.03f * C.Fbm(x, y, 0.06f, 2, SStoneN)), 0.025f, 0f, 0.3f).In(ChTrim), sc);
            }

            float open = C.Box(x, y, x0, y0, x1, y1);
            if (open <= 0f) return;
            int cols = System.Math.Max(1, w.Columns);
            float colW = w.Width / cols;
            int k = Floor((x - x0) / colW); if (k < 0) k = 0; else if (k >= cols) k = cols - 1;
            float u = (x - x0 - k * colW) / colW, v = (y - y0) / w.Height;
            var inner = Glass(x, y, u, v, Noise.Hash((uint)k, winId), P.GlassDark, P.GlassSky, blindChance, colW, w.Height);

            float dTop = y1 - y, dLeft = x - x0;
            float sh = 1f - 0.35f * Clamp01(1f - dTop / w.Reveal) - 0.15f * Clamp01(1f - dLeft / (w.Reveal * 0.7f));
            inner.Shade(System.Math.Max(0.45f, sh));

            float fw = w.FrameWidth;
            float frame = 1f - C.Box(x, y, x0 + fw, y0 + fw, x1 - fw, y1 - fw);
            for (int i = 1; i < cols; i++) frame = System.Math.Max(frame, C.LineX(x, x0 + i * colW, w.BarWidth));
            if (w.TransomFromTop > 0f) frame = System.Math.Max(frame, C.LineY(y, y1 - w.TransomFromTop, w.BarWidth));
            if (frame > 0f)
            {
                var fs = Sample.Make(P.Frame, FrameRecess, P.FrameMetallic, P.FrameSmoothness).In(ChTrim);
                fs.Shade(System.Math.Max(0.6f, 1f - 0.25f * Clamp01(1f - dTop / w.Reveal)));
                Sample.Over(ref inner, fs, frame);
            }
            Sample.Over(ref s, inner, open);
        }

        private int SurroundCh => P.SurroundInWall ? ChWall : ChTrim;

        /// <summary>Moulded surround (a 0.12 m band around the opening with a lit outer edge) and/or a hood: a small cornice
        /// over the head on two consoles, casting a soft shadow on the wall below it.</summary>
        private void Surround(ref Sample s, float x, float y, float x0, float x1, float y0, float y1)
        {
            if (P.WindowSurround)
            {
                const float b = 0.12f;
                float outer = C.Box(x, y, x0 - b, y0 - (P.Sills ? 0f : 0.02f), x1 + b, y1 + b);
                if (outer > 0f)
                {
                    float d = System.Math.Min(System.Math.Min(x - (x0 - b), (x1 + b) - x), (y1 + b) - y);
                    float bevel = Clamp01(d / 0.03f);
                    var sc = Sample.Make(P.Lintel * (0.9f + 0.08f * bevel) * (1f + 0.025f * C.Fbm(x, y, 0.08f, 2, SStoneN)), 0.012f + 0.01f * bevel, 0f, 0.25f).In(SurroundCh);
                    Sample.Over(ref s, sc, outer);
                }
            }
            if (P.WindowHood)
            {
                float hy0 = y1 + (P.WindowSurround ? 0.14f : 0.06f), hy1 = hy0 + 0.2f;
                if (y < hy0 && y > hy0 - 0.14f && x > x0 - 0.26f && x < x1 + 0.26f)
                    s.Shade(1f - 0.3f * Clamp01(1f - (hy0 - y) / 0.14f), 0.6f);
                float hood = C.Box(x, y, x0 - 0.28f, hy0, x1 + 0.28f, hy1);
                if (hood > 0f)
                {
                    float t = (y - hy0) / (hy1 - hy0);
                    float prof = t < 0.3f ? 0.74f : t < 0.75f ? 0.9f : 1.0f;
                    Sample.Over(ref s, Sample.Make(P.Lintel * prof, 0.04f + 0.04f * t, 0f, 0.25f, 0f, t < 0.3f ? 0.8f : 1f).In(SurroundCh), hood);
                }
                // consoles under the hood ends
                float con = System.Math.Max(C.Box(x, y, x0 - 0.22f, hy0 - 0.22f, x0 - 0.12f, hy0), C.Box(x, y, x1 + 0.12f, hy0 - 0.22f, x1 + 0.22f, hy0));
                if (con > 0f) Sample.Over(ref s, Sample.Make(P.Lintel * 0.92f, 0.035f, 0f, 0.25f).In(SurroundCh), con);
            }
        }

        /// <summary>Railing between rx0 and rx1 from the floor line yb up to the top rail: plain balusters, or wrought iron
        /// with a band of scroll rings. Baluster spacing is periodic over [rx0, rx1].</summary>
        private void Railing(ref Sample s, float x, float y, float rx0, float rx1, float yb, float top)
        {
            if (x < rx0 - 0.03f || x > rx1 + 0.03f || y < yb || y > top + 0.03f) return;
            float rail = System.Math.Max(C.LineY(y, top, 0.045f), C.LineY(y, yb + 0.06f, 0.03f));
            rail = System.Math.Max(rail, System.Math.Max(C.LineX(x, rx0, 0.035f), C.LineX(x, rx1, 0.035f)));
            if (!P.IronRailing)
            {
                if (y > yb + 0.06f && y < top) rail = System.Math.Max(rail, C.RepeatX(x, (rx1 - rx0) / 12f, 0.018f, rx0));
                if (rail > 0f) Sample.Over(ref s, Sample.Make(P.Railing, 0.03f, 0.6f, 0.4f), rail);
                return;
            }
            int n = TileContext.Period(rx1 - rx0, 0.24f);
            float p = (rx1 - rx0) / n;
            float b0 = yb + 0.06f, b1 = top;
            float mid0 = b0 + (b1 - b0) * 0.3f, mid1 = b0 + (b1 - b0) * 0.72f;
            rail = System.Math.Max(rail, System.Math.Max(C.LineY(y, mid0, 0.022f), C.LineY(y, mid1, 0.022f)));
            if (y > b0 && y < b1)
            {
                if (y < mid0 || y > mid1)
                    rail = System.Math.Max(rail, C.RepeatX(x, p * 0.5f, 0.016f, rx0)); // dense balusters below / above the band
                else
                {
                    // scroll band: a ring per panel plus a baluster between rings
                    rail = System.Math.Max(rail, C.RepeatX(x, p, 0.016f, rx0));
                    float cx = rx0 + (Floor((x - rx0) / p) + 0.5f) * p, cy = (mid0 + mid1) * 0.5f;
                    float r = System.Math.Min(p * 0.42f, (mid1 - mid0) * 0.45f);
                    float dx = x - cx, dy = y - cy;
                    float d = (float)System.Math.Sqrt(dx * dx + dy * dy);
                    float ring = Clamp01((0.009f - System.Math.Abs(d - r)) / C.PxX + 0.5f);
                    float inner = Clamp01((0.008f - System.Math.Abs(d - r * 0.45f)) / C.PxX + 0.5f);
                    rail = System.Math.Max(rail, System.Math.Max(ring, inner));
                }
            }
            // in the wall channel: the fine ironwork sits on tinted wall, and the half-resolution control mask would
            // otherwise smear wall tint onto it (black ironwork stays near black under any tint)
            if (rail > 0f) Sample.Over(ref s, Sample.Make(P.Railing, 0.03f, 0.55f, 0.45f).In(ChWall), rail);
        }

        /// <summary>Arched head over a rectangular opening [x0, x1] whose head is at y1: a fanlight between the
        /// straight head and the arch (painted glass with a frame-coloured edge) and a ring of voussoirs, in brick
        /// (rowlock, a little darker than the wall) or in cream stone (Lintel colour), with a stone keystone.</summary>
        private void ArchHead(ref Sample s, float x, float y, float x0, float x1, float y1, float rise, float band, bool stone)
        {
            float half = (x1 - x0) * 0.5f, cx = (x0 + x1) * 0.5f;
            float R = (half * half + rise * rise) / (2f * rise);
            float cy = y1 + rise - R;
            float dx = x - cx, dy = y - cy;
            float d = (float)System.Math.Sqrt(dx * dx + dy * dy);
            if (y < y1 - 0.004f || d > R + band + 0.08f) return;
            // fanlight
            float fan = Clamp01((R - d) / C.PxX + 0.5f) * Clamp01((y - y1) / C.PxY + 0.5f);
            if (fan > 0f)
            {
                var g = Glass(x, y, (x - x0) / (x1 - x0), 0.85f, Noise.Hash(0x5Au, C.Seed ^ SWindow), P.GlassDark, P.GlassSky, 0f, x1 - x0, rise);
                g.Shade(0.8f);
                float edge = Clamp01((d - (R - P.Main.FrameWidth)) / C.PxX + 0.5f);
                if (edge > 0f) Sample.Over(ref g, Sample.Make(P.Frame, FrameRecess, P.FrameMetallic, P.FrameSmoothness).In(ChTrim), edge);
                Sample.Over(ref s, g, fan);
            }
            // voussoir ring, keystone a little taller and wider at the crown
            float ring = Clamp01((d - R) / C.PxX + 0.5f) * Clamp01((R + band - d) / C.PxX + 0.5f) * Clamp01((y - y1 + 0.02f) / C.PxY + 0.5f);
            float key = C.Box(x, y, cx - 0.09f, y1 + rise - 0.01f, cx + 0.09f, y1 + rise + band + 0.06f);
            if (ring <= 0f && key <= 0f) return;
            float ang = (float)System.Math.Atan2(dx, dy); // 0 at the crown
            float step = (stone ? 0.24f : 0.075f) / R;
            float jt = Frac(ang / step + 0.5f);
            float jdist = System.Math.Min(jt, 1f - jt) * step * d; // metres from the nearest radial joint
            float joint = Clamp01(((stone ? 0.012f : 0.011f) * 0.5f - jdist) / C.PxX + 0.5f);
            uint hv = Noise.Hash((uint)(Floor(ang / step + 0.5f) + 1000), C.Seed ^ SBrick);
            Col vc = stone ? P.Lintel * (0.95f + 0.08f * Noise.To01(hv)) : P.Wall * (0.84f + 0.14f * Noise.To01(hv));
            var vs = Sample.Make(vc, 0.012f, 0f, stone ? 0.28f : 0.18f).In(stone ? ChTrim : ChWall);
            if (joint > 0f) Sample.Over(ref vs, Sample.Make(P.Mortar * 0.95f, 0.004f, 0f, 0.08f, 0f, 0.85f), joint);
            Sample.Over(ref s, vs, ring);
            if (key > 0f) Sample.Over(ref s, Sample.Make(P.Lintel * (1f + 0.03f * C.Fbm(x, y, 0.08f, 2, SStoneN)), 0.02f, 0f, 0.28f).In(ChTrim), key);
        }

        // ------------------------------------------------------------------ facade tiles

        private void WallPlain(float x, float y, ref Sample s)
        {
            s = UpperWall(x, y);
            // faint grime collecting just above each slab line
            s.Shade(1f - P.Dirt * 0.035f * Clamp01(1f - y / 0.35f) * Streaks(x, y), 0.3f);
            if (P.SlabLines)
            {
                // floor line: a recessed formwork joint where the slab edge meets the storey above
                float j = C.LineY(y, 0.012f, 0.02f) + C.LineY(y, C.H - 0.012f, 0.02f);
                if (j > 0f) Sample.Over(ref s, Sample.Make(P.Wall * 0.7f, -0.004f, 0f, 0.12f, 0f, 0.85f).In(ChWall), Clamp01(j));
            }
        }

        private void WallWindowed(float x, float y, ref Sample s)
        {
            WallPlain(x, y, ref s);
            Window(ref s, x, y, C.W * 0.5f, 0f, P.Main, C.Seed ^ SWindow, P.Sills, P.Lintels);
            if (P.Shutters) Shutters(ref s, x, y, P.Main);
            if (P.MainRailing)
            {
                var w = P.Main;
                float cx = C.W * 0.5f;
                Railing(ref s, x, y, cx - w.Width * 0.5f + 0.02f, cx + w.Width * 0.5f - 0.02f, w.Sill - 0.02f, w.Sill + 0.95f);
            }
        }

        /// <summary>Louvred shutters folded open on both sides of a window, with a soft shadow on the wall.</summary>
        private void Shutters(ref Sample s, float x, float y, WindowSpec w)
        {
            float cx = C.W * 0.5f, x0 = cx - w.Width * 0.5f, x1 = cx + w.Width * 0.5f, y0 = w.Sill, y1 = y0 + w.Height;
            float sw = w.Width * 0.5f - 0.02f;
            float cov = System.Math.Max(C.Box(x, y, x0 - sw - 0.02f, y0, x0 - 0.02f, y1), C.Box(x, y, x1 + 0.02f, y0, x1 + sw + 0.02f, y1));
            if (cov > 0f)
            {
                float louvre = Frac((y - y0) / 0.07f);
                float frame = System.Math.Max(System.Math.Max(C.LineY(y, y0 + 0.03f, 0.06f), C.LineY(y, y1 - 0.03f, 0.06f)), C.LineY(y, (y0 + y1) * 0.5f, 0.05f));
                var c = P.ShutterColor * (0.82f + 0.25f * louvre) * (1f + 0.06f * frame);
                Sample.Over(ref s, Sample.Make(c, 0.02f + 0.01f * louvre, 0f, 0.3f).In(ChTrim), cov);
            }
            if (y < y0 && y > y0 - 0.12f && ((x > x0 - sw && x < x0) || (x > x1 && x < x1 + sw))) s.Shade(0.85f, 0.5f);
        }

        private void WallWindowedAlt(float x, float y, ref Sample s)
        {
            WallPlain(x, y, ref s);
            var w = P.Alt;
            float cx = C.W * 0.5f, x0 = cx - w.Width * 0.5f, x1 = cx + w.Width * 0.5f, y0 = w.Sill, y1 = y0 + w.Height;
            uint id = C.Seed ^ SWindow ^ 0xA17u;
            switch (P.AltKind)
            {
                case AltWindowKind.JulietBalcony when P.BalconyFullBay || P.IronRailing:
                {
                    // study styles: full-bay (continuous) and / or wrought-iron balconies
                    Window(ref s, x, y, cx, 0f, w, id, false, P.Lintels);
                    float bx0 = P.BalconyFullBay ? -1f : x0 - 0.15f, bx1 = P.BalconyFullBay ? C.W + 1f : x1 + 0.15f;
                    float slab = C.Box(x, y, bx0, y0 - 0.12f, bx1, y0 + 0.004f);
                    if (y < y0 - 0.12f && y > y0 - 0.3f && x > bx0 && x < bx1)
                        s.Shade(1f - 0.3f * Clamp01(1f - (y0 - 0.12f - y) / 0.15f), 0.6f);
                    if (slab > 0f) Sample.Over(ref s, Sample.Make(P.Sill, 0.04f, 0f, 0.3f).In(ChTrim), slab);
                    if (P.BalconyFullBay)
                    {
                        // seamless across bays: the railing runs over the whole tile, a post at the tile edges
                        Railing(ref s, x, y, 0f, C.W, y0, y0 + 1.0f);
                        float post = C.RepeatX(x, C.W, 0.04f);
                        if (post > 0f && y > y0 && y < y0 + 1.0f) Sample.Over(ref s, Sample.Make(P.Railing, 0.03f, 0.55f, 0.45f), post);
                    }
                    else Railing(ref s, x, y, x0 - 0.1f, x1 + 0.1f, y0, y0 + 1.0f);
                    break;
                }
                case AltWindowKind.JulietBalcony:
                {
                    Window(ref s, x, y, cx, 0f, w, id, false, P.Lintels);
                    // small balcony slab
                    float slab = C.Box(x, y, x0 - 0.15f, y0 - 0.09f, x1 + 0.15f, y0 + 0.004f);
                    if (y < y0 - 0.09f && y > y0 - 0.25f && x > x0 - 0.15f && x < x1 + 0.15f)
                        s.Shade(1f - 0.3f * Clamp01(1f - (y0 - 0.09f - y) / 0.12f), 0.6f);
                    if (slab > 0f) Sample.Over(ref s, Sample.Make(P.Sill, 0.04f, 0f, 0.3f).In(ChTrim), slab);
                    // railing
                    float rx0 = x0 - 0.1f, rx1 = x1 + 0.1f, top = y0 + 1.0f;
                    if (P.GlassBalustrade)
                    {
                        if (x > rx0 - 0.03f && x < rx1 + 0.03f && y > y0 && y < top + 0.03f)
                        {
                            float pane = C.Box(x, y, rx0, y0 + 0.04f, rx1, top);
                            if (pane > 0f)
                            {
                                float sheen = 0.85f + 0.3f * Clamp01((y - y0) / 1.0f) + 0.05f * C.Fbm(x, y, 0.8f, 2, SGlass);
                                s.Tint(P.BalustradeGlass * sheen, 0.5f * pane);
                                s.Height = System.Math.Max(s.Height, 0.02f);
                            }
                            float rail = System.Math.Max(C.LineY(y, top, 0.04f), System.Math.Max(C.LineX(x, rx0, 0.04f), C.LineX(x, rx1, 0.04f)));
                            rail = System.Math.Max(rail, C.LineY(y, y0 + 0.04f, 0.03f));
                            if (rail > 0f) Sample.Over(ref s, Sample.Make(P.Railing, 0.03f, 0.7f, 0.5f), rail);
                        }
                    }
                    else if (x > rx0 - 0.03f && x < rx1 + 0.03f && y > y0 && y < top + 0.03f)
                    {
                        float rail = System.Math.Max(C.LineY(y, top, 0.04f), C.LineY(y, y0 + 0.1f, 0.03f));
                        rail = System.Math.Max(rail, System.Math.Max(C.LineX(x, rx0, 0.035f), C.LineX(x, rx1, 0.035f)));
                        if (y > y0 + 0.1f && y < top) rail = System.Math.Max(rail, C.RepeatX(x, (rx1 - rx0) / 12f, 0.018f, rx0));
                        if (rail > 0f) Sample.Over(ref s, Sample.Make(P.Railing, 0.03f, 0.6f, 0.4f), rail);
                    }
                    break;
                }
                case AltWindowKind.RibbonSpandrel:
                {
                    Window(ref s, x, y, cx, 0f, w, id, false, false);
                    float sp = C.Box(x, y, x0, y0 - 0.7f, x1, y0);
                    if (sp > 0f)
                    {
                        var sps = Sample.Make(P.Spandrel * (1f + 0.15f * (y - (y0 - 0.7f))), -0.02f, 0.5f, 0.7f);
                        float bar = C.LineY(y, y0 - 0.7f, 0.04f);
                        if (bar > 0f) Sample.Over(ref sps, Sample.Make(P.Frame, -0.01f, P.FrameMetallic, P.FrameSmoothness).In(ChTrim), bar);
                        Sample.Over(ref s, sps, sp);
                    }
                    float head = C.Box(x, y, x0, y1, x1, y1 + 0.05f);
                    if (head > 0f) Sample.Over(ref s, Sample.Make(P.Frame, -0.01f, P.FrameMetallic, P.FrameSmoothness).In(ChTrim), head);
                    break;
                }
                case AltWindowKind.ArchedTall:
                {
                    Window(ref s, x, y, cx, 0f, w, id, P.Sills, false, 0f);
                    ArchHead(ref s, x, y, x0, x1, y1, 0.32f, 0.2f, true);
                    break;
                }
                default: // PlanterTerrace
                {
                    Window(ref s, x, y, cx, 0f, w, id, false, false);
                    float px0 = x0 - 0.12f, px1 = x1 + 0.12f, pTop = y0 + 0.42f;
                    // shadow cast by the planter onto the wall below
                    if (y < y0 - 0.05f && y > y0 - 0.3f && x > px0 && x < px1)
                        s.Shade(1f - 0.3f * Clamp01(1f - (y0 - 0.05f - y) / 0.2f), 0.6f);
                    float box = C.Box(x, y, px0, y0 - 0.05f, px1, pTop);
                    if (box > 0f)
                    {
                        float slat = C.RepeatX(x, 0.09f, 0.012f, px0);
                        float grain = C.FbmXY(x, y, 0.03f, 0.4f, 2, SBoardN);
                        var ps = Sample.Make(P.Accent * (1f + 0.08f * grain) * (1f - 0.35f * slat), 0.06f - 0.01f * slat, 0f, 0.25f);
                        Sample.Over(ref s, ps, box);
                    }
                    // foliage spilling over the planter top
                    float leaf = C.Fbm(x, y, 0.1f, 3, SLeaf);
                    float edge = pTop + 0.18f + 0.14f * C.FbmXY(x, 0f, 0.25f, 1f, 2, SLeaf + 1);
                    if (y > pTop - 0.06f && x > px0 + 0.02f && x < px1 - 0.02f)
                    {
                        float cov = Clamp01((edge - y) / C.PxY * 0.5f + 0.5f + leaf * 0.8f);
                        if (y < pTop) cov = System.Math.Max(cov, Clamp01(0.5f + leaf * 2f));
                        float sideFade = Clamp01(System.Math.Min(x - px0, px1 - x) / 0.08f);
                        cov *= sideFade;
                        if (cov > 0.02f)
                        {
                            var fol = Sample.Make(P.Planting * (0.7f + 0.45f * (0.5f + 0.5f * leaf)), 0.09f + 0.03f * leaf, 0f, 0.15f, 0f, 0.85f + 0.15f * leaf);
                            Sample.Over(ref s, fol, cov);
                        }
                    }
                    break;
                }
            }
        }

        private void FarFacade(float x, float y, ref Sample s)
        {
            s = UpperWall(x, y);
            const float bayW = 3.0f, storeyH = 3.2f;
            int ci = System.Math.Min(3, System.Math.Max(0, Floor(x / bayW))), ri = System.Math.Min(3, System.Math.Max(0, Floor(y / storeyH)));
            float baseY = ri * storeyH;
            s.Shade(1f - P.Dirt * 0.035f * Clamp01(1f - (y - baseY) / 0.35f), 0.3f);
            // slab line between storeys
            float slab = C.RepeatY(y, storeyH, 0.05f);
            if (slab > 0f) s.Shade(1f - 0.1f * slab, 0.5f);
            Window(ref s, x, y, ci * bayW + bayW * 0.5f, baseY, P.Main, Noise.Hash((uint)(ci + 4 * ri), C.Seed ^ SWindow), P.Sills, P.Lintels, P.BlindChance);
        }

        private void Shopfront(float x, float y, ref Sample s)
        {
            float W = C.W;
            s = GroundWall(x, y);
            const float pil = FacadeOpenings.ShopPilaster, gy0 = FacadeOpenings.ShopGlassBottom, gy1 = FacadeOpenings.ShopGlassTop, transom = FacadeOpenings.ShopTransom;
            // stall riser
            float riser = C.Box(x, y, pil, 0f, W - pil, gy0);
            if (riser > 0f) Sample.Over(ref s, Sample.Make(P.Riser * (1f + 0.04f * C.Fbm(x, y, 0.1f, 2, SStoneN)), 0.01f, 0f, 0.35f), riser);
            float glaz = C.Box(x, y, pil, gy0, W - pil, gy1);
            if (glaz > 0f)
            {
                int pane = x < W * 0.5f ? 0 : 1;
                bool upper = y > transom;
                float px0 = pil + pane * (W * 0.5f - pil);
                float pw = W * 0.5f - pil;
                float u = (x - px0) / pw;
                float v = upper ? (y - transom) / (gy1 - transom) : (y - gy0) / (transom - gy0);
                uint pid = Noise.Hash((uint)(pane + (upper ? 2 : 0)), C.Seed ^ SWindow ^ 0x5409u);
                var g = Glass(x, y, u, v, pid, P.ShopGlassDark, P.ShopGlassSky, 0f, pw, upper ? gy1 - transom : transom - gy0);
                if (!upper)
                {
                    // suggestion of shelves / goods behind the glass
                    float shelf = System.Math.Max(C.LineY(y, 1.1f, 0.05f), C.LineY(y, 1.75f, 0.05f));
                    float goods = (y > 1.12f && y < 1.45f) || (y > 1.77f && y < 2.1f) ? 0.5f + 0.5f * C.Value(x, y, 0.15f, SGrain) : 0f;
                    g.Shade(1f - 0.18f * shelf - 0.12f * goods, 0f);
                }
                float dTop = gy1 - y;
                g.Shade(1f - 0.3f * Clamp01(1f - dTop / 0.15f), 1f);
                float frame = 1f - C.Box(x, y, pil + 0.06f, gy0 + 0.06f, W - pil - 0.06f, gy1 - 0.08f);
                frame = System.Math.Max(frame, System.Math.Max(C.LineX(x, W * 0.5f, 0.06f), C.LineY(y, transom, 0.06f)));
                if (frame > 0f) Sample.Over(ref g, Sample.Make(P.Frame, FrameRecess, P.FrameMetallic, P.FrameSmoothness).In(ChTrim), frame);
                Sample.Over(ref s, g, glaz);
            }
            // fascia with a blank sign plate, then a cornice line
            float fascia = C.Box(x, y, -1f, 3.45f, W + 1f, 4.1f);
            if (fascia > 0f)
            {
                var fs = Sample.Make(P.Fascia * (1f + 0.03f * C.Fbm(x, y, 0.2f, 2, STrim)), 0.04f, 0f, 0.35f);
                float plate = C.Box(x, y, 0.55f, 3.58f, W - 0.55f, 3.97f);
                if (plate > 0f) Sample.Over(ref fs, Sample.Make(P.SignBand, 0.05f, 0f, 0.45f), plate);
                Sample.Over(ref s, fs, fascia);
            }
            float cornice = C.Box(x, y, -1f, 4.1f, W + 1f, 4.2f);
            if (cornice > 0f) Sample.Over(ref s, Sample.Make(P.TrimColor, 0.07f, 0f, 0.25f).In(ChTrim), cornice);
            if (y > 4.2f && y < 4.32f) s.Shade(1f - 0.2f * Clamp01(1f - (y - 4.2f) / 0.12f), 0.6f);
            BaseGrime(ref s, x, y);
        }

        /// <summary>Shop glazing inside the shared opening constants (FacadeOpenings): two lights per tile, a transom
        /// light above. prism: small-paned prism glass in the transom; goods: shelves behind the lower glass.</summary>
        private void ShopGlazing(ref Sample s, float x, float y, Col frameCol, float frameMetal, float frameSmooth, bool goods, bool prism, int frameCh)
        {
            float W = C.W;
            const float pil = FacadeOpenings.ShopPilaster, gy0 = FacadeOpenings.ShopGlassBottom, gy1 = FacadeOpenings.ShopGlassTop, transom = FacadeOpenings.ShopTransom;
            float glaz = C.Box(x, y, pil, gy0, W - pil, gy1);
            if (glaz <= 0f) return;
            int pane = x < W * 0.5f ? 0 : 1;
            bool upper = y > transom;
            float px0 = pil + pane * (W * 0.5f - pil);
            float pw = W * 0.5f - pil;
            float u = (x - px0) / pw;
            float v = upper ? (y - transom) / (gy1 - transom) : (y - gy0) / (transom - gy0);
            uint pid = Noise.Hash((uint)(pane + (upper ? 2 : 0)), C.Seed ^ SWindow ^ 0x5409u);
            var g = Glass(x, y, u, v, pid, P.ShopGlassDark, P.ShopGlassSky, 0f, pw, upper ? gy1 - transom : transom - gy0);
            if (!upper && goods)
            {
                float shelf = System.Math.Max(C.LineY(y, 1.1f, 0.05f), C.LineY(y, 1.75f, 0.05f));
                float stock = (y > 1.12f && y < 1.45f) || (y > 1.77f && y < 2.1f) ? 0.5f + 0.5f * C.Value(x, y, 0.15f, SGrain) : 0f;
                g.Shade(1f - 0.18f * shelf - 0.12f * stock, 0f);
            }
            if (upper && prism)
            {
                g.Tint(P.ShopGlassSky * 1.15f, 0.35f);
                float grid = System.Math.Max(C.RepeatX(x, 0.2f, 0.018f, pil), C.RepeatY(y, (gy1 - transom) / 2f, 0.018f, transom));
                if (grid > 0f) Sample.Over(ref g, Sample.Make(frameCol, FrameRecess, frameMetal, frameSmooth).In(frameCh), grid);
            }
            g.Shade(1f - 0.3f * Clamp01(1f - (gy1 - y) / 0.15f), 1f);
            float frame = 1f - C.Box(x, y, pil + 0.06f, gy0 + 0.06f, W - pil - 0.06f, gy1 - 0.08f);
            frame = System.Math.Max(frame, System.Math.Max(C.LineX(x, W * 0.5f, 0.06f), C.LineY(y, transom, 0.06f)));
            if (frame > 0f) Sample.Over(ref g, Sample.Make(frameCol, FrameRecess, frameMetal, frameSmooth).In(frameCh), frame);
            Sample.Over(ref s, g, glaz);
        }

        /// <summary>Historic main-street shopfront: cast-iron pilasters with capitals, a panelled stall riser, display
        /// windows with a prism-glass transom, a painted sign band with a cream sign plate and a sheet-metal cornice
        /// with dentils; brick above.</summary>
        private void ShopfrontHistoric(float x, float y, ref Sample s)
        {
            float W = C.W;
            s = GroundWall(x, y);
            const float pil = FacadeOpenings.ShopPilaster, gy0 = FacadeOpenings.ShopGlassBottom;
            // cast-iron pilasters at both tile edges (0.36 m where two shop bays meet)
            float pcov = System.Math.Max(C.Box(x, y, -1f, 0f, pil, 3.45f), C.Box(x, y, W - pil, 0f, W + 1f, 3.45f));
            if (pcov > 0f)
            {
                float ex = x < W * 0.5f ? x : W - x; // 0 at the tile edge
                float flute = C.LineX(ex, 0.09f, 0.025f) * (y > 0.55f && y < 3.15f ? 1f : 0f);
                var ps = Sample.Make(P.Pilaster * (1f + 0.04f * C.Fbm(x, y, 0.2f, 2, STrim)) * (1f - 0.25f * flute), 0.03f - 0.01f * flute, 0.2f, 0.4f);
                if (y < 0.4f || (y > 3.25f && y < 3.45f)) { ps.Shade(1.18f, 0f); ps.Height = 0.045f; }
                Sample.Over(ref s, ps, pcov);
            }
            // panelled stall riser
            float riser = C.Box(x, y, pil, 0f, W - pil, gy0);
            if (riser > 0f)
            {
                var rs = Sample.Make(P.Fascia * (1f + 0.04f * C.Fbm(x, y, 0.1f, 2, SStoneN)), 0.012f, 0f, 0.35f);
                float panel = C.Box(x, y, pil + 0.12f, 0.09f, W * 0.5f - 0.1f, gy0 - 0.08f) + C.Box(x, y, W * 0.5f + 0.1f, 0.09f, W - pil - 0.12f, gy0 - 0.08f);
                if (panel > 0f) { var pp = rs; pp.Shade(0.82f); pp.Height = 0.006f; Sample.Over(ref rs, pp, Clamp01(panel)); }
                Sample.Over(ref s, rs, riser);
            }
            ShopGlazing(ref s, x, y, P.Pilaster, 0.2f, 0.4f, true, true, ChNone);
            // sign band with a cream plate and a thin gilt-like pinstripe
            float fascia = C.Box(x, y, -1f, 3.45f, W + 1f, 4.1f);
            if (fascia > 0f)
            {
                var fs = Sample.Make(P.Fascia * (1f + 0.03f * C.Fbm(x, y, 0.2f, 2, STrim)), 0.04f, 0f, 0.4f);
                float plate = C.Box(x, y, 0.45f, 3.56f, W - 0.45f, 3.99f);
                if (plate > 0f)
                {
                    var pl = Sample.Make(P.SignBand, 0.05f, 0f, 0.45f);
                    float stripe = C.Box(x, y, 0.52f, 3.62f, W - 0.52f, 3.93f) - C.Box(x, y, 0.545f, 3.645f, W - 0.545f, 3.905f);
                    if (stripe > 0f) pl.Tint(P.Fascia, 0.8f * Clamp01(stripe));
                    Sample.Over(ref fs, pl, plate);
                }
                Sample.Over(ref s, fs, fascia);
            }
            // sheet-metal cornice: dentil row then a projecting cap
            if (y > 4.1f && y < 4.34f)
            {
                var cs = Sample.Make(P.Pilaster * 1.05f, 0.06f, 0.2f, 0.4f);
                if (y < 4.2f)
                {
                    float dent = C.RepeatX(x, 0.2f, 0.09f);
                    cs.Shade(0.7f + 0.3f * dent, 0.5f);
                    cs.Height = 0.05f + 0.02f * dent;
                }
                else if (y > 4.28f) { cs.Shade(1.15f, 0f); cs.Height = 0.09f; }
                Sample.Over(ref s, cs, C.Box(x, y, -1f, 4.1f, W + 1f, 4.34f));
            }
            if (y > 4.34f && y < 4.46f) s.Shade(1f - 0.22f * Clamp01(1f - (y - 4.34f) / 0.12f), 0.6f);
            BaseGrime(ref s, x, y);
        }

        /// <summary>Glass lobby: full-height glazing between concrete columns, a dark stone plinth, a plain concrete
        /// band with shadow reveals above (no sign plate).</summary>
        private void ShopfrontLobby(float x, float y, ref Sample s)
        {
            float W = C.W;
            s = GroundWall(x, y);
            const float pil = FacadeOpenings.ShopPilaster, gy0 = FacadeOpenings.ShopGlassBottom;
            float plinth = C.Box(x, y, -1f, 0f, W + 1f, gy0);
            if (plinth > 0f) Sample.Over(ref s, Sample.Make(P.Riser * (1f + 0.05f * C.Fbm(x, y, 0.15f, 2, SStoneN)), 0.01f, 0f, 0.6f), plinth);
            ShopGlazing(ref s, x, y, P.Frame, P.FrameMetallic, P.FrameSmoothness, false, false, ChTrim);
            float rev = System.Math.Max(C.LineY(y, 3.47f, 0.03f), C.LineY(y, 4.15f, 0.025f));
            if (rev > 0f) Sample.Over(ref s, Sample.Make(P.Ground * 0.6f, -0.006f, 0f, 0.1f, 0f, 0.8f).In(GroundCh), rev);
            if (y > 3.48f && y < 3.62f) s.Shade(1f - 0.15f * Clamp01(1f - (y - 3.48f) / 0.14f), 0.5f);
            BaseGrime(ref s, x, y);
        }

        private void Entrance(float x, float y, ref Sample s)
        {
            float W = C.W, cx = W * 0.5f;
            s = GroundWall(x, y);
            const float dy0 = FacadeOpenings.DoorBottom, dy1 = FacadeOpenings.DoorTransom, ty1 = FacadeOpenings.DoorTop, dw = FacadeOpenings.DoorHalfWidth;
            float steps = C.Box(x, y, cx - dw - 0.35f, 0f, cx + dw + 0.35f, dy0);
            if (steps > 0f)
            {
                var st = Sample.Make(P.Sill * (1f + 0.04f * C.Fbm(x, y, 0.08f, 2, SStoneN)), 0.03f, 0f, 0.3f);
                if (C.LineY(y, 0.075f, 0.01f) > 0f) st.Shade(0.85f, 0.5f);
                Sample.Over(ref s, st, steps);
            }
            float open = C.Box(x, y, cx - dw, dy0, cx + dw, ty1);
            if (open > 0f)
            {
                bool transom = y > dy1;
                int leaf = x < cx ? 0 : 1;
                float u = transom ? (x - (cx - dw)) / (2f * dw) : (x - (cx - dw) - leaf * dw) / dw;
                float v = transom ? (y - dy1) / (ty1 - dy1) : (y - dy0) / (dy1 - dy0);
                uint pid = Noise.Hash((uint)(transom ? 7 : leaf), C.Seed ^ SWindow ^ 0xE47u);
                var g = Glass(x, y, u, v, pid, P.ShopGlassDark, P.ShopGlassSky, 0f, transom ? 2f * dw : dw, transom ? ty1 - dy1 : dy1 - dy0);
                float frame = 1f - C.Box(x, y, cx - dw + 0.09f, dy0 + 0.12f, cx + dw - 0.09f, ty1 - 0.08f);
                frame = System.Math.Max(frame, System.Math.Max(C.LineX(x, cx, 0.12f), C.LineY(y, dy1, 0.1f)));
                // push bars
                if (!transom) frame = System.Math.Max(frame, C.Box(x, y, cx - dw + 0.2f, 1.02f, cx + dw - 0.2f, 1.07f) * (System.Math.Abs(x - cx) > 0.12f ? 1f : 0f));
                if (frame > 0f) Sample.Over(ref g, Sample.Make(P.Railing, FrameRecess, 0.6f, 0.45f), frame);
                Sample.Over(ref s, g, open);
            }
            // canopy and its shadow
            const float cy0 = FacadeOpenings.CanopyBottom, cy1 = FacadeOpenings.CanopyTop, cx0 = FacadeOpenings.CanopyInset;
            if (y < cy0 && y > cy0 - 0.5f && x > cx0 && x < W - cx0)
                s.Shade(1f - 0.4f * Clamp01(1f - (cy0 - y) / 0.5f), 0.8f);
            float can = C.Box(x, y, cx0, cy0, W - cx0, cy1);
            if (can > 0f)
            {
                var cs = Sample.Make(P.Canopy * (1f + 0.03f * C.Fbm(x, y, 0.2f, 2, STrim)), 0.15f, 0.3f, 0.4f);
                if (P.StripedCanopy)
                {
                    // fabric awning: stripes along the slope, scalloped valance at the bottom
                    bool light = (Floor((x - cx0) / 0.25f) & 1) == 1;
                    cs = Sample.Make((light ? P.CanopyStripe : P.Canopy) * (1f + 0.04f * C.Fbm(x, y, 0.2f, 2, STrim)), 0.15f, 0f, 0.15f);
                }
                if (y < cy0 + 0.04f) cs.Shade(0.8f, 0.5f);
                Sample.Over(ref s, cs, can);
            }
            // wall lamps beside the door
            for (int i = 0; i < 2; i++)
            {
                float lx = i == 0 ? cx - dw - 0.3f : cx + dw + 0.3f;
                float lamp = C.Box(x, y, lx - 0.06f, 2.05f, lx + 0.06f, 2.3f);
                if (lamp > 0f) Sample.Over(ref s, Sample.Make(Col.Lerp(P.Railing, P.BlindA, 0.5f), 0.05f, 0.5f, 0.6f), lamp);
            }
            BaseGrime(ref s, x, y);
        }

        private void BaseGrime(ref Sample s, float x, float y)
        {
            if (y > 0.8f) return;
            float g = P.Dirt * 0.14f * Clamp01(1f - y / 0.8f) * (0.55f + 0.45f * Streaks(x, y));
            s.Shade(1f - g, 0.3f);
        }

        private void CurtainWall(float x, float y, ref Sample s)
        {
            const float spTop = FacadeOpenings.CurtainSpandrelTop;
            float half = C.W * 0.5f;
            int k = x < half ? 0 : 1;
            float u = (x - k * half) / half;
            if (y >= spTop)
            {
                float v = (y - spTop) / (C.H - spTop);
                s = Glass(x, y, u, v, Noise.Hash((uint)k, C.Seed ^ SWindow ^ 0xC0Fu), P.CurtainDark, P.CurtainSky, 0f, half, C.H - spTop);
                s.Height = 0f;
                // shadow under the slab transom at the top of the storey
                s.Shade(1f - 0.12f * Clamp01(1f - (C.H - y) / 0.25f), 1f);
            }
            else
            {
                float refl = 0.1f + 0.25f * (y / spTop) + 0.05f * C.Fbm(x, y, 1.5f, 2, SGlass);
                s = Sample.Make(Col.Lerp(P.Spandrel, P.CurtainSky, Clamp01(refl) * 0.35f), 0f, 0.3f, 0.85f);
                if (P.CurtainSlab && y < 0.32f)
                {
                    // exposed concrete slab edge at the floor line
                    var cs = Sample.Make(P.TrimColor * (1f + 0.03f * C.Fbm(x, y, 0.2f, 2, STrim)), 0.03f, 0f, 0.25f).In(ChTrim);
                    if (y > 0.29f) cs.Shade(0.75f, 0.5f);
                    s = cs;
                }
            }
            float mull = System.Math.Max(C.RepeatX(x, C.W, 0.07f), C.LineX(x, half, 0.05f));
            float tr = System.Math.Max(C.RepeatY(y, C.H, 0.10f), C.LineY(y, spTop, 0.06f));
            float m = System.Math.Max(mull, tr);
            if (m > 0f)
            {
                var ms = Sample.Make(P.Mullion * (1f + 0.03f * C.Fbm(x, y, 0.3f, 2, STrim)), 0.04f, 0.7f, 0.5f).In(ChTrim);
                Sample.Over(ref s, ms, m);
            }
        }

        // ------------------------------------------------------------------ trim

        private void Trim(float x, float y, ref Sample s)
        {
            var c = P.TrimColor;
            float grain = C.Fbm(x, y, 0.08f, 2, STrim);
            float low = C.FbmXY(x, y, 1.0f, 0.6f, 2, STrim + 1);
            c = c * (1f + 0.03f * grain + 0.04f * low);
            switch (P.Trim)
            {
                case TrimKind.Cornice:
                {
                    // bands bottom → top: (top edge, colour factor, height)
                    s = Sample.Make(c * 0.62f, 0.02f, 0f, 0.15f, 0f, 0.7f);
                    Band(ref s, y, 0.05f, c, 0.06f);
                    var bead = Sample.Make(c * 1.04f, 0.08f + 0.015f * (1f - System.Math.Abs((y - 0.36f) / 0.04f)), 0f, 0.25f);
                    Sample.Over(ref s, bead, Clamp01((y - 0.32f) / C.PxY + 0.5f));
                    Band(ref s, y, 0.40f, c * 0.97f, 0.07f);
                    Band(ref s, y, 0.52f, c * 0.74f, 0.075f, 0.8f);
                    Band(ref s, y, 0.56f, c * 1.08f, 0.10f);
                    s = s.In(ChTrim);
                    break;
                }
                case TrimKind.SlabEdge:
                {
                    s = Sample.Make(c, 0.03f, 0f, 0.28f);
                    float drip = C.Box(x, y, -1f, -1f, C.W + 1f, 0.03f);
                    if (drip > 0f) Sample.Over(ref s, Sample.Make(c * 0.7f, 0.02f, 0f, 0.2f, 0f, 0.8f), drip);
                    float reveal = System.Math.Max(C.LineY(y, 0.14f, 0.02f), C.LineY(y, 0.5f, 0.012f));
                    if (reveal > 0f) Sample.Over(ref s, Sample.Make(c * 0.55f, 0.015f, 0f, 0.1f, 0f, 0.7f), reveal);
                    s = s.In(ChTrim);
                    break;
                }
                case TrimKind.BrickCorbel:
                {
                    // bottom → top: brick course, projecting dentil course, brick frieze with stone brackets every
                    // metre, a cream stone coping with a drip.
                    s = Brick(x, y, P.Wall, ChWall);
                    if (y > 0.11f && y < 0.19f)
                    {
                        float dent = C.RepeatX(x, 0.2f, 0.11f);
                        var ds = Brick(x, y, P.Wall * 0.93f, ChWall);
                        ds.Height = 0.02f + 0.03f * dent;
                        ds.Shade(0.72f + 0.28f * dent, 0.6f);
                        s = ds;
                    }
                    else if (y >= 0.19f && y < 0.42f)
                    {
                        s.Shade(0.85f, 0.5f); // frieze sits in the shadow of the coping
                        float bx = Frac(x / 1.0f + 0.5f) - 0.5f;   // bracket centre every metre
                        float t = (y - 0.19f) / 0.23f;               // 0 at the bracket foot
                        float halfW = 0.035f + 0.05f * t;
                        float br = Clamp01((halfW - System.Math.Abs(bx)) / C.PxX + 0.5f);
                        if (br > 0f) Sample.Over(ref s, Sample.Make(c * (0.9f + 0.15f * t), 0.04f + 0.04f * t, 0f, 0.25f).In(ChTrim), br);
                    }
                    else if (y >= 0.42f)
                    {
                        var cop = Sample.Make(c * (y > 0.55f ? 1.08f : y < 0.46f ? 0.78f : 1f), 0.09f, 0f, 0.25f, 0f, y < 0.46f ? 0.75f : 1f).In(ChTrim);
                        Sample.Over(ref s, cop, Clamp01((y - 0.42f) / C.PxY + 0.5f));
                    }
                    break;
                }
                default: // RibbedCap: terracotta baguettes
                {
                    const float rib = 0.1f;
                    float ly = Frac(y / rib);
                    float prof = 1f - (2f * ly - 1f) * (2f * ly - 1f);
                    uint unit = Noise.Hash(Noise.Wrap(Floor(x / 1.0f), TileContext.Period(C.W, 1.0f)), 0, C.Seed ^ STrim);
                    float tone = 1f + (Noise.To01(unit) - 0.5f) * 0.08f;
                    s = Sample.Make(c * (tone * (0.78f + 0.3f * prof)), 0.02f + 0.02f * prof, 0f, 0.3f, 0f, 0.8f + 0.2f * prof).In(ChTrim);
                    break;
                }
            }
            float joint = C.RepeatX(x, P.Trim == TrimKind.RibbedCap ? 1.0f : 2.0f, 0.008f);
            if (joint > 0f) { var j = s; j.Shade(0.78f, 0.6f); j.Height -= 0.004f; Sample.Over(ref s, j, joint); }
            float streak = P.Dirt * 0.1f * Clamp01(1f - y / 0.3f) * Streaks(x, y);
            s.Shade(1f - streak, 0.3f);
        }

        private void Band(ref Sample s, float y, float bottom, Col c, float h, float ao = 1f)
            => Sample.Over(ref s, Sample.Make(c, h, 0f, 0.25f, 0f, ao), Clamp01((y - bottom) / C.PxY + 0.5f));

        // ------------------------------------------------------------------ roofs

        private void RoofGravel(float x, float y, ref Sample s)
        {
            var w = C.Worley(x, y, 0.06f, SGravel);
            float tone = 0.86f + 0.28f * Noise.To01(w.CellId);
            float warm = (Noise.To01(Noise.Mix(w.CellId)) - 0.5f) * 0.08f;
            float edge = Clamp01((w.F2 - w.F1) * 3f);
            float large = C.Fbm(x, y, 2.0f, 3, SStain);
            var c = new Col(P.RoofColor.R * (1f + warm), P.RoofColor.G, P.RoofColor.B * (1f - warm)) * (tone * (0.86f + 0.14f * edge) * (1f + 0.1f * large));
            float stain = TileContext.Smooth(0.25f, 0.6f, C.Fbm(x, y, 1.5f, 3, SStain + 1));
            s = Sample.Make(c * (1f - 0.15f * stain), 0.012f * edge, 0f, 0.1f + 0.1f * stain, 0f, 0.8f + 0.2f * edge).In(ChRoof);
        }

        private void RoofMembrane(float x, float y, ref Sample s)
        {
            int sheets = TileContext.Period(C.W, 1.0f);
            float sw = C.W / sheets;
            float so = P.MembraneMidSheetEdge ? sw * 0.5f : 0f; // sheet edges away from the tile edge
            uint hs = Noise.Hash(Noise.Wrap(Floor((x - so) / sw), sheets), 0, C.Seed ^ SGravel);
            float tone = 1f + (Noise.To01(hs) - 0.5f) * 0.05f;
            float grain = C.Value(x, y, 0.02f, SGrain), low = C.Fbm(x, y, 2.0f, 3, SStain);
            float stain = TileContext.Smooth(0.2f, 0.6f, C.Fbm(x, y, 1.2f, 3, SStain + 1));
            s = Sample.Make(P.RoofColor * (tone * (1f + 0.02f * grain + 0.05f * low) * (1f - 0.07f * stain)), 0.0005f * grain, 0f, 0.3f + 0.15f * stain);
            float seam = System.Math.Max(C.RepeatX(x, sw, 0.035f, so), 0.6f * C.RepeatY(y, C.H * 0.5f, 0.02f));
            if (seam > 0f) Sample.Over(ref s, Sample.Make(P.RoofColor * (tone * 1.06f), 0.004f, 0f, 0.35f), seam);
            s = s.In(ChRoof);
        }

        private void RoofPitched(float x, float y, ref Sample s)
        {
            if (P.StandingSeam) { RoofZinc(x, y, ref s); return; }
            int rows = TileContext.Period(C.H, 0.32f), cols = TileContext.Period(C.W, 0.25f);
            if ((rows & 1) == 1) rows++;
            float ch = C.H / rows, tw = C.W / cols;
            float fy = y / ch; int row = Floor(fy); float ly = fy - row;
            float off = (row & 1) == 1 ? tw * 0.5f : 0f;
            float fx = (x + off) / tw; int col = Floor(fx); float lx = fx - col;
            uint ht = Noise.Hash(Noise.Wrap(col, cols), Noise.Wrap(row, rows), C.Seed ^ STile);
            float tone = 0.85f + 0.27f * Noise.To01(ht);
            float curve = 1f - (2f * lx - 1f) * (2f * lx - 1f);
            float h = 0.025f * (1f - ly) + 0.012f * P.TileCurve * curve;
            float shade = (0.82f + 0.18f * (P.TileCurve * curve + (1f - P.TileCurve))) * (1f - 0.25f * TileContext.Smooth(0.8f, 1f, ly));
            var c = P.PitchedTile * (tone * shade);
            float moss = TileContext.Smooth(0.3f, 0.7f, C.Fbm(x, y, 0.8f, 3, SMoss)) * P.Dirt * 0.5f;
            c = Col.Lerp(c, new Col(0.42f, 0.44f, 0.34f), moss);
            s = Sample.Make(c, h, 0f, 0.25f + 0.1f * (1f - P.TileCurve), 0f, 1f - 0.25f * TileContext.Smooth(0.8f, 1f, ly));
            float gap = Clamp01((0.006f - System.Math.Min(lx, 1f - lx) * tw) / C.PxX + 0.5f);
            if (gap > 0f) { var gs = s; gs.Shade(0.6f); gs.Height -= 0.006f; Sample.Over(ref s, gs, gap); }
            s = s.In(ChRoof);
        }

        /// <summary>Zinc / standing-seam metal: 0.5 m pans with raised seams, faint cross joints every 2 m, a soft
        /// metallic sheen and pale oxidation streaks.</summary>
        private void RoofZinc(float x, float y, ref Sample s)
        {
            int pans = TileContext.Period(C.W, 0.5f);
            float pw = C.W / pans;
            uint hp = Noise.Hash(Noise.Wrap(Floor(x / pw), pans), 0, C.Seed ^ STile);
            float tone = 1f + (Noise.To01(hp) - 0.5f) * 0.06f;
            float streak = 0.5f + 0.5f * C.FbmXY(x, y, 0.15f, 1.2f, 3, SMoss);
            var c = P.PitchedTile * (tone * (0.94f + 0.1f * streak));
            s = Sample.Make(c, 0f, 0.55f, 0.5f);
            float seam = C.RepeatX(x, pw, 0.03f);
            if (seam > 0f) Sample.Over(ref s, Sample.Make(P.PitchedTile * (tone * 1.12f), 0.025f, 0.6f, 0.55f), seam);
            float seamSh = C.RepeatX(x, pw, 0.06f, 0.035f) * (1f - seam);
            if (seamSh > 0f) s.Shade(1f - 0.18f * seamSh, 0.5f);
            int rows = TileContext.Period(C.H, 2.0f);
            float cross = C.RepeatY(y, C.H / rows, 0.012f);
            if (cross > 0f) s.Shade(1f - 0.15f * cross, 0.5f);
            s = s.In(ChRoof);
        }

        // ------------------------------------------------------------------ ground

        private void Paving(float x, float y, ref Sample s)
        {
            int cols = TileContext.Period(C.W, P.PaverW), rows = TileContext.Period(C.H, P.PaverH);
            if ((rows & 1) == 1) rows++;
            float pw = C.W / cols, ph = C.H / rows;
            float fy = y / ph; int row = Floor(fy); float ly = (fy - row) * ph;
            float off = (row & 1) == 1 ? pw * 0.5f : 0f;
            float fx = (x + off) / pw; int col = Floor(fx); float lx = (fx - col) * pw;
            uint hp = Noise.Hash(Noise.Wrap(col, cols), Noise.Wrap(row, rows), C.Seed ^ SPaver);
            float tone = 0.9f + 0.2f * Noise.To01(hp);
            float joint = System.Math.Max(0.006f, System.Math.Min(pw, ph) * 0.04f);
            float dx = System.Math.Min(lx, pw - lx), dy = System.Math.Min(ly, ph - ly);
            float inside = Clamp01((dx - joint * 0.5f) / C.PxX + 0.5f) * Clamp01((dy - joint * 0.5f) / C.PxY + 0.5f);
            float bevel = Clamp01(System.Math.Min(dx, dy) / 0.015f);
            float grain = C.Fbm(x, y, 0.05f, 2, SGrain), dirt = C.Fbm(x, y, 2.0f, 3, SStain);
            var paver = Sample.Make(P.Paving * (tone * (1f + 0.04f * grain + 0.07f * dirt)), 0.004f * bevel + 0.0006f * grain, 0f, 0.2f);
            var j = Sample.Make(Col.Lerp(P.PavingJoint, P.GrassB, 0.15f) * (1f + 0.05f * grain), -0.004f, 0f, 0.05f, 0f, 0.75f);
            Sample.Over(ref j, paver, inside);
            s = j;
        }

        private void Asphalt(float x, float y, ref Sample s)
        {
            float low = C.Fbm(x, y, 3.0f, 3, SStain);
            float grain = C.Value(x, y, 0.015f, SGrain);
            float speck = C.Value(x, y, 0.008f, SGrain + 1);
            float lighter = speck > 0.55f ? 1.18f : 1f;
            float stall = TileContext.Smooth(1.5f, 2.5f, y) * (1f - TileContext.Smooth(4.5f, 5.5f, y));
            float oil = TileContext.Smooth(0.3f, 0.65f, C.Fbm(x, y, 0.6f, 3, SStain + 2)) * stall;
            var c = P.Asphalt * ((1f + 0.06f * low + 0.05f * grain) * lighter * (1f - 0.2f * oil));
            s = Sample.Make(c, 0.0015f * grain + 0.001f * speck, 0f, 0.12f + 0.2f * oil);
            // faint, worn stall dividers every 8/3 m, 5 m long
            float line = C.RepeatX(x, C.W / TileContext.Period(C.W, 2.6f), 0.1f) * C.Box(0.5f * C.W, y, 0f, 1.0f, C.W, 6.0f);
            if (line > 0f)
            {
                float wear = Clamp01(0.45f + 0.55f * C.Fbm(x, y, 0.15f, 3, SStain + 3));
                s.Tint(P.ParkingLine, 0.5f * line * wear);
                s.Height += 0.0006f * line;
            }
        }

        /// <summary>Asphalt without the stall dividers of the generic Asphalt tile.</summary>
        private Sample PlainAsphalt(float x, float y, float oilBand)
        {
            float low = C.Fbm(x, y, 3.0f, 3, SStain);
            float grain = C.Value(x, y, 0.015f, SGrain);
            float speck = C.Value(x, y, 0.008f, SGrain + 1);
            float lighter = speck > 0.55f ? 1.18f : 1f;
            float oil = TileContext.Smooth(0.3f, 0.65f, C.Fbm(x, y, 0.6f, 3, SStain + 2)) * oilBand;
            var c = P.Asphalt * ((1f + 0.06f * low + 0.05f * grain) * lighter * (1f - 0.2f * oil));
            return Sample.Make(c, 0.0015f * grain + 0.001f * speck, 0f, 0.12f + 0.2f * oil);
        }

        private void Paint(ref Sample s, float x, float y, float coverage)
        {
            if (coverage <= 0f) return;
            float wear = Clamp01(0.55f + 0.45f * C.Fbm(x, y, 0.15f, 3, SStain + 3));
            s.Tint(P.ParkingLine, 0.85f * coverage * wear);
            s.Height += 0.0006f * coverage;
        }

        /// <summary>Road cell, lane along y: dashed centre line at x = 4 m (1.33 m dashes every 2.67 m); faint tyre
        /// polish either side. x &lt; 3.2 m stays plain (junction cells map only that strip).</summary>
        private void Driveway(float x, float y, ref Sample s)
        {
            float track = System.Math.Max(C.LineX(x, 5.6f, 0.9f), 0f) * 0.5f;
            s = PlainAsphalt(x, y, track);
            const float period = 8f / 3f; // three dashes per tile so it repeats seamlessly
            float dash = C.LineX(x, 4f, 0.14f) * C.Box(4f, TileContext.Frac(y / period) * period, 3.9f, 0.67f, 4.1f, 2.0f);
            Paint(ref s, x, y, dash);
        }

        /// <summary>Parking cell, aisle at y = 0: two 4 m wide bays, dividers at x = 0, 4, 8 from y = 0.4 to 5.6 m,
        /// an end line at y = 5.6 m, oil stains where engines stand.</summary>
        private void ParkingBay(float x, float y, ref Sample s)
        {
            float stall = TileContext.Smooth(1.0f, 2.0f, y) * (1f - TileContext.Smooth(4.0f, 5.0f, y));
            s = PlainAsphalt(x, y, stall);
            const float lw = 0.12f;
            float along = C.Box(x, y, -1f, 0.4f, 9f, 5.6f + lw * 0.5f);
            float div = System.Math.Max(System.Math.Max(C.LineX(x, 0f, lw), C.LineX(x, 8f, lw)), C.LineX(x, 4f, lw)) * along;
            float end = C.LineY(y, 5.6f, lw);
            Paint(ref s, x, y, System.Math.Max(div, end));
        }

        private void Grass(float x, float y, ref Sample s)
        {
            float large = C.Fbm(x, y, 2.5f, 3, SGrass);
            float mid = C.Fbm(x, y, 0.5f, 2, SGrass + 1);
            float fine = C.Value(x, y, 0.03f, SGrass + 2);
            float finer = C.Value(x, y, 0.012f, SGrass + 3);
            var c = Col.Lerp(P.GrassB, P.GrassA, 0.5f + 0.5f * large);
            float dry = TileContext.Smooth(0.35f, 0.75f, C.Fbm(x, y, 1.8f, 2, SGrass + 4)) * 0.6f;
            c = Col.Lerp(c, P.GrassDry, dry);
            c = c * (0.86f + 0.12f * mid + 0.1f * fine + 0.08f * finer);
            s = Sample.Make(c, 0.02f * mid + 0.008f * fine + 0.004f * finer, 0f, 0.08f, 0f, 0.9f + 0.1f * fine);
            if (P.Shrubs)
            {
                // Unkempt garden look: a few flat patches of bare soil. NO painted shrub/tree clumps any more: gardens
                // and courtyards get real vanilla trees and bushes as building sub-objects (Props/PropPlanner), and
                // a flat image of foliage under them read as fake from street level.
                float soil = TileContext.Smooth(0.55f, 0.8f, C.Fbm(x, y, 1.4f, 3, SShrub)) * 0.45f;
                if (soil > 0f) s = Sample.Make(Col.Lerp(c, P.GrassDry * 0.75f, soil), 0.01f * mid, 0f, 0.06f, 0f, 0.95f);
            }
        }

        private void Mechanical(float x, float y, ref Sample s)
        {
            int slats = TileContext.Period(C.H, 0.1f);
            float sh = C.H / slats;
            float ly = Frac(y / sh);
            float shade = (0.62f + 0.38f * ly) * (ly < 0.15f ? 0.6f : 1f);
            float grime = P.Dirt * 0.12f * Streaks(x, y) * Clamp01(1f - y / C.H);
            s = Sample.Make(P.Mechanical * (shade * (1f - grime)), 0.02f * ly, P.MechMetallic, 0.45f, 0f, ly < 0.15f ? 0.6f : 1f);
            float frame = System.Math.Max(System.Math.Max(C.RepeatX(x, C.W, 0.06f), C.RepeatY(y, C.H, 0.06f)), C.RepeatX(x, 1.0f, 0.04f));
            if (frame > 0f) Sample.Over(ref s, Sample.Make(P.Mechanical * (0.85f - grime), 0.03f, P.MechMetallic, 0.5f), frame);
        }
    }
}
