using System;
using System.Collections.Generic;
using Architecte.Core.Generation;
using Architecte.Core.Geometry;
using Architecte.Core.Layout;
using Architecte.Core.Massing;
using Architecte.Core.Math;
using Architecte.Core.Textures;

namespace Architecte.Core.Lod
{
    /// <summary>Builds LOD1..LOD3 from the massing (cleaner and cheaper than decimating LOD0):
    /// <list type="bullet">
    /// <item>LOD1: one box per volume, walls in FarFacade chunks (4 bays x 4 storeys, partial tiles at the
    /// ends), roofs in Roof tiles, hidden faces cut away (coplanar touching walls, covered roofs, overlaps),
    /// no bottoms, lot ground as a few material quads. Kept to &lt;= 25 % of LOD0 triangles via fallbacks.</item>
    /// <item>LOD2: volumes merged into &lt;= 12 boxes (20 on lots beyond 8x6), faces in whole FarFacade/roof tiles stretched within
    /// ±35 % (at most 8 x 8 per face), no ground.</item>
    /// <item>LOD3: one box (tallest silhouette blended towards the full footprint), 10 triangles.</item>
    /// </list>
    /// Every LOD is clamped to LOD0's bounds and triangle counts never increase with the LOD index.
    /// Deterministic: no hashing, no dictionaries, fixed iteration order.</summary>
    public sealed class MassingLodGenerator : ILodGenerator
    {
        public MassingLodOptions Options { get; }

        public MassingLodGenerator() : this(new MassingLodOptions()) { }
        public MassingLodGenerator(MassingLodOptions options) { Options = options ?? throw new ArgumentNullException(nameof(options)); }

        public IReadOnlyList<MeshData> Generate(MeshData lod0, BuildingMassing massing, LotLayout layout, IAtlasLayout atlas)
        {
            if (atlas == null) throw new ArgumentNullException(nameof(atlas));
            var boxes = ToBoxes(massing, lod0);
            if (boxes.Count == 0) return new[] { new MeshData(), new MeshData(), new MeshData() };

            int lod0Tris = lod0?.TriangleCount ?? int.MaxValue;
            if (lod0Tris == 0) lod0Tris = int.MaxValue;

            // LOD3 first: it is the floor for everything else.
            var lod3 = BuildLod3(boxes, atlas);

            // LOD2.
            var merged = MergeBoxes(boxes, Options, layout != null && LotLayout.IsLarge(layout.Width, layout.Depth) ? Options.Lod2MaxBoxesLarge : Options.Lod2MaxBoxes);
            var lod2 = Emit(merged, atlas, FaceTiling.Fitted);

            // LOD1 candidates, most detailed first.
            var groundFull = BuildGround(layout, boxes, lod0, atlas, true);
            var groundSimple = BuildGround(layout, boxes, lod0, atlas, false);
            var candidates = new List<MeshData>
            {
                WithGround(Emit(boxes, atlas, FaceTiling.Detailed), groundFull, atlas),
                WithGround(Emit(boxes, atlas, FaceTiling.Detailed), groundSimple, atlas),
                WithGround(Emit(boxes, atlas, FaceTiling.OneTilePerFace), groundSimple, atlas),
                Emit(boxes, atlas, FaceTiling.OneTilePerFace),
            };
            long budget = lod0Tris == int.MaxValue ? long.MaxValue : (long)System.Math.Floor(lod0Tris * Options.Lod1MaxTriangleFraction);
            MeshData? lod1 = null;
            foreach (var c in candidates) if (c.TriangleCount <= budget) { lod1 = c; break; }
            if (lod1 == null)
            {
                // Tiny LOD0: pick the richest candidate that is still below LOD0, else the cheapest.
                foreach (var c in candidates) if (c.TriangleCount < lod0Tris) { lod1 = c; break; }
                lod1 ??= candidates[candidates.Count - 1];
            }

            // Enforce monotonic triangle counts.
            if (lod2.TriangleCount >= lod1.TriangleCount) lod2 = Emit(merged, atlas, FaceTiling.OneTilePerFace);
            if (lod2.TriangleCount > lod1.TriangleCount) lod2 = Clone(lod3);
            if (lod3.TriangleCount > lod2.TriangleCount) lod3 = Clone(lod2);
            return new[] { lod1, lod2, lod3 };
        }

