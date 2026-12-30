using Architecte.Core.Math;
using Architecte.Core.Textures;

namespace Architecte.Core.Geometry
{
    /// <summary>LOD0 facade relief knobs (per style). Budgets keep big towers affordable (RTX 2060 class GPUs):
    /// openings get full relief while the triangles added by relief (beyond the flat bay) stay under
    /// <see cref="MaxReliefTriangles"/>; after that they only get glass (flat painted bay + glass panes, for night
    /// lights) while those stay under <see cref="MaxGlassTriangles"/>; the rest stay flat painted as before.
    /// Volumes are meshed base first, so podiums and lower floors get the relief.</summary>
    public sealed class ReliefOptions
    {
        public bool Enabled { get; set; } = true;
        public int MaxReliefTriangles { get; set; } = 6000;
        public int MaxGlassTriangles { get; set; } = 3000;
        /// <summary>Balcony slabs + balustrades, planter boxes and door canopies.</summary>
        public bool Extras { get; set; } = true;
        /// <summary>Vertical mullion fins on curtain walls.</summary>
        public bool CurtainFins { get; set; } = true;
        public float FinDepth { get; set; } = 0.14f;
        public float FinWidth { get; set; } = 0.08f;
        /// <summary>Glass sits this far in front of the painted frame plane (so the frame bars show around it).</summary>
        public float GlassOffset { get; set; } = 0.012f;
    }

    /// <summary>State of one mesh build: openings of the theme, budgets used so far, room counter.</summary>
    public sealed class ReliefContext
    {
        public FacadeOpenings Openings { get; }
        public ReliefOptions Options { get; }
        /// <summary>Extras never reach past this rectangle (the lot).</summary>
        public RectXZ Lot { get; }
        public int ReliefOpenings { get; internal set; }
        public int GlassOpenings { get; internal set; }
        /// <summary>Triangles added by full relief beyond the flat bays they replace.</summary>
        public int ReliefTriangles { get; internal set; }
        /// <summary>Triangles of glass-only bays beyond the flat bays.</summary>
        public int GlassTriangles { get; internal set; }
        public int Rooms { get; internal set; }
        /// <summary>True for points inside a massing volume (set by the mesher): continuous balconies close their ends only
        /// where the run ends in the open, not against a neighbouring wing.</summary>
        public System.Func<Vec3, bool>? InsideVolume { get; set; }

        public ReliefContext(FacadeOpenings openings, ReliefOptions options, RectXZ lot)
        {
            Openings = openings; Options = options; Lot = lot;
        }

        /// <summary>Free space in front of a face up to the lot edge (metres).</summary>
        public float Room(WallFace face)
        {
            switch (face.Side)
            {
                case FaceSide.Front: return face.Origin.Z - Lot.MinZ;
                case FaceSide.Back: return Lot.MaxZ - face.Origin.Z;
                case FaceSide.Left: return face.Origin.X - Lot.MinX;
                default: return Lot.MaxX - face.Origin.X;
            }
        }
    }

    /// <summary>Turns one facade bay with an opening into geometry: the wall around the opening (same tile, same
    /// UVs as the flat bay, so the painted surround stays), reveals, the frame plane recessed by the opening depth
    /// (painted frame and bars), glass panes on <see cref="MeshData.WindowSubMesh"/>, an extruded sill, and the
    /// style's extras (balcony, planter, canopy) or curtain-wall fins. Winding follows <see cref="MeshBuilder"/>:
    /// for a quad (bl, br, tr, tl), Cross(tl - bl, br - bl) is the outward normal, and Cross(up, U) = N on a face.</summary>
    public static class FacadeRelief
    {
        private const float Eps = 1e-3f;

