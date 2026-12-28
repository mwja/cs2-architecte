using System.Globalization;
using System.IO;
using System.Text;
using Architecte.Core.Geometry;
using Architecte.Core.Math;

namespace Architecte.Core.Export
{
    /// <summary>Texture file names referenced by the .mtl (relative to the .obj).</summary>
    public sealed class ObjTextureNames
    {
        public string? Albedo { get; set; }
        public string? Normal { get; set; }
        public string? Mask { get; set; }

        /// <summary>"&lt;name&gt;_albedo.png", "&lt;name&gt;_normal.png", "&lt;name&gt;_mask.png".</summary>
        public static ObjTextureNames ForName(string name)
            => new ObjTextureNames { Albedo = name + "_albedo.png", Normal = name + "_normal.png", Mask = name + "_mask.png" };
    }

    /// <summary>Wavefront OBJ + MTL export of a <see cref="MeshData"/> for previewing (Blender, online viewers).
    ///
    /// Handedness: the mesh is Unity/CS2 space (left-handed, Y up, +Z away from the road, triangles clockwise
    /// from the front, i.e. numerically Cross(b-a, c-a) = outward normal). OBJ is right-handed with
    /// counter-clockwise front faces, which is numerically the same rule. We negate Z on positions and normals
    /// to convert handedness; that mirror flips the sign of every cross product, so each face is also written
    /// with its winding reversed (a, c, b) to keep Cross(b-a, c-a) along the exported normal.
    /// Result: Y stays up, X stays along the street, and the building's street front faces +Z, i.e. towards a
    /// default viewer camera. In Blender use the default OBJ import (Forward -Z, Up Y). UVs are unchanged
    /// (both use v = 0 at the bottom). Tangents are not exported (OBJ has none).
    /// Output is invariant-culture and byte-for-byte deterministic.</summary>
    public static class ObjWriter
    {
        public static string WriteObj(MeshData mesh, string name, string? mtlFileName = null, bool includeVertexColors = false)
        {
            var sb = new StringBuilder(mesh.VertexCount * 64 + 256);
            sb.Append("# Architecte export: ").Append(name).Append('\n');
            sb.Append("# vertices ").Append(mesh.VertexCount.ToString(CultureInfo.InvariantCulture))
              .Append(", triangles ").Append(mesh.TriangleCount.ToString(CultureInfo.InvariantCulture)).Append('\n');
            sb.Append("# Converted from Unity left-handed space: Z negated, winding reversed (street front faces +Z).\n");
            sb.Append("mtllib ").Append(mtlFileName ?? name + ".mtl").Append('\n');
            sb.Append("o ").Append(name).Append('\n');
            for (var i = 0; i < mesh.VertexCount; i++)
            {
                var p = mesh.Positions[i];
                sb.Append("v ").Append(F(p.X)).Append(' ').Append(F(p.Y)).Append(' ').Append(F(-p.Z));
                if (includeVertexColors && i < mesh.Colors.Count)
                {
                    var c = mesh.Colors[i];
                    sb.Append(' ').Append(F(c.R / 255f)).Append(' ').Append(F(c.G / 255f)).Append(' ').Append(F(c.B / 255f));
                }
                sb.Append('\n');
            }
            foreach (var uv in mesh.Uv0) sb.Append("vt ").Append(F(uv.X)).Append(' ').Append(F(uv.Y)).Append('\n');
            foreach (var n in mesh.Normals) sb.Append("vn ").Append(F(n.X)).Append(' ').Append(F(n.Y)).Append(' ').Append(F(-n.Z)).Append('\n');
            sb.Append("usemtl ").Append(name).Append('\n');
            sb.Append("s off\n");
            for (var s = 0; s < mesh.SubMeshes.Count; s++)
            {
                var idx = mesh.SubMeshes[s];
                if (idx.Count == 0) continue;
                sb.Append("g submesh").Append(s.ToString(CultureInfo.InvariantCulture)).Append('\n');
                for (var t = 0; t + 2 < idx.Count; t += 3)
                {
                    sb.Append('f');
                    for (var k = 0; k < 3; k++)
                    {
                        var v = (idx[t + (3 - k) % 3] + 1).ToString(CultureInfo.InvariantCulture);
                        sb.Append(' ').Append(v).Append('/').Append(v).Append('/').Append(v);
                    }
                    sb.Append('\n');
                }
            }
            return sb.ToString();
        }

        public static string WriteMtl(string name, ObjTextureNames? textures = null)
        {
            var tex = textures ?? ObjTextureNames.ForName(name);
            var sb = new StringBuilder();
            sb.Append("# Architecte material\n");
            sb.Append("newmtl ").Append(name).Append('\n');
            sb.Append("Ka 1 1 1\nKd 1 1 1\nKs 0.1 0.1 0.1\nNs 20\nd 1\nillum 2\n");
            if (!string.IsNullOrEmpty(tex.Albedo)) sb.Append("map_Kd ").Append(tex.Albedo).Append('\n');
            if (!string.IsNullOrEmpty(tex.Normal)) sb.Append("map_Bump ").Append(tex.Normal).Append('\n').Append("norm ").Append(tex.Normal).Append('\n');
            if (!string.IsNullOrEmpty(tex.Mask)) sb.Append("# mask (R metallic, G AO, B emissive mask, A smoothness): ").Append(tex.Mask).Append('\n');
            return sb.ToString();
        }

        /// <summary>Writes &lt;dir&gt;/&lt;name&gt;.obj and &lt;name&gt;.mtl (UTF-8 without BOM, LF line endings).</summary>
        public static void WriteFiles(string directory, string name, MeshData mesh, ObjTextureNames? textures = null, bool includeVertexColors = false)
        {
            Directory.CreateDirectory(directory);
            var enc = new UTF8Encoding(false);
            File.WriteAllText(Path.Combine(directory, name + ".obj"), WriteObj(mesh, name, name + ".mtl", includeVertexColors), enc);
            File.WriteAllText(Path.Combine(directory, name + ".mtl"), WriteMtl(name, textures), enc);
        }

        private static string F(float v)
        {
            var s = v.ToString("0.#####", CultureInfo.InvariantCulture);
            return s == "-0" ? "0" : s;
        }
    }
}