        /// <summary>Volumes as boxes, clamped to LOD0 bounds (so LOD bounds never exceed LOD0's).</summary>
        public List<LodBox> ToBoxes(BuildingMassing massing, MeshData? lod0)
        {
            var list = new List<LodBox>();
            if (massing == null) return list;
            bool clamp = lod0 != null && lod0.VertexCount > 0;
            Vec3 bmin = default, bmax = default;
            if (clamp) { var b = lod0!.Bounds(); bmin = b.min; bmax = b.max; }
            foreach (var v in massing.Volumes)
            {
                var box = LodBox.FromVolume(v);
                if (clamp) box = box.Clamp(bmin, bmax);
                if (box.IsEmpty(Options.Epsilon)) continue;
                list.Add(box);
            }
            return list;
        }

        private MeshData Emit(IReadOnlyList<LodBox> boxes, IAtlasLayout atlas, FaceTiling tiling)
        {
            var m = new MeshData();
            LodFaceEmitter.EmitBoxes(m, boxes, atlas, tiling, Options, removeHidden: true);
            return m;
        }

        private MeshData WithGround(MeshData m, List<(RectXZ rect, SurfaceKind kind)> ground, IAtlasLayout atlas)
        {
            foreach (var (r, kind) in ground) LodFaceEmitter.EmitGround(m, r, Options.GroundY, atlas[kind]);
            return m;
        }

        private static MeshData Clone(MeshData m) { var c = new MeshData(); c.Append(m); return c; }

        // ---------------------------------------------------------------- ground

        private static SurfaceKind GroundKind(CellFunction f)
        {
            switch (f)
            {
                case CellFunction.Parking:
                case CellFunction.ServiceBay:
                case CellFunction.Road: return SurfaceKind.Asphalt;
                case CellFunction.Garden:
                case CellFunction.Courtyard: return SurfaceKind.Grass;
                default: return SurfaceKind.Paving;
            }
        }

        /// <summary>Ground rectangles: greedy merge per material over lot cells; cells hidden under a
        /// ground-standing volume act as wildcards. Too many rectangles (or !perMaterial) -> one Paving quad.
        /// Clipped to LOD0's XZ bounds.</summary>
        internal List<(RectXZ rect, SurfaceKind kind)> BuildGround(LotLayout? layout, List<LodBox> boxes, MeshData? lod0, IAtlasLayout atlas, bool perMaterial)
        {
            var result = new List<(RectXZ, SurfaceKind)>();
            if (layout == null) return result;
            RectXZ clip = layout.Bounds;
            if (lod0 != null && lod0.VertexCount > 0)
            {
                var (mn, mx) = lod0.Bounds();
                if (mn.Y > Options.GroundY || mx.Y < Options.GroundY) return result; // LOD0 has no ground level
                clip = new RectXZ(System.Math.Max(clip.MinX, mn.X), System.Math.Max(clip.MinZ, mn.Z), System.Math.Min(clip.MaxX, mx.X), System.Math.Min(clip.MaxZ, mx.Z));
                if (clip.Width <= Options.Epsilon || clip.Depth <= Options.Epsilon) return result;
            }

            int w = layout.Width, d = layout.Depth;
            // -1 = hidden (wildcard), else (int)SurfaceKind.
            var mat = new int[w * d];
            var allHidden = true;
            for (var z = 0; z < d; z++)
                for (var x = 0; x < w; x++)
                {
                    var cell = LotLayout.CellRect(x, z);
                    bool hidden = false;
                    foreach (var b in boxes)
                        if (b.MinY <= Options.GroundY && b.MinX <= cell.MinX + Options.Epsilon && b.MaxX >= cell.MaxX - Options.Epsilon &&
                            b.MinZ <= cell.MinZ + Options.Epsilon && b.MaxZ >= cell.MaxZ - Options.Epsilon) { hidden = true; break; }
                    mat[z * w + x] = hidden ? -1 : (int)GroundKind(layout[x, z]);
                    if (!hidden) allHidden = false;
                }
            if (allHidden) return result;

            var rects = new List<(RectXZ, SurfaceKind)>();
            if (perMaterial)
            {
                var done = new bool[w * d];
                foreach (SurfaceKind kind in new[] { SurfaceKind.Paving, SurfaceKind.Asphalt, SurfaceKind.Grass })
                {
                    int k = (int)kind;
                    for (var z = 0; z < d; z++)
                        for (var x = 0; x < w; x++)
                        {
                            int i = z * w + x;
                            if (done[i] || mat[i] != k) continue;
                            bool Ok(int cx, int cz) { int j = cz * w + cx; return mat[j] == -1 || (mat[j] == k && !done[j]); }
                            int x1 = x + 1;
                            while (x1 < w && Ok(x1, z)) x1++;
                            int z1 = z + 1;
                            while (z1 < d)
                            {
                                var rowOk = true;
                                for (var cx = x; cx < x1; cx++) if (!Ok(cx, z1)) { rowOk = false; break; }
                                if (!rowOk) break;
                                z1++;
                            }
                            for (var cz = z; cz < z1; cz++) for (var cx = x; cx < x1; cx++) if (mat[cz * w + cx] == k) done[cz * w + cx] = true;
                            rects.Add((new RectXZ(x * LotLayout.CellSize, z * LotLayout.CellSize, x1 * LotLayout.CellSize, z1 * LotLayout.CellSize), kind));
                        }
                }
            }
            if (!perMaterial || rects.Count > Options.MaxGroundQuads)
            {
                rects.Clear();
                rects.Add((layout.Bounds, SurfaceKind.Paving));
            }
            foreach (var (r, kind) in rects)
            {
                var c = new RectXZ(System.Math.Max(r.MinX, clip.MinX), System.Math.Max(r.MinZ, clip.MinZ), System.Math.Min(r.MaxX, clip.MaxX), System.Math.Min(r.MaxZ, clip.MaxZ));
                if (c.Width > Options.Epsilon && c.Depth > Options.Epsilon) result.Add((c, kind));
            }
            return result;
        }

