using System;
using System.Collections.Generic;
using Architecte.Core.Geometry;
using Architecte.Core.Math;

namespace Architecte.Core.Lod
{
    /// <summary>Triangle/vertex/submesh counts and bounds of a mesh.</summary>
    public readonly struct MeshStats
    {
        public readonly int Vertices, Triangles, SubMeshes;
        public readonly Vec3 Min, Max;
        public MeshStats(int vertices, int triangles, int subMeshes, Vec3 min, Vec3 max)
        { Vertices = vertices; Triangles = triangles; SubMeshes = subMeshes; Min = min; Max = max; }
        public Vec3 Size => Max - Min;
        public override string ToString() => $"{Triangles} tris, {Vertices} verts, {SubMeshes} submesh(es), bounds {Min}..{Max}";
    }

    /// <summary>General mesh utilities (usable by any module). All operations are deterministic.
    /// Winding convention: Unity clockwise-from-front, i.e. numerically cross(b - a, c - a) points along
    /// the outward normal.</summary>
    public static class MeshOps
    {
        public static MeshStats Stats(MeshData mesh)
        {
            var (min, max) = mesh.Bounds();
            return new MeshStats(mesh.VertexCount, mesh.TriangleCount, mesh.SubMeshes.Count, min, max);
        }

        /// <summary>Multi-line report for logs/tests, e.g. "LOD0: 1234 tris ...".</summary>
        public static string Report(IReadOnlyList<MeshData> lods)
        {
            var sb = new System.Text.StringBuilder();
            for (var i = 0; i < lods.Count; i++) sb.Append("LOD").Append(i).Append(": ").Append(Stats(lods[i])).Append('\n');
            return sb.ToString();
        }

        public static (Vec3 min, Vec3 max) Bounds(MeshData mesh) => mesh.Bounds();

        /// <summary>True if <paramref name="inner"/>'s bounds lie inside <paramref name="outer"/>'s (+ eps). Empty inner is contained.</summary>
        public static bool BoundsContain(MeshData outer, MeshData inner, float eps = 0.01f)
        {
            if (inner.VertexCount == 0) return true;
            if (outer.VertexCount == 0) return false;
            var (omin, omax) = outer.Bounds();
            var (imin, imax) = inner.Bounds();
            return imin.X >= omin.X - eps && imin.Y >= omin.Y - eps && imin.Z >= omin.Z - eps &&
                   imax.X <= omax.X + eps && imax.Y <= omax.Y + eps && imax.Z <= omax.Z + eps;
        }

        /// <summary>Merge vertices whose position is within <paramref name="positionEpsilon"/> and whose normal,
        /// tangent, UV and colour are equal (within small tolerances). Returns a new mesh; vertex order follows
        /// first occurrence. Positions are bucketed on an epsilon grid and the neighbouring buckets are
        /// searched, so near-duplicates straddling a bucket edge still merge.</summary>
        public static MeshData Weld(MeshData mesh, float positionEpsilon = 1e-4f, float attributeEpsilon = 1e-4f)
        {
            var result = new MeshData();
            var remap = new int[mesh.VertexCount];
            float cell = System.Math.Max(positionEpsilon, 1e-7f) * 2f;
            var buckets = new Dictionary<(long, long, long), List<int>>(); // lookup only: never iterated
            for (var i = 0; i < mesh.VertexCount; i++)
            {
                var p = mesh.Positions[i];
                long kx = (long)System.Math.Floor(p.X / cell), ky = (long)System.Math.Floor(p.Y / cell), kz = (long)System.Math.Floor(p.Z / cell);
                int found = -1;
                for (var dx = -1; dx <= 1 && found < 0; dx++)
                    for (var dy = -1; dy <= 1 && found < 0; dy++)
                        for (var dz = -1; dz <= 1 && found < 0; dz++)
                        {
                            if (!buckets.TryGetValue((kx + dx, ky + dy, kz + dz), out var list)) continue;
                            foreach (var r in list)
                                if (Same(mesh, i, result, r, positionEpsilon, attributeEpsilon)) { found = r; break; }
                        }
                if (found < 0)
                {
                    found = result.AddVertex(p, mesh.Normals[i], mesh.Tangents[i], mesh.Uv0[i], mesh.Colors[i]);
                    var key = (kx, ky, kz);
                    if (!buckets.TryGetValue(key, out var list)) buckets[key] = list = new List<int>();
                    list.Add(found);
                }
                remap[i] = found;
            }
            CopyIndices(mesh, result, remap);
            return result;
        }

        private static bool Same(MeshData a, int i, MeshData b, int j, float pe, float ae)
        {
            var pa = a.Positions[i]; var pb = b.Positions[j];
            if (System.Math.Abs(pa.X - pb.X) > pe || System.Math.Abs(pa.Y - pb.Y) > pe || System.Math.Abs(pa.Z - pb.Z) > pe) return false;
            var na = a.Normals[i]; var nb = b.Normals[j];
            if (System.Math.Abs(na.X - nb.X) > ae || System.Math.Abs(na.Y - nb.Y) > ae || System.Math.Abs(na.Z - nb.Z) > ae) return false;
            var ta = a.Tangents[i]; var tb = b.Tangents[j];
            if (System.Math.Abs(ta.X - tb.X) > ae || System.Math.Abs(ta.Y - tb.Y) > ae || System.Math.Abs(ta.Z - tb.Z) > ae || ta.W != tb.W) return false;
            var ua = a.Uv0[i]; var ub = b.Uv0[j];
            if (System.Math.Abs(ua.X - ub.X) > ae || System.Math.Abs(ua.Y - ub.Y) > ae) return false;
            return a.Colors[i].Equals(b.Colors[j]);
        }