        /// <summary>Emits the bay [u0,u1] x [y0,y1] of a face showing tile 'kind'. Returns false if the bay has no
        /// opening or the budget is spent (the caller then emits the flat quad).</summary>
        public static bool TryEmitBay(MeshBuilder mb, WallFace face, float u0, float u1, float y0, float y1, SurfaceKind kind, ReliefContext ctx)
        {
            var op = ctx.Openings[kind];
            if (op == null || !ctx.Options.Enabled) return false;
            bool curtain = op.Depth <= Eps;
            bool full = !curtain && ctx.ReliefTriangles < ctx.Options.MaxReliefTriangles;
            // Faces flush with the lot edge (party / side-street walls) have no room in front: nothing may stick out
            // past the lot, so a flat bay cannot carry glass in front of it (it stays a plain painted quad).
            float room = ctx.Room(face);
            bool glass = full || (ctx.GlassTriangles < ctx.Options.MaxGlassTriangles && room >= ctx.Options.GlassOffset);
            if (!full && !glass) return false;
            float bw = u1 - u0, h = y1 - y0;
            if (bw < 1f || h < 1.5f) return false;

            float U(float s) => u0 + s * bw;
            float Y(float t) => y0 + t * h;
            var r = op.Rect;
            float ua = U(r.S0), ub = U(r.S1), ya = Y(r.T0), yb = Y(r.T1);
            var tile = mb.Atlas.TileWorldSize(kind);
            var cs = mb.Color;
            var sub = mb.SubMesh;
            var tris0 = mb.Mesh.TriangleCount;

            float glassOutset;
            if (full)
            {
                ctx.ReliefOpenings++;
                float d = op.Depth;
                // Wall around the opening: same tile coordinates as the flat bay would have.
                Quad(mb, face, u0, ua, y0, y1, 0f, kind, 0f, 0f, r.S0, 1f);
                Quad(mb, face, ub, u1, y0, y1, 0f, kind, r.S1, 0f, 1f, 1f);
                if (ya > y0 + Eps) Quad(mb, face, ua, ub, y0, ya, 0f, kind, r.S0, 0f, r.S1, r.T0);
                if (yb < y1 - Eps) Quad(mb, face, ua, ub, yb, y1, 0f, kind, r.S0, r.T1, r.S1, 1f);
                // Frame plane (painted frame, bars and glass behind the glass panes).
                Quad(mb, face, ua, ub, ya, yb, -d, kind, r.S0, r.T0, r.S1, r.T1);

                // Reveal surfaces: wall-family tiles use the plain wall, ground tiles a strip of their own surround.
                bool wallFamily = kind == SurfaceKind.WallWindowed || kind == SurfaceKind.WallWindowedAlt;
                var rk = wallFamily ? SurfaceKind.WallPlain : kind;
                var rt = mb.Atlas.TileWorldSize(rk);
                float js0, js1, jt0 = r.T0, jt1 = r.T1;        // jambs
                float hs0 = r.S0, hs1 = r.S1, ht0, ht1;        // head / bottom
                if (wallFamily) { js0 = 0.02f; js1 = 0.02f + d / rt.X; ht0 = 0.02f; ht1 = 0.02f + d / rt.Y; }
                else
                {
                    js0 = System.Math.Max(0f, r.S0 - 0.06f / tile.X); js1 = r.S0;
                    ht0 = r.T1; ht1 = System.Math.Min(1f, r.T1 + 0.06f / tile.Y);
                }
                // Left jamb (normal +U): right direction = -N.
                mb.AddQuad(face.Point(ua, ya, 0f), face.Point(ua, ya, -d), face.Point(ua, yb, -d), face.Point(ua, yb, 0f), rk, js0, jt0, js1, jt1);
                // Right jamb (normal -U): right direction = +N.
                mb.AddQuad(face.Point(ub, ya, -d), face.Point(ub, ya, 0f), face.Point(ub, yb, 0f), face.Point(ub, yb, -d), rk, js0, jt0, js1, jt1);
                // Head soffit (normal down).
                mb.AddQuad(face.Point(ua, yb, -d), face.Point(ub, yb, -d), face.Point(ub, yb, 0f), face.Point(ua, yb, 0f), rk, hs0, ht0, hs1, ht1);

                if (op.Sill)
                {
                    float ov = op.SillOverhangMetres, sh = op.SillHeightMetres, p = System.Math.Min(op.SillProjection, room);
                    float ss0 = System.Math.Max(0f, r.S0 - ov / tile.X), ss1 = System.Math.Min(1f, r.S1 + ov / tile.X);
                    float st0 = System.Math.Max(0f, r.T0 - sh / tile.Y), st1 = r.T0;
                    float sa = ua - ov, sb = ub + ov, sy = ya - sh;
                    Up(mb, face, ua, ub, ya, -d, 0f, kind, ss0, st0, ss1, st1);            // inside the opening
                    if (p > Eps)
                    {
                        Up(mb, face, sa, sb, ya, 0f, p, kind, ss0, st0, ss1, st1);         // projecting part
                        Quad(mb, face, sa, sb, sy, ya, p, kind, ss0, st0, ss1, st1);       // front
                    }
                    // (6 cm underside and end caps are not worth their triangles at game distances)
                }
                else if (!(op.Door && r.T0 <= Eps))
                {
                    float bt0 = wallFamily ? ht0 : System.Math.Max(0f, r.T0 - 0.06f / tile.Y), bt1 = wallFamily ? ht1 : r.T0;
                    Up(mb, face, ua, ub, ya, -d, 0f, rk, hs0, bt0, hs1, bt1);
                }

                if (ctx.Options.Extras && op.Extra != OpeningExtra.None) EmitExtra(mb, face, op, kind, U, Y, ctx);
                glassOutset = -d + ctx.Options.GlassOffset;
            }
            else
            {
                // Flat painted bay as before.
                Quad(mb, face, u0, u1, y0, y1, 0f, kind, 0f, 0f, 1f, 1f);
                glassOutset = ctx.Options.GlassOffset;
            }
            if (curtain && ctx.Options.CurtainFins) EmitFin(mb, face, u0, y0, y1, ctx);

            if (glass)
            {
                ctx.GlassOpenings++;
                EmitGlass(mb, face, op, kind, U, Y, y0, y1, glassOutset, ctx);
            }
            mb.Color = cs; mb.SubMesh = sub;
            var added = mb.Mesh.TriangleCount - tris0 - 2;
            if (full) ctx.ReliefTriangles += added; else ctx.GlassTriangles += added;
            return true;
        }