        // ---------------------------------------------------------------- LOD2

        /// <summary>Merge boxes for LOD2 (at most <see cref="MassingLodOptions.Lod2MaxBoxes"/>): drop thin features,
        /// fuse stacked boxes with equal footprints and side-by-side boxes with equal heights that form a
        /// rectangle, then fuse the cheapest pairs (smallest added bounding volume) until within budget.</summary>
        public static List<LodBox> MergeBoxes(IReadOnlyList<LodBox> input, MassingLodOptions opt) => MergeBoxes(input, opt, opt.Lod2MaxBoxes);

        /// <summary>As <see cref="MergeBoxes(IReadOnlyList{LodBox}, MassingLodOptions)"/> with an explicit box budget.</summary>
        public static List<LodBox> MergeBoxes(IReadOnlyList<LodBox> input, MassingLodOptions opt, int maxBoxes)
        {
            var eps = opt.Epsilon;
            var boxes = new List<LodBox>();
            foreach (var b in input)
                if (b.Height >= opt.Lod2MinFeatureSize && System.Math.Min(b.Width, b.Depth) >= opt.Lod2MinFeatureSize) boxes.Add(b);
            if (boxes.Count == 0 && input.Count > 0)
            {
                var best = input[0];
                foreach (var b in input) if (b.Volume > best.Volume) best = b;
                boxes.Add(best);
            }

            bool changed = true;
            while (changed)
            {
                changed = false;
                for (var i = 0; i < boxes.Count && !changed; i++)
                    for (var j = i + 1; j < boxes.Count && !changed; j++)
                    {
                        var a = boxes[i]; var b = boxes[j];
                        if (CanFuse(a, b, opt))
                        {
                            boxes[i] = LodBox.Union(a, b);
                            boxes.RemoveAt(j);
                            changed = true;
                        }
                    }
            }

            while (boxes.Count > System.Math.Max(1, maxBoxes))
            {
                int bi = 0, bj = 1; float bestCost = float.MaxValue;
                for (var i = 0; i < boxes.Count; i++)
                    for (var j = i + 1; j < boxes.Count; j++)
                    {
                        var cost = LodBox.Union(boxes[i], boxes[j]).Volume - boxes[i].Volume - boxes[j].Volume;
                        if (cost < bestCost) { bestCost = cost; bi = i; bj = j; }
                    }
                boxes[bi] = LodBox.Union(boxes[bi], boxes[bj]);
                boxes.RemoveAt(bj);
            }
            return boxes;
        }

