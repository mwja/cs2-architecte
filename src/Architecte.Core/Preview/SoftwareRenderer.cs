using System;
using System.Collections.Generic;
using Architecte.Core.Geometry;
using Architecte.Core.Math;
using Architecte.Core.Textures;

namespace Architecte.Core.Preview
{
    /// <summary>Tiny CPU rasteriser for visual checks without a 3D viewer: perspective camera, z-buffer,
    /// back-face culling (core winding: Cross(b-a, c-a) is outward), perspective-correct albedo sampling,
    /// Lambert sun + ambient, 2x supersampling. Not meant to match the game's look, only to show shape,
    /// UV mapping and orientation (front = z 0 = road side).</summary>
    public sealed class SoftwareRenderer
    {
        private readonly int _w, _h, _ss;
        private readonly float[] _depth;
        private readonly float[] _rgb;
        private Vec3 _eye, _right, _up, _fwd;
        private float _focal;

        public SoftwareRenderer(int width, int height, int supersample = 2)
        {
            _ss = supersample;
            _w = width * supersample; _h = height * supersample;
            _depth = new float[_w * _h];
            _rgb = new float[_w * _h * 3];
            Clear();
        }

        public void Clear()
        {
            for (var i = 0; i < _depth.Length; i++) _depth[i] = float.MaxValue;
            for (var y = 0; y < _h; y++)
            {
                var t = y / (float)_h; // sky gradient
                for (var x = 0; x < _w; x++)
                {
                    var i = (y * _w + x) * 3;
                    _rgb[i] = 0.62f + 0.2f * t; _rgb[i + 1] = 0.72f + 0.15f * t; _rgb[i + 2] = 0.85f + 0.08f * t;
                }
            }
        }

        /// <summary>Frame the given bounds from the front-left, above (road side is z = 0, looking towards +z).</summary>
        public void FrameBounds(Vec3 min, Vec3 max, float fovDegrees = 35f)
        {
            var target = (min + max) * 0.5f;
            var radius = (max - min).Length * 0.5f + 1f;
            var dir = new Vec3(-0.55f, 0.45f, -1f).Normalized;
            var dist = radius / (float)System.Math.Sin(fovDegrees * System.Math.PI / 360.0) * 1.05f;
            _eye = target + dir * dist;
            _fwd = (target - _eye).Normalized;
            _right = Vec3.Cross(Vec3.Up, _fwd).Normalized;
            _up = Vec3.Cross(_fwd, _right);
            _focal = (_h * 0.5f) / (float)System.Math.Tan(fovDegrees * System.Math.PI / 360.0);
        }

        /// <summary>Explicit camera (for close-ups).</summary>
        public void LookAt(Vec3 eye, Vec3 target, float fovDegrees = 35f)
        {
            _eye = eye;
            _fwd = (target - _eye).Normalized;
            _right = Vec3.Cross(Vec3.Up, _fwd).Normalized;
            _up = Vec3.Cross(_fwd, _right);
            _focal = (_h * 0.5f) / (float)System.Math.Tan(fovDegrees * System.Math.PI / 360.0);
        }

        /// <summary>Optional tint multiplied into submesh 1 (window glass) to make it visible in checks.</summary>
        public Vec3? GlassTint { get; set; }

        public void DrawGround(float minX, float minZ, float maxX, float maxZ, Rgba32 colour)
        {
            var m = new MeshData();
            var n = Vec3.Up; var t = new Vec4(1, 0, 0, -1); var uv = new Vec2(0, 0);
            var a = m.AddVertex(new Vec3(minX, -0.02f, minZ), n, t, uv, colour);
            var b = m.AddVertex(new Vec3(minX, -0.02f, maxZ), n, t, uv, colour);
            var c = m.AddVertex(new Vec3(maxX, -0.02f, maxZ), n, t, uv, colour);
            var d = m.AddVertex(new Vec3(maxX, -0.02f, minZ), n, t, uv, colour);
            m.AddTriangle(a, b, c); m.AddTriangle(a, c, d);
            Draw(m, null, Vec3.Zero);
        }

        /// <summary>Draw a mesh; albedo null = use vertex colours.</summary>
        public void Draw(MeshData mesh, TextureImage? albedo, Vec3 offset)
        {
            var sun = new Vec3(0.45f, 0.8f, -0.35f).Normalized;
            for (var si = 0; si < mesh.SubMeshes.Count; si++)
            {
                var sub = mesh.SubMeshes[si];
                var tint = si == MeshData.WindowSubMesh ? GlassTint : null;
                for (var i = 0; i + 2 < sub.Count; i += 3)
                {
                    int ia = sub[i], ib = sub[i + 1], ic = sub[i + 2];
                    var pa = mesh.Positions[ia] + offset; var pb = mesh.Positions[ib] + offset; var pc = mesh.Positions[ic] + offset;
                    var fn = Vec3.Cross(pb - pa, pc - pa);
                    if (Vec3.Dot(fn, _eye - pa) <= 0) continue; // back face
                    var nrm = fn.Normalized;
                    var light = 0.42f + 0.62f * System.Math.Max(0f, Vec3.Dot(nrm, sun));
                    Raster(pa, pb, pc, mesh.Uv0[ia], mesh.Uv0[ib], mesh.Uv0[ic], mesh.Colors[ia], albedo, light, tint);
                }
            }
        }