        // ------------------------------------------------------------------ glass

        private static void EmitGlass(MeshBuilder mb, WallFace face, TileOpening op, SurfaceKind kind, System.Func<float, float> U, System.Func<float, float> Y,
            float y0, float y1, float outset, ReliefContext ctx)
        {
            if (op.Panes.Count == 0) return;
            // Window bounds = union of the panes; room = window +-5 cm sideways, the storey vertically (as vanilla).
            float wu0 = float.MaxValue, wu1 = float.MinValue;
            foreach (var p in op.Panes) { wu0 = System.Math.Min(wu0, U(p.S0)); wu1 = System.Math.Max(wu1, U(p.S1)); }
            float wc = (wu0 + wu1) * 0.5f, ww = System.Math.Max(0.05f, wu1 - wu0), rw = ww + 0.1f;
            float rc = (y0 + y1) * 0.5f, rh = System.Math.Max(0.5f, y1 - y0);
            var room = ctx.Rooms++;
            var roomId = RoomId(room, face.Side);
            var prev = mb.SubMesh;
            mb.SubMesh = MeshData.WindowSubMesh;
            var m = mb.Mesh;
            foreach (var p in op.Panes)
            {
                float a = U(p.S0), b = U(p.S1), c = Y(p.T0), e = Y(p.T1);
                mb.AddQuad(face.Point(a, c, outset), face.Point(b, c, outset), face.Point(b, e, outset), face.Point(a, e, outset), kind, p.S0, p.T0, p.S1, p.T1);
                var first = m.VertexCount - 4;
                float[] us = { a, b, b, a }, ys = { c, c, e, e };
                for (var k = 0; k < 4; k++)
                {
                    float du = us[k] - wc, dy = ys[k] - rc;
                    m.SetWindow(first + k, new MeshData.WindowVertex
                    {
                        Interior = new Vec4(Clamp01(0.5f + du / (ww * 1.0001f)), Clamp01(0.5f - dy / (rh * 1.0001f)), 0.5f - du / (rw * 1.0001f), 1f),
                        RoomId = roomId,
                        WindowIndex = room,
                    });
                }
            }
            mb.SubMesh = prev;
        }