        private static bool Near(float a, float b, float eps) => System.Math.Abs(a - b) <= eps;

        private static bool CanFuse(LodBox a, LodBox b, MassingLodOptions opt)
        {
            float e = opt.Epsilon;
            bool sameX = Near(a.MinX, b.MinX, e) && Near(a.MaxX, b.MaxX, e);
            bool sameZ = Near(a.MinZ, b.MinZ, e) && Near(a.MaxZ, b.MaxZ, e);
            // Stacked, identical footprint, touching or overlapping vertically.
            if (sameX && sameZ && a.MinY <= b.MaxY + e && b.MinY <= a.MaxY + e) return true;
            // Same height band, footprints forming a rectangle (or one containing the other).
            float t = opt.Lod2HeightMergeTolerance;
            if (!(Near(a.MinY, b.MinY, t) && Near(a.MaxY, b.MaxY, t))) return false;
            if (sameZ && a.MinX <= b.MaxX + e && b.MinX <= a.MaxX + e) return true;
            if (sameX && a.MinZ <= b.MaxZ + e && b.MinZ <= a.MaxZ + e) return true;
            bool aInB = a.MinX >= b.MinX - e && a.MaxX <= b.MaxX + e && a.MinZ >= b.MinZ - e && a.MaxZ <= b.MaxZ + e;
            bool bInA = b.MinX >= a.MinX - e && b.MaxX <= a.MaxX + e && b.MinZ >= a.MinZ - e && b.MaxZ <= a.MaxZ + e;
            return aInB || bInA;
        }

        // ---------------------------------------------------------------- LOD3

        /// <summary>The single LOD3 box: full height of the building; footprint = bounds of the volumes reaching
        /// <see cref="MassingLodOptions.Lod3SilhouetteThreshold"/> of that height, grown towards the full
        /// footprint by the low volumes' share of total volume (a tower on a podium stays tower-ish; a
        /// courtyard block or L stays the full block).</summary>
        public LodBox BuildLod3Box(IReadOnlyList<LodBox> boxes)
        {
            var src = new List<LodBox>();
            foreach (var b in boxes) if (b.Height >= Options.Lod2MinFeatureSize && System.Math.Min(b.Width, b.Depth) >= Options.Lod2MinFeatureSize) src.Add(b);
            if (src.Count == 0) src.AddRange(boxes);

            float top = float.MinValue, bottom = float.MaxValue;
            foreach (var b in src) { top = System.Math.Max(top, b.MaxY); bottom = System.Math.Min(bottom, b.MinY); }
            float threshold = bottom + (top - bottom) * Options.Lod3SilhouetteThreshold;

            LodBox? all = null, upper = null;
            float total = 0, low = 0;
            foreach (var b in src)
            {
                all = all == null ? b : LodBox.Union(all.Value, b);
                total += b.Volume;
                if (b.MaxY >= threshold) upper = upper == null ? b : LodBox.Union(upper.Value, b);
                else low += b.Volume;
            }
            var A = all!.Value; var U = upper!.Value;
            float k = total > 0 ? System.Math.Min(1f, Options.Lod3LowMassBlend * low / total) : 0f;
            float L(float u, float a) => u + (a - u) * k;
            return new LodBox(L(U.MinX, A.MinX), bottom, L(U.MinZ, A.MinZ), L(U.MaxX, A.MaxX), top, L(U.MaxZ, A.MaxZ), U.StoreyHeight);
        }

        private MeshData BuildLod3(IReadOnlyList<LodBox> boxes, IAtlasLayout atlas)
        {
            var m = new MeshData();
            LodFaceEmitter.EmitBoxes(m, new[] { BuildLod3Box(boxes) }, atlas, FaceTiling.OneTilePerFace, Options, removeHidden: false);
            return m;
        }
    }
}