        private static void CopyIndices(MeshData src, MeshData dst, int[] remap)
        {
            dst.SubMeshes.Clear();
            foreach (var s in src.SubMeshes)
            {
                var list = new List<int>(s.Count);
                foreach (var idx in s) list.Add(remap[idx]);
                dst.SubMeshes.Add(list);
            }
            if (dst.SubMeshes.Count == 0) dst.SubMeshes.Add(new List<int>());
        }

        /// <summary>Remove triangles with repeated indices or area below <paramref name="minArea"/> (m²), in place.
        /// Returns the number removed. Vertices are left in place (see <see cref="RemoveUnusedVertices"/>).</summary>
        public static int RemoveDegenerateTriangles(MeshData mesh, float minArea = 1e-6f)
        {
            int removed = 0;
            foreach (var s in mesh.SubMeshes)
            {
                var keep = new List<int>(s.Count);
                for (var t = 0; t + 2 < s.Count; t += 3)
                {
                    int a = s[t], b = s[t + 1], c = s[t + 2];
                    if (a == b || b == c || a == c) { removed++; continue; }
                    var cr = Vec3.Cross(mesh.Positions[b] - mesh.Positions[a], mesh.Positions[c] - mesh.Positions[a]);
                    if (cr.Length * 0.5f < minArea) { removed++; continue; }
                    keep.Add(a); keep.Add(b); keep.Add(c);
                }
                s.Clear(); s.AddRange(keep);
            }
            return removed;
        }

        /// <summary>Drop vertices no triangle references, in place (order preserved). Returns the number removed.</summary>
        public static int RemoveUnusedVertices(MeshData mesh)
        {
            var used = new bool[mesh.VertexCount];
            foreach (var s in mesh.SubMeshes) foreach (var i in s) used[i] = true;
            var remap = new int[mesh.VertexCount];
            var copy = new MeshData();
            for (var i = 0; i < mesh.VertexCount; i++)
            {
                if (!used[i]) { remap[i] = -1; continue; }
                remap[i] = copy.AddVertex(mesh.Positions[i], mesh.Normals[i], mesh.Tangents[i], mesh.Uv0[i], mesh.Colors[i]);
            }
            int removed = mesh.VertexCount - copy.VertexCount;
            if (removed == 0) return 0;
            mesh.Positions.Clear(); mesh.Positions.AddRange(copy.Positions);
            mesh.Normals.Clear(); mesh.Normals.AddRange(copy.Normals);
            mesh.Tangents.Clear(); mesh.Tangents.AddRange(copy.Tangents);
            mesh.Uv0.Clear(); mesh.Uv0.AddRange(copy.Uv0);
            mesh.Colors.Clear(); mesh.Colors.AddRange(copy.Colors);
            foreach (var s in mesh.SubMeshes) for (var k = 0; k < s.Count; k++) s[k] = remap[s[k]];
            return removed;
        }

        /// <summary>New mesh with one vertex per triangle corner and the face normal of each triangle
        /// (cross(b - a, c - a), i.e. outward for Unity clockwise winding). Tangents are re-orthogonalised to the
        /// new normal (Gram-Schmidt), keeping their bitangent sign; degenerate tangents fall back to an axis.
        /// Weld afterwards to share corners of coplanar triangles again.</summary>
        public static MeshData RecomputeFlatNormals(MeshData mesh)
        {
            var result = new MeshData();
            result.SubMeshes.Clear();
            foreach (var s in mesh.SubMeshes)
            {
                var list = new List<int>(s.Count);
                for (var t = 0; t + 2 < s.Count; t += 3)
                {
                    int a = s[t], b = s[t + 1], c = s[t + 2];
                    var n = Vec3.Cross(mesh.Positions[b] - mesh.Positions[a], mesh.Positions[c] - mesh.Positions[a]).Normalized;
                    if (n.Equals(Vec3.Zero)) n = mesh.Normals[a];
                    foreach (var v in new[] { a, b, c })
                    {
                        var tg = mesh.Tangents[v];
                        var tv = new Vec3(tg.X, tg.Y, tg.Z);
                        tv = (tv - n * Vec3.Dot(n, tv)).Normalized;
                        if (tv.Equals(Vec3.Zero)) tv = (System.Math.Abs(n.Y) < 0.9f ? Vec3.Cross(n, Vec3.Up) : Vec3.Cross(n, new Vec3(0, 0, 1))).Normalized;
                        list.Add(result.AddVertex(mesh.Positions[v], n, new Vec4(tv.X, tv.Y, tv.Z, tg.W == 0 ? 1f : tg.W), mesh.Uv0[v], mesh.Colors[v]));
                    }
                }
                result.SubMeshes.Add(list);
            }
            if (result.SubMeshes.Count == 0) result.SubMeshes.Add(new List<int>());
            return result;
        }

        /// <summary>Weld + remove degenerates + drop unused vertices: a typical cleanup pass.</summary>
        public static MeshData Optimize(MeshData mesh, float positionEpsilon = 1e-4f)
        {
            var m = Weld(mesh, positionEpsilon);
            RemoveDegenerateTriangles(m);
            RemoveUnusedVertices(m);
            return m;
        }
    }
}