        /// <summary>Deterministic interior-atlas cell (5 x 5) per room.</summary>
        public static int RoomId(int room, FaceSide side)
        {
            uint h = (uint)room * 2654435761u ^ ((uint)side + 1u) * 40503u;
            h ^= h >> 15; h *= 2246822519u; h ^= h >> 13;
            return (int)(h % 25u);
        }

        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);

        // ------------------------------------------------------------------ extras

        private static void EmitExtra(MeshBuilder mb, WallFace face, TileOpening op, SurfaceKind kind, System.Func<float, float> U, System.Func<float, float> Y, ReliefContext ctx)
        {
            float room = ctx.Room(face);
            float D = System.Math.Min(op.ExtraDepth, room - 0.02f);
            if (D < 0.2f) return;
            var e = op.ExtraRect;
            float a = U(e.S0), b = U(e.S1), y0 = Y(e.T0), y1 = Y(e.T1);
            switch (op.Extra)
            {
                case OpeningExtra.Balcony:
                {
                    if (op.Continuous) { EmitContinuousBalcony(mb, face, op, kind, a, b, y0, y1, D, ctx); break; }
                    // Slab.
                    Quad(mb, face, a, b, y0, y1, D, kind, e.S0, e.T0, e.S1, e.T1);
                    Up(mb, face, a, b, y1, 0f, D, kind, e.S0, e.T0, e.S1, e.T1);
                    Down(mb, face, a, b, y0, 0f, D, kind, e.S0, e.T0, e.S1, e.T1);
                    CapMinusU(mb, face, a, y0, y1, 0f, D, kind, e.S0, e.T0, e.S0 + 0.01f, e.T1);
                    CapPlusU(mb, face, b, y0, y1, 0f, D, kind, e.S1 - 0.01f, e.T0, e.S1, e.T1);
                    // Balustrade on the slab edge (front) and both sides: thin panels showing the painted railing.
                    float t = 0.06f, top = y1 + op.BalustradeHeight;
                    var br = op.BalustradeRect;
                    float side = System.Math.Min(0.25f, br.Width * 0.25f);
                    Quad(mb, face, a, b, y1, top, D, kind, br.S0, br.T0, br.S1, br.T1);
                    QuadBack(mb, face, a + t, b - t, y1, top, D - t, kind, br.S0, br.T0, br.S1, br.T1);
                    Up(mb, face, a, b, top, D - t, D, SurfaceKind.Trim, 0f, 0.6f, 1f, 0.75f);
                    CapMinusU(mb, face, a, y1, top, 0f, D, kind, br.S0, br.T0, br.S0 + side, br.T1);
                    CapPlusU(mb, face, a + t, y1, top, 0f, D - t, kind, br.S0, br.T0, br.S0 + side, br.T1);
                    CapPlusU(mb, face, b, y1, top, 0f, D, kind, br.S1 - side, br.T0, br.S1, br.T1);
                    CapMinusU(mb, face, b - t, y1, top, 0f, D - t, kind, br.S1 - side, br.T0, br.S1, br.T1);
                    Up(mb, face, a, a + t, top, 0f, D - t, SurfaceKind.Trim, 0f, 0.6f, 0.1f, 0.75f);
                    Up(mb, face, b - t, b, top, 0f, D - t, SurfaceKind.Trim, 0f, 0.6f, 0.1f, 0.75f);
                    break;
                }
                case OpeningExtra.Planter:
                {
                    Quad(mb, face, a, b, y0, y1, D, kind, e.S0, e.T0, e.S1, e.T1);
                    Up(mb, face, a, b, y1, 0f, D, SurfaceKind.Grass, 0.1f, 0.1f, 0.1f + (b - a) / 8f, 0.1f + D / 8f);
                    CapMinusU(mb, face, a, y0, y1, 0f, D, kind, e.S0, e.T0, e.S0 + 0.02f, e.T1);
                    CapPlusU(mb, face, b, y0, y1, 0f, D, kind, e.S1 - 0.02f, e.T0, e.S1, e.T1);
                    Down(mb, face, a, b, y0, 0f, D, kind, e.S0, e.T0, e.S1, e.T0 + 0.02f);
                    break;
                }
                case OpeningExtra.Canopy:
                {
                    Quad(mb, face, a, b, y0, y1, D, kind, e.S0, e.T0, e.S1, e.T1);
                    Up(mb, face, a, b, y1, 0f, D, kind, e.S0, e.T0, e.S1, e.T1);
                    Down(mb, face, a, b, y0, 0f, D, kind, e.S0, e.T0, e.S1, e.T1);
                    CapMinusU(mb, face, a, y0, y1, 0f, D, kind, e.S0, e.T0, e.S0 + 0.02f, e.T1);
                    CapPlusU(mb, face, b, y0, y1, 0f, D, kind, e.S1 - 0.02f, e.T0, e.S1, e.T1);
                    break;
                }
            }
        }

