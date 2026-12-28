using System;
using System.Collections.Generic;
using Architecte.Core.Geometry;
using Architecte.Core.Textures;
using UnityEngine;
using UnityEngine.Rendering;

namespace Architecte.Mod.Assets
{
    /// <summary>Core plain data -> Unity objects. Main thread only (Unity API).</summary>
    public static class UnityConverters
    {
        /// <summary>Builds a CPU-readable Mesh (one Unity submesh per core submesh) in game building space.
        /// Attributes: Float32 position, normal, tangent, UV0; Color32 only when includeColors and any vertex
        /// colour is non-white. 16-bit indices unless the mesh has more than 65535 vertices.</summary>
        public static Mesh ToMesh(MeshData data, BuildingSpace space, string name, bool includeColors, out double surfaceArea)
        {
            data.Validate();
            var n = data.VertexCount;
            var pos = new List<Vector3>(n);
            var nrm = new List<Vector3>(n);
            var tan = new List<Vector4>(n);
            var uv = new List<Vector2>(n);
            for (var i = 0; i < n; i++)
            {
                pos.Add(space.Point(data.Positions[i]));
                var d = space.Direction(data.Normals[i]);
                nrm.Add(d.sqrMagnitude > 1e-12f ? d.normalized : Vector3.up);
                tan.Add(space.Tangent(data.Tangents[i]));
                uv.Add(new Vector2(data.Uv0[i].X, data.Uv0[i].Y));
            }

            var mesh = new Mesh { name = name };
            mesh.indexFormat = n > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(pos);
            mesh.SetNormals(nrm);
            mesh.SetTangents(tan);
            mesh.SetUVs(0, uv);

            if (includeColors)
            {
                var anyNonWhite = false;
                foreach (var c in data.Colors) if (c.R != 255 || c.G != 255 || c.B != 255 || c.A != 255) { anyNonWhite = true; break; }
                if (anyNonWhite)
                {
                    var col = new List<Color32>(n);
                    foreach (var c in data.Colors) col.Add(new Color32(c.R, c.G, c.B, c.A));
                    mesh.SetColors(col);
                }
            }

            // Keep every core submesh (even empty ones) so material slot i == core submesh i.
            mesh.subMeshCount = Math.Max(1, data.SubMeshes.Count);
            surfaceArea = 0;
            for (var s = 0; s < data.SubMeshes.Count; s++)
            {
                var idx = data.SubMeshes[s];
                mesh.SetTriangles(idx, s, calculateBounds: false);
                for (var t = 0; t + 2 < idx.Count; t += 3)
                {
                    var a = pos[idx[t]]; var b = pos[idx[t + 1]]; var c = pos[idx[t + 2]];
                    surfaceArea += 0.5 * Vector3.Cross(b - a, c - a).magnitude;
                }
            }
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>TextureImage (row 0 = top) -> readable RGBA32 Texture2D with mipmaps (Unity row 0 = bottom,
        /// so rows are flipped here). linear: true for normal/mask/control maps, false (sRGB) for albedo.</summary>
        public static Texture2D ToTexture(TextureImage img, string name, bool linear)
        {
            var w = img.Width; var h = img.Height;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, mipChain: true, linear: linear)
            {
                name = name,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4,
            };
            var flipped = new byte[img.Pixels.Length];
            var row = w * 4;
            for (var y = 0; y < h; y++)
                Buffer.BlockCopy(img.Pixels, y * row, flipped, (h - 1 - y) * row, row);
            tex.SetPixelData(flipped, 0);
            tex.Apply(updateMipmaps: true, makeNoLongerReadable: false);
            return tex;
        }
    }
}