        private bool Project(Vec3 p, out float sx, out float sy, out float z)
        {
            var d = p - _eye;
            z = Vec3.Dot(d, _fwd);
            sx = sy = 0;
            if (z < 0.1f) return false;
            sx = _w * 0.5f + _focal * Vec3.Dot(d, _right) / z;
            sy = _h * 0.5f - _focal * Vec3.Dot(d, _up) / z;
            return true;
        }

        private void Raster(Vec3 a, Vec3 b, Vec3 c, Vec2 ua, Vec2 ub, Vec2 uc, Rgba32 col, TextureImage? tex, float light, Vec3? tint = null)
        {
            if (!Project(a, out var ax, out var ay, out var az) || !Project(b, out var bx, out var by, out var bz) || !Project(c, out var cx, out var cy, out var cz)) return;
            var area = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
            if (System.Math.Abs(area) < 1e-6f) return;
            int x0 = System.Math.Max(0, (int)System.Math.Floor(System.Math.Min(ax, System.Math.Min(bx, cx))));
            int x1 = System.Math.Min(_w - 1, (int)System.Math.Ceiling(System.Math.Max(ax, System.Math.Max(bx, cx))));
            int y0 = System.Math.Max(0, (int)System.Math.Floor(System.Math.Min(ay, System.Math.Min(by, cy))));
            int y1 = System.Math.Min(_h - 1, (int)System.Math.Ceiling(System.Math.Max(ay, System.Math.Max(by, cy))));
            float iza = 1 / az, izb = 1 / bz, izc = 1 / cz;
            for (var y = y0; y <= y1; y++)
                for (var x = x0; x <= x1; x++)
                {
                    float px = x + 0.5f, py = y + 0.5f;
                    var w0 = ((bx - px) * (cy - py) - (by - py) * (cx - px)) / area;
                    var w1 = ((cx - px) * (ay - py) - (cy - py) * (ax - px)) / area;
                    var w2 = 1 - w0 - w1;
                    if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                    var iz = w0 * iza + w1 * izb + w2 * izc;
                    var z = 1 / iz;
                    var idx = y * _w + x;
                    if (z >= _depth[idx]) continue;
                    _depth[idx] = z;
                    float r, g, bl;
                    if (tex != null)
                    {
                        var u = (w0 * ua.X * iza + w1 * ub.X * izb + w2 * uc.X * izc) * z;
                        var v = (w0 * ua.Y * iza + w1 * ub.Y * izb + w2 * uc.Y * izc) * z;
                        var tx = System.Math.Min(tex.Width - 1, System.Math.Max(0, (int)(u * tex.Width)));
                        var ty = System.Math.Min(tex.Height - 1, System.Math.Max(0, (int)((1 - v) * tex.Height)));
                        var s = tex.Get(tx, ty);
                        r = s.R / 255f; g = s.G / 255f; bl = s.B / 255f;
                    }
                    else { r = col.R / 255f; g = col.G / 255f; bl = col.B / 255f; }
                    if (tint.HasValue) { r *= tint.Value.X; g *= tint.Value.Y; bl *= tint.Value.Z; }
                    var o = idx * 3;
                    _rgb[o] = r * light; _rgb[o + 1] = g * light; _rgb[o + 2] = bl * light;
                }
        }

        public TextureImage Resolve()
        {
            var img = new TextureImage(_w / _ss, _h / _ss);
            var n = _ss * _ss;
            for (var y = 0; y < img.Height; y++)
                for (var x = 0; x < img.Width; x++)
                {
                    float r = 0, g = 0, b = 0;
                    for (var sy = 0; sy < _ss; sy++)
                        for (var sx = 0; sx < _ss; sx++)
                        {
                            var o = ((y * _ss + sy) * _w + x * _ss + sx) * 3;
                            r += _rgb[o]; g += _rgb[o + 1]; b += _rgb[o + 2];
                        }
                    img.Set(x, y, new Rgba32(B(r / n), B(g / n), B(b / n)));
                }
            return img;
        }

        private static byte B(float v) => (byte)System.Math.Max(0, System.Math.Min(255, (int)(v * 255f + 0.5f)));
    }
}