        /// <summary>One bay of a continuous balcony: slab and front balustrade over the whole bay; end caps and side
        /// balustrades only where the balcony run ends (the face ends).</summary>
        private static void EmitContinuousBalcony(MeshBuilder mb, WallFace face, TileOpening op, SurfaceKind kind, float a, float b, float y0, float y1, float D, ReliefContext ctx)
        {
            var e = op.ExtraRect;
            float yMid = (y0 + y1) * 0.5f;
            bool endA = a <= Eps && !(ctx.InsideVolume?.Invoke(face.Point(a - 0.05f, yMid, D * 0.5f)) ?? false);
            bool endB = b >= face.Length - Eps && !(ctx.InsideVolume?.Invoke(face.Point(b + 0.05f, yMid, D * 0.5f)) ?? false);
            Quad(mb, face, a, b, y0, y1, D, kind, e.S0, e.T0, e.S1, e.T1);
            Up(mb, face, a, b, y1, 0f, D, kind, e.S0, e.T0, e.S1, e.T1);
            Down(mb, face, a, b, y0, 0f, D, kind, e.S0, e.T0, e.S1, e.T1);
            float t = 0.05f, top = y1 + op.BalustradeHeight;
            var br = op.BalustradeRect;
            Quad(mb, face, a, b, y1, top, D, kind, br.S0, br.T0, br.S1, br.T1);
            QuadBack(mb, face, a, b, y1, top, D - t, kind, br.S0, br.T0, br.S1, br.T1);
            Up(mb, face, a, b, top, D - t, D, SurfaceKind.Trim, 0f, 0.6f, 1f, 0.75f);
            float side = System.Math.Min(0.25f, br.Width * 0.25f);
            if (endA)
            {
                CapMinusU(mb, face, a, y0, y1, 0f, D, kind, e.S0, e.T0, e.S0 + 0.01f, e.T1);
                CapMinusU(mb, face, a, y1, top, 0f, D, kind, br.S0, br.T0, br.S0 + side, br.T1);
                CapPlusU(mb, face, a + t, y1, top, 0f, D - t, kind, br.S0, br.T0, br.S0 + side, br.T1);
            }
            if (endB)
            {
                CapPlusU(mb, face, b, y0, y1, 0f, D, kind, e.S1 - 0.01f, e.T0, e.S1, e.T1);
                CapPlusU(mb, face, b, y1, top, 0f, D, kind, br.S1 - side, br.T0, br.S1, br.T1);
                CapMinusU(mb, face, b - t, y1, top, 0f, D - t, kind, br.S1 - side, br.T0, br.S1, br.T1);
            }
        }

