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

        /// <summary>Vertex colour/UV1 the game's WindowsPostProcessor bakes for normal (type 0) windows.</summary>
        private static readonly Vector4 kWindowColorNormal = new Vector4(0.027333f, 0.049672f, 0.072228f, 0.549f);

        /// <summary>Builds the meshes of one GeometryAsset. Without window glass (or with only one submesh) this is
        /// [ToMesh(data)]. With glass on <see cref="MeshData.WindowSubMesh"/> it returns two meshes, like vanilla
        /// buildings: [main (every other submesh, unchanged layout), windows (one submesh)]. Material index i runs
        /// over the submeshes of all meshes in order (RenderPrefab.ObtainMesh), so surfaces stay [main..., window].
        /// interiorWindows: the window mesh gets the "Windows" template's vertex data, as the game's importer bakes
        /// it in WindowSpace mode: Color = Encode(facing, room, window index, type 0), UV0 = float4 interior
        /// coordinates, UV1 = window colour + light intensity, UV3 = LookRotation(-normal, up). Otherwise the window
        /// mesh keeps atlas UVs (painted glass) for the main material.</summary>
        public static Mesh[] ToMeshes(MeshData data, BuildingSpace space, string name, bool interiorWindows, out double surfaceArea)
        {
            data.Validate();
            var w = MeshData.WindowSubMesh;
            if (data.SubMeshes.Count <= w || data.SubMeshes[w].Count == 0)
                return new[] { ToMesh(data, space, name, includeColors: false, out surfaceArea) };

            // Split by submesh, remapping vertices (window quads never share vertices with walls).
            var main = new MeshData();
            main.SubMeshes.Clear();
            var win = new MeshData();
            var mainRemap = new Dictionary<int, int>();
            var winSrc = new List<int>();
            for (var s = 0; s < data.SubMeshes.Count; s++)
            {
                if (s == w) continue;
                var list = new List<int>(data.SubMeshes[s].Count);
                foreach (var i in data.SubMeshes[s])
                {
                    if (!mainRemap.TryGetValue(i, out var j))
                    {
                        j = main.AddVertex(data.Positions[i], data.Normals[i], data.Tangents[i], data.Uv0[i], data.Colors[i]);
                        mainRemap[i] = j;
                    }
                    list.Add(j);
                }
                main.SubMeshes.Add(list);
            }
            var winMap = new Dictionary<int, int>();
            foreach (var i in data.SubMeshes[w])
            {
                if (!winMap.TryGetValue(i, out var j))
                {
                    j = win.AddVertex(data.Positions[i], data.Normals[i], data.Tangents[i], data.Uv0[i], data.Colors[i]);
                    winMap[i] = j;
                    winSrc.Add(i);
                }
                win.SubMeshes[0].Add(j);
            }

            var mainMesh = ToMesh(main, space, name, includeColors: false, out var areaMain);
            var winMesh = ToMesh(win, space, name + "_Win", includeColors: false, out var areaWin);
            surfaceArea = areaMain + areaWin;
            if (interiorWindows)
            {
                var n = win.VertexCount;
                var uv0 = new List<Vector4>(n);
                var uv1 = new List<Vector4>(n);
                var uv3 = new List<Vector4>(n);
                var col = new List<Color32>(n);
                for (var k = 0; k < n; k++)
                {
                    var src = winSrc[k];
                    var wv = data.Windows != null ? data.Windows[src] : default;
                    uv0.Add(new Vector4(wv.Interior.X, wv.Interior.Y, wv.Interior.Z, wv.Interior.W));
                    uv1.Add(kWindowColorNormal);
                    var nrm = space.Direction(win.Normals[k]);
                    if (nrm.sqrMagnitude < 1e-12f) nrm = Vector3.forward;
                    nrm.Normalize();
                    var q = Quaternion.LookRotation(-nrm, Vector3.up).normalized;
                    uv3.Add(new Vector4(q.x, q.y, q.z, q.w));
                    col.Add(WindowColor(nrm, wv.RoomId, wv.WindowIndex));
                }
                winMesh.SetUVs(0, uv0);
                winMesh.SetUVs(1, uv1);
                winMesh.SetUVs(3, uv3);
                winMesh.SetColors(col);
            }
            return new[] { mainMesh, winMesh };
        }

        /// <summary>WindowsPostProcessor.Encode for type 0 (normal) windows, decoration on. Facing from the game-space
        /// normal: +Z (forward) 1, -Z 2, +X 4, -X 8, else 16.</summary>
        public static Color32 WindowColor(Vector3 normal, int roomId, int windowIndex)
        {
            int facing;
            if (Vector3.Dot(Vector3.forward, normal) > 0.7072f) facing = 1;
            else if (Vector3.Dot(-Vector3.forward, normal) > 0.7072f) facing = 2;
            else if (Vector3.Dot(Vector3.right, normal) > 0.7072f) facing = 4;
            else if (Vector3.Dot(-Vector3.right, normal) > 0.7072f) facing = 8;
            else facing = 16;
            const int windowType = 0;
            int low = (windowType * 10000 + windowIndex % 10000) % 65535;
            int room = roomId & 0x7F;
            int value = (((facing & 0x1F) | 0x80) << 24) | (room << 16) | low;
            return new Color32((byte)(value & 0xFF), (byte)((value >> 8) & 0xFF), (byte)((value >> 16) & 0xFF), (byte)((value >> 24) & 0xFF));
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
