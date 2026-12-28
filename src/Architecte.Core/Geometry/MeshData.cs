using System;
using System.Collections.Generic;
using Architecte.Core.Math;

namespace Architecte.Core.Geometry
{
    /// <summary>Engine-agnostic triangle mesh: plain vertex/index data the game layer copies into a
    /// UnityEngine.Mesh. Triangles are clockwise when viewed from the front (Unity's convention). Numerically:
    /// for triangle (a,b,c), Vec3.Cross(b-a, c-a) points along the OUTWARD face normal (Unity is left-handed).
    /// Tangent w = sign(dot(cross(normal, tangent.xyz), bitangent)); with U along the facade and V up this is
    /// -1 on walls, as Unity's own meshes have it. Indices
    /// are into the shared vertex arrays. All per-vertex lists must have equal length.
    /// Keep buildings to ONE submesh/material (single texture atlas) wherever possible: one draw call. The one
    /// exception is <see cref="WindowSubMesh"/>: window glass for the game's interior-mapped "Windows" material
    /// (its vertices carry <see cref="Windows"/> data; UV0 there still maps the painted glass in the atlas, which
    /// previews and the single-material fallback use).</summary>
    public sealed class MeshData
    {
        /// <summary>Submesh index of window glass (interior mapping in game). Main surfaces are submesh 0.</summary>
        public const int WindowSubMesh = 1;

        /// <summary>Interior-mapping data of one glass vertex (see the game layer for the vertex encoding).
        /// Interior = (window u 0..1 left to right, room v 0..1 top to bottom, room u 1..0 left to right, 1),
        /// as the game's WindowsPostProcessor (WindowSpace mode) bakes it.</summary>
        public struct WindowVertex
        {
            public Vec4 Interior;
            /// <summary>Cell of the 5 x 5 interior atlas (0..24).</summary>
            public int RoomId;
            /// <summary>Per-building room counter (lights switch per room).</summary>
            public int WindowIndex;
        }

        /// <summary>Per-vertex window data, null until the first glass vertex is added (then one entry per vertex).</summary>
        public List<WindowVertex>? Windows { get; private set; }

        public void SetWindow(int vertex, WindowVertex w)
        {
            if (Windows == null)
            {
                Windows = new List<WindowVertex>(Positions.Count);
                for (var i = 0; i < Positions.Count; i++) Windows.Add(default);
            }
            Windows[vertex] = w;
        }

        public List<Vec3> Positions { get; } = new List<Vec3>();
        public List<Vec3> Normals { get; } = new List<Vec3>();
        /// <summary>xyz = tangent direction, w = bitangent sign (+1/-1), Unity convention.</summary>
        public List<Vec4> Tangents { get; } = new List<Vec4>();
        public List<Vec2> Uv0 { get; } = new List<Vec2>();
        public List<Rgba32> Colors { get; } = new List<Rgba32>();
        /// <summary>One index list per submesh. Submesh i uses material slot i.</summary>
        public List<List<int>> SubMeshes { get; } = new List<List<int>> { new List<int>() };

        public int VertexCount => Positions.Count;
        public int TriangleCount { get { var n = 0; foreach (var s in SubMeshes) n += s.Count / 3; return n; } }

        public int AddVertex(Vec3 position, Vec3 normal, Vec4 tangent, Vec2 uv, Rgba32 color)
        {
            Positions.Add(position); Normals.Add(normal); Tangents.Add(tangent); Uv0.Add(uv); Colors.Add(color);
            Windows?.Add(default);
            return Positions.Count - 1;
        }

        public void AddTriangle(int a, int b, int c, int subMesh = 0)
        {
            while (SubMeshes.Count <= subMesh) SubMeshes.Add(new List<int>());
            var s = SubMeshes[subMesh];
            s.Add(a); s.Add(b); s.Add(c);
        }

        /// <summary>Append another mesh (optionally offset), keeping submesh slots aligned.</summary>
        public void Append(MeshData other, Vec3 offset = default)
        {
            var baseIndex = Positions.Count;
            if (other.Windows != null && Windows == null)
            {
                Windows = new List<WindowVertex>(baseIndex + other.Positions.Count);
                for (var i = 0; i < baseIndex; i++) Windows.Add(default);
            }
            for (var i = 0; i < other.Positions.Count; i++)
            {
                Positions.Add(other.Positions[i] + offset);
                Normals.Add(other.Normals[i]);
                Tangents.Add(other.Tangents[i]);
                Uv0.Add(other.Uv0[i]);
                Colors.Add(other.Colors[i]);
                Windows?.Add(other.Windows != null ? other.Windows[i] : default);
            }
            for (var s = 0; s < other.SubMeshes.Count; s++)
                foreach (var idx in other.SubMeshes[s])
                {
                    while (SubMeshes.Count <= s) SubMeshes.Add(new List<int>());
                    SubMeshes[s].Add(idx + baseIndex);
                }
        }

        public (Vec3 min, Vec3 max) Bounds()
        {
            if (Positions.Count == 0) return (Vec3.Zero, Vec3.Zero);
            var min = Positions[0]; var max = Positions[0];
            foreach (var p in Positions) { min = Vec3.Min(min, p); max = Vec3.Max(max, p); }
            return (min, max);
        }

        /// <summary>Throws if the mesh is structurally invalid (mismatched arrays, bad indices, NaNs).</summary>
        public void Validate()
        {
            var n = Positions.Count;
            if (Normals.Count != n || Tangents.Count != n || Uv0.Count != n || Colors.Count != n)
                throw new InvalidOperationException($"Vertex attribute count mismatch: pos={n} nrm={Normals.Count} tan={Tangents.Count} uv={Uv0.Count} col={Colors.Count}");
            if (Windows != null && Windows.Count != n)
                throw new InvalidOperationException($"Window data count mismatch: pos={n} windows={Windows.Count}");
            foreach (var s in SubMeshes)
            {
                if (s.Count % 3 != 0) throw new InvalidOperationException("Submesh index count is not a multiple of 3");
                foreach (var i in s) if (i < 0 || i >= n) throw new InvalidOperationException($"Index {i} out of range (vertices: {n})");
            }
            foreach (var p in Positions)
                if (float.IsNaN(p.X) || float.IsNaN(p.Y) || float.IsNaN(p.Z) || float.IsInfinity(p.X) || float.IsInfinity(p.Y) || float.IsInfinity(p.Z))
                    throw new InvalidOperationException("Mesh contains NaN/Infinity positions");
        }
    }
}