        /// <summary>Mullion fin at the left edge of a curtain bay (not at the face's own start).</summary>
        private static void EmitFin(MeshBuilder mb, WallFace face, float u, float y0, float y1, ReliefContext ctx)
        {
            if (u < 0.3f || u > face.Length - 0.3f) return;
            float hw = ctx.Options.FinWidth * 0.5f, d = System.Math.Min(ctx.Options.FinDepth, ctx.Room(face) - 0.02f);
            if (d < 0.05f) return;
            const SurfaceKind k = SurfaceKind.CurtainWall;
            const float s0 = 0.001f, s1 = 0.008f; // mullion strip at the tile's left edge
            Quad(mb, face, u - hw, u + hw, y0, y1, d, k, s0, 0f, s1, 1f);
            CapMinusU(mb, face, u - hw, y0, y1, 0f, d, k, s0, 0f, s1, 1f);
            CapPlusU(mb, face, u + hw, y0, y1, 0f, d, k, s0, 0f, s1, 1f);
            Up(mb, face, u - hw, u + hw, y1, 0f, d, k, s0, 0.95f, s1, 1f);
        }

        // ------------------------------------------------------------------ primitives (face-local)

        /// <summary>Quad parallel to the face (normal N) at the given outset.</summary>
        private static void Quad(MeshBuilder mb, WallFace f, float a, float b, float y0, float y1, float o, SurfaceKind k, float s0, float t0, float s1, float t1)
        {
            if (b - a <= Eps || y1 - y0 <= Eps) return;
            mb.AddQuad(f.Point(a, y0, o), f.Point(b, y0, o), f.Point(b, y1, o), f.Point(a, y1, o), k, s0, t0, s1, t1);
        }

        /// <summary>Quad parallel to the face looking back at it (normal -N).</summary>
        private static void QuadBack(MeshBuilder mb, WallFace f, float a, float b, float y0, float y1, float o, SurfaceKind k, float s0, float t0, float s1, float t1)
        {
            if (b - a <= Eps || y1 - y0 <= Eps) return;
            mb.AddQuad(f.Point(b, y0, o), f.Point(a, y0, o), f.Point(a, y1, o), f.Point(b, y1, o), k, s0, t0, s1, t1);
        }

        /// <summary>Horizontal quad facing up at height y from outset o0 (back) to o1 (front).</summary>
        private static void Up(MeshBuilder mb, WallFace f, float a, float b, float y, float o0, float o1, SurfaceKind k, float s0, float t0, float s1, float t1)
        {
            if (b - a <= Eps || o1 - o0 <= Eps) return;
            mb.AddQuad(f.Point(a, y, o1), f.Point(b, y, o1), f.Point(b, y, o0), f.Point(a, y, o0), k, s0, t0, s1, t1);
        }

        /// <summary>Horizontal quad facing down.</summary>
        private static void Down(MeshBuilder mb, WallFace f, float a, float b, float y, float o0, float o1, SurfaceKind k, float s0, float t0, float s1, float t1)
        {
            if (b - a <= Eps || o1 - o0 <= Eps) return;
            mb.AddQuad(f.Point(a, y, o0), f.Point(b, y, o0), f.Point(b, y, o1), f.Point(a, y, o1), k, s0, t0, s1, t1);
        }

        /// <summary>Vertical end cap at u facing -U, spanning outsets o0..o1.</summary>
        private static void CapMinusU(MeshBuilder mb, WallFace f, float u, float y0, float y1, float o0, float o1, SurfaceKind k, float s0, float t0, float s1, float t1)
        {
            if (y1 - y0 <= Eps || o1 - o0 <= Eps) return;
            mb.AddQuad(f.Point(u, y0, o0), f.Point(u, y0, o1), f.Point(u, y1, o1), f.Point(u, y1, o0), k, s0, t0, s1, t1);
        }

        /// <summary>Vertical end cap at u facing +U.</summary>
        private static void CapPlusU(MeshBuilder mb, WallFace f, float u, float y0, float y1, float o0, float o1, SurfaceKind k, float s0, float t0, float s1, float t1)
        {
            if (y1 - y0 <= Eps || o1 - o0 <= Eps) return;
            mb.AddQuad(f.Point(u, y0, o1), f.Point(u, y0, o0), f.Point(u, y1, o0), f.Point(u, y1, o1), k, s0, t0, s1, t1);
        }
    }
}
