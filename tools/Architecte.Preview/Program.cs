using Architecte.Core.Preview;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Export;
using Architecte.Core.Generation;
using Architecte.Core.Geometry;
using Architecte.Core.Layout;
using Architecte.Core.Math;
using Architecte.Core.Styles;
using Architecte.Core.Textures;
using Architecte.Preview;

// Architecte headless preview.
//   Architecte.Preview [outDir] [--obj] [--only <name-substring>]
// Writes per sample: <name>_levels.png (L1/L3/L5 side by side), <name>_lods.png (LOD0..3 of the top level),
// and with --obj: <name>_G<level>.obj/.mtl referencing the theme atlases (<theme>_albedo.png etc.).
//   --big: the plopped-size samples (Samples.Big, lots up to 16x12) instead of Samples.All.
// Also: Architecte.Preview --write-designs <dir> [name-substring ...]  -> writes sample configs as library JSON.
if (args.Length >= 2 && args[0] == "--write-designs")
{
    Directory.CreateDirectory(args[1]);
    var filters = args.Skip(2).ToArray();
    foreach (var (n, c) in Samples.All())
    {
        if (filters.Length > 0 && !filters.Any(f => n.Contains(f, StringComparison.OrdinalIgnoreCase))) continue;
        c.Name = n.Replace('_', ' ');
        File.WriteAllText(Path.Combine(args[1], c.Id + ".json"), BuildingConfigSerializer.ToJson(c));
        Console.WriteLine($"wrote {c.Id}.json ({n})");
    }
    return;
}
// Layout maps: Architecte.Preview --layout-maps <outDir> [--sizes 4x3,8x6,16x12] [--seeds N] [--versions 2,3] [--render]
//   writes <outDir>/layouts.txt (one line per layout: version zone density WxD seed cells, row-major, cell = CellFunction digit)
//   and with --render a 3D thumbnail (level 3, vanilla style) per layout: <outDir>/v<ver>_<zone>_<density>_<W>x<D>_s<seed>.png
if (args.Length >= 2 && args[0] == "--layout-maps")
{
    var dir = args[1];
    Directory.CreateDirectory(dir);
    var sizes = new List<(int, int)> { (3, 3), (6, 4), (8, 6), (12, 8), (16, 12) };
    var seeds = 4;
    var versions = new[] { 2, 3 };
    var render = false;
    string? zoneFilter = null;
    var parking = "default"; // default (what the editor picks for a new design) | surface | underground
    for (var i = 2; i < args.Length; i++)
    {
        if (args[i] == "--sizes" && i + 1 < args.Length)
            sizes = args[++i].Split(',').Select(t => t.Split('x')).Select(a => (int.Parse(a[0]), int.Parse(a[1]))).ToList();
        else if (args[i] == "--seeds" && i + 1 < args.Length) seeds = int.Parse(args[++i]);
        else if (args[i] == "--versions" && i + 1 < args.Length) versions = args[++i].Split(',').Select(int.Parse).ToArray();
        else if (args[i] == "--zone" && i + 1 < args.Length) zoneFilter = args[++i];
        else if (args[i] == "--render") render = true;
        else if (args[i] == "--parking" && i + 1 < args.Length) parking = args[++i];
    }
    var lines = new List<string>();
    var gen = new BuildingGenerator();
    var gopts = new GenerationOptions { AtlasTileSize = 128 };
    var themes2 = new ProceduralTextureThemes();
    var tex2 = new Dictionary<string, TextureSet>();
    foreach (var ver in versions)
        foreach (ZoneKind zone in Enum.GetValues(typeof(ZoneKind)))
        {
            if (zoneFilter != null && !zone.ToString().Contains(zoneFilter, StringComparison.OrdinalIgnoreCase)) continue;
            foreach (Density den in Enum.GetValues(typeof(Density)))
                foreach (var (w, d) in sizes)
                    for (var sd = 0; sd < seeds; sd++)
                    {
                        var seed = (ulong)(1000 + sd * 7919);
                        var cfg = new BuildingConfig { Id = "map", Width = w, Depth = d, Zone = zone, Density = den, Seed = seed, GeneratorVersion = ver };
                        var pm = parking == "surface" ? Architecte.Core.Layout.ParkingMode.Surface
                            : parking == "underground" ? Architecte.Core.Layout.ParkingMode.Underground
                            : Architecte.Core.Layout.ParkingModes.DefaultFor(zone, den);
                        Architecte.Core.Layout.ParkingModes.Set(cfg, pm);
                        var lay = BuildingGenerator.LayoutFor(cfg);
                        var cells = string.Concat(lay.ToArray().Select(c => ((int)c).ToString()));
                        lines.Add($"{ver} {zone} {den} {w}x{d} {seed} {cells}");
                        if (!render) continue;
                        var b = gen.Generate(cfg, gopts);
                        if (!tex2.TryGetValue(b.TextureThemeId, out var ts)) { ts = themes2.Generate(b.TextureThemeId, 128); tex2[b.TextureThemeId] = ts; }
                        var img = ThumbnailRenderer.Render(b, ts.Albedo, new[] { 3 }, 480, 360, 2);
                        PngWriter.WriteFile(img, Path.Combine(dir, $"v{ver}_{zone}_{den}_{w}x{d}_s{seed}.png"));
                    }
        }
    File.WriteAllLines(Path.Combine(dir, "layouts.txt"), lines);
    Console.WriteLine($"wrote {lines.Count} layouts to {Path.GetFullPath(dir)}");
    return;
}
// Floor ranges: Architecte.Preview --floors <outDir>
//   one design per line-up rendered at several floor ranges (auto first): <outDir>/<design>_<min>-<max>.png (L1/L3/L5).
if (args.Length >= 2 && args[0] == "--floors")
{
    var dir = args[1];
    Directory.CreateDirectory(dir);
    var gen = new BuildingGenerator();
    var gopts = new GenerationOptions { AtlasTileSize = 128 };
    var themes3 = new ProceduralTextureThemes();
    var tex3 = new Dictionary<string, TextureSet>();
    var designs = new (string name, string style, ZoneKind zone, Density den, int w, int d, ulong seed, (int, int)[] ranges)[]
    {
        ("res_med_vanilla_6x4", "vanilla", ZoneKind.Residential, Density.Medium, 6, 4, 21, new[] { (0, 0), (2, 4), (4, 10), (8, 15) }),
        ("mixed_high_podium_8x6", "metro-podium", ZoneKind.MixedUse, Density.High, 8, 6, 7, new[] { (0, 0), (4, 8), (6, 20), (12, 40) }),
        ("office_high_terrace_6x5", "metro-terrace", ZoneKind.Office, Density.High, 6, 5, 3, new[] { (0, 0), (3, 6), (8, 24) }),
        ("res_high_courtyard_16x12", "vanilla", ZoneKind.Residential, Density.High, 16, 12, 5, new[] { (0, 0), (4, 6), (6, 14) }),
        ("res_low_houses_4x3", "vanilla", ZoneKind.Residential, Density.Low, 4, 3, 9, new[] { (0, 0), (1, 1), (2, 5) }),
    };
    foreach (var (name, style, zone, den, w, d, seed, ranges) in designs)
        foreach (var (mn, mx) in ranges)
        {
            var cfg = new BuildingConfig { Id = "floors", Width = w, Depth = d, Zone = zone, Density = den, StyleId = style, Seed = seed, MinFloors = mn, MaxFloors = mx };
            Architecte.Core.Layout.ParkingModes.Set(cfg, Architecte.Core.Layout.ParkingModes.DefaultFor(zone, den));
            var b = gen.Generate(cfg, gopts);
            if (!tex3.TryGetValue(b.TextureThemeId, out var ts)) { ts = themes3.Generate(b.TextureThemeId, 128); tex3[b.TextureThemeId] = ts; }
            var label = mn == 0 ? "auto" : $"{mn}-{mx}";
            var geoms = b.Geometries.Values.ToList();
            RenderRow(Path.Combine(dir, $"{name}_{label}.png"), geoms.Select(g => g.Lod0!).ToList(), ts.Albedo, w * 8f, d * 8f, 6f);
            var per = string.Join(" · ", Enumerable.Range(1, 5).Select(l => $"L{l} {b.ForLevel(l).Floors}"));
            var tris = string.Join("/", geoms.Select(g => g.Lod0!.TriangleCount));
            Console.WriteLine($"{name,-26} {label,-6} {per}   height L5 {b.ForLevel(5).HeightMeters:0.0} m, hh/jobs L5 {b.Stats[4].Households}/{b.Stats[4].Jobs}, tris {tris}");
        }
    Console.WriteLine($"Output: {Path.GetFullPath(dir)}");
    return;
}
// All-round facade check: Architecte.Preview --around <outDir> [name-substring ...]
//   renders level 3 and 5 of Samples.All + Samples.Big from the four aerial corners (front-left, front-right,
//   back-right, back-left) into <outDir>/<name>_around.png (one row per level + a row of street-height corner
//   close-ups of level 5), to check side / rear / courtyard walls.
if (args.Length >= 2 && args[0] == "--around")
{
    var dir = args[1];
    Directory.CreateDirectory(dir);
    var filters = args.Skip(2).ToArray();
    var gen = new BuildingGenerator();
    var gopts = new GenerationOptions { AtlasTileSize = 256 };
    var themes3 = new ProceduralTextureThemes();
    var tex3 = new Dictionary<string, TextureSet>();
    foreach (var (n, c) in Samples.All().Concat(Samples.Big()))
    {
        if (filters.Length > 0 && !filters.Any(f => n.Contains(f, StringComparison.OrdinalIgnoreCase))) continue;
        var b = gen.Generate(c, gopts);
        if (!tex3.TryGetValue(b.TextureThemeId, out var ts)) { ts = themes3.Generate(b.TextureThemeId, 256); tex3[b.TextureThemeId] = ts; }
        const int cw = 720, ch = 540;
        var levels = new[] { 3, 5 };
        var sheet = new TextureImage(cw * 4, ch * (levels.Length + 1));
        for (var li = 0; li < levels.Length; li++)
        {
            var mesh = b.ForLevel(levels[li]).Lod0!;
            var (mn, mx) = mesh.Bounds();
            var lotW = c.Width * 8f; var lotD = c.Depth * 8f;
            var target = new Vec3(lotW * 0.5f, System.Math.Max(mx.Y, 8f) * 0.35f, lotD * 0.5f);
            var radius = new Vec3(lotW, System.Math.Max(mx.Y, 8f), lotD).Length * 0.5f + 1f;
            var dist = radius / (float)System.Math.Sin(40f * System.Math.PI / 360.0) * 1.02f;
            var dirs = new[] { new Vec3(-0.75f, 0.6f, -1f), new Vec3(0.75f, 0.6f, -1f), new Vec3(0.75f, 0.6f, 1f), new Vec3(-0.75f, 0.6f, 1f) };
            for (var k = 0; k < 4; k++)
            {
                var r = new SoftwareRenderer(cw, ch, 2);
                r.LookAt(target + dirs[k].Normalized * dist, target, 40f);
                r.DrawGround(-12, -12, lotW + 12, lotD + 12, ThumbnailRenderer.GroundColour);
                r.Draw(mesh, ts.Albedo, Vec3.Zero);
                var img = r.Resolve();
                for (var y = 0; y < ch; y++)
                    for (var x = 0; x < cw; x++)
                        sheet.Set(k * cw + x, li * ch + y, img.Get(x, y));
            }
        }
        {
            // Last row: close-ups of the top level's four corners at street height (ground floors, side / rear walls).
            var mesh = b.ForLevel(levels[^1]).Lod0!;
            var (mn, mx) = mesh.Bounds();
            var dirs = new[] { new Vec3(-0.9f, 0.35f, -1f), new Vec3(0.9f, 0.35f, -1f), new Vec3(0.9f, 0.35f, 1f), new Vec3(-0.9f, 0.35f, 1f) };
            for (var k = 0; k < 4; k++)
            {
                var corner = new Vec3(k == 0 || k == 3 ? mn.X : mx.X, System.Math.Min(mx.Y, 12f) * 0.4f, k < 2 ? mn.Z : mx.Z);
                var r = new SoftwareRenderer(cw, ch, 2);
                r.LookAt(corner + dirs[k].Normalized * 30f, corner, 50f);
                r.DrawGround(mn.X - 12, mn.Z - 12, mx.X + 12, mx.Z + 12, ThumbnailRenderer.GroundColour);
                r.Draw(mesh, ts.Albedo, Vec3.Zero);
                var img = r.Resolve();
                for (var y = 0; y < ch; y++)
                    for (var x = 0; x < cw; x++)
                        sheet.Set(k * cw + x, levels.Length * ch + y, img.Get(x, y));
            }
        }
        PngWriter.WriteFile(sheet, Path.Combine(dir, $"{n}_around.png"));
        Console.WriteLine($"{n}: L3 {b.ForLevel(3).Lod0!.TriangleCount} tris, L5 {b.ForLevel(5).Lod0!.TriangleCount} tris");
    }
    return;
}
// Brick / glass looks: Architecte.Preview --themes <outDir> [name-substring ...]
//   per Samples.Themes design: <name>_levels.png (L1/L3/L5), <name>_street.png (street-level close-up of L5),
//   <name>_aerial.png (game-camera view of L3); plus <outDir>/street_brick.png, street_glass.png (a row of designs
//   along one street, as seen from the game camera) and the atlases.
if (args.Length >= 2 && args[0] == "--themes")
{
    var dir = args[1];
    Directory.CreateDirectory(dir);
    var filters = args.Skip(2).ToArray();
    var gen = new BuildingGenerator();
    var gopts = new GenerationOptions { AtlasTileSize = 256 };
    var themesT = new ProceduralTextureThemes();
    var texT = new Dictionary<string, TextureSet>();
    TextureSet TexT(string id)
    {
        if (!texT.TryGetValue(id, out var ts))
        {
            ts = themesT.Generate(id, 256); texT[id] = ts;
            PngWriter.WriteFile(ts.Albedo, Path.Combine(dir, $"atlas_{id}_albedo.png"));
            PngWriter.WriteFile(ts.Normal, Path.Combine(dir, $"atlas_{id}_normal.png"));
        }
        return ts;
    }
    foreach (var (n, c) in Samples.Themes())
    {
        if (filters.Length > 0 && !filters.Any(f => n.Contains(f, StringComparison.OrdinalIgnoreCase))) continue;
        var b = gen.Generate(c, gopts);
        var ts = TexT(b.TextureThemeId);
        var geoms = b.Geometries.Values.ToList();
        float lotW = c.Width * 8f, lotD = c.Depth * 8f;
        RenderRow(Path.Combine(dir, $"{n}_levels.png"), geoms.Select(g => g.Lod0!).ToList(), ts.Albedo, lotW, lotD, 6f);
        var top = b.ForLevel(5).Lod0!;
        var (mn, mx) = top.Bounds();
        {
            // street level: eye 1.7 m above the pavement, 16 m in front of the facade, looking at the lower floors
            var r = new SoftwareRenderer(1400, 1000, 2);
            var target = new Vec3(System.Math.Min(lotW * 0.5f, 10f), 5f, 0f);
            r.LookAt(new Vec3(target.X - 7f, 1.7f, -16f), target, 55f);
            r.DrawGround(mn.X - 8, -10f, mx.X + 8, mx.Z + 8, ThumbnailRenderer.GroundColour);
            r.Draw(top, ts.Albedo, Vec3.Zero);
            PngWriter.WriteFile(r.Resolve(), Path.Combine(dir, $"{n}_street.png"));
        }
        {
            var m3 = b.ForLevel(3).Lod0!;
            var (a0, a1) = m3.Bounds();
            var ctr = (a0 + a1) * 0.5f;
            var size = System.Math.Max(a1.X - a0.X, System.Math.Max(a1.Z - a0.Z, a1.Y));
            var r = new SoftwareRenderer(1400, 1000, 2);
            r.LookAt(ctr + new Vec3(-0.7f, 0.75f, -1.0f).Normalized * (size * 1.3f + 12f), ctr, 40f);
            r.DrawGround(a0.X - 15, a0.Z - 15, a1.X + 15, a1.Z + 15, ThumbnailRenderer.GroundColour);
            r.Draw(m3, ts.Albedo, Vec3.Zero);
            PngWriter.WriteFile(r.Resolve(), Path.Combine(dir, $"{n}_aerial.png"));
        }
        Console.WriteLine($"{n,-38} theme {b.TextureThemeId,-12} tris L1/L3/L5 {string.Join("/", new[] { 1, 3, 5 }.Select(l => b.ForLevel(l).Lod0!.TriangleCount))}  lod1 L5 {b.ForLevel(5).Lods[0].TriangleCount}  floors L5 {b.ForLevel(5).Floors} h {b.ForLevel(5).HeightMeters:0.0} m");
    }
    // Main street: a row of designs side by side along z = 0, seen from the game camera (about 45 degrees, 120 m away).
    foreach (var look in new[] { "brick", "glass" })
    {
        if (filters.Length > 0 && !filters.Any(f => look.Contains(f, StringComparison.OrdinalIgnoreCase))) continue;
        var row = look == "brick"
            ? new (ZoneKind z, Density d, int w, int dp, ulong seed, string tone, int level)[]
            {
                (ZoneKind.MixedUse, Density.Medium, 3, 4, 42, "red", 3), (ZoneKind.Commercial, Density.Low, 2, 3, 9, "brown", 5),
                (ZoneKind.MixedUse, Density.Medium, 4, 4, 77, "dark", 5), (ZoneKind.Commercial, Density.Medium, 3, 4, 13, "red", 3),
                (ZoneKind.MixedUse, Density.Medium, 2, 4, 5, "brown", 1), (ZoneKind.Commercial, Density.Low, 4, 3, 31, "red", 5),
            }
            : new (ZoneKind z, Density d, int w, int dp, ulong seed, string tone, int level)[]
            {
                (ZoneKind.Office, Density.High, 4, 4, 42, "", 5), (ZoneKind.Residential, Density.High, 4, 4, 17, "", 3),
                (ZoneKind.MixedUse, Density.Medium, 3, 4, 23, "", 5), (ZoneKind.Commercial, Density.Medium, 4, 3, 9, "", 3),
                (ZoneKind.Residential, Density.Medium, 3, 4, 5, "", 5),
            };
        var meshes = new List<(MeshData m, TextureImage a, float x)>();
        var x0 = 0f;
        foreach (var (z, d, w, dp, seed, tone, level) in row)
        {
            var cfg = new BuildingConfig { Id = "street", StyleId = look, Zone = z, Density = d, Width = w, Depth = dp, Seed = seed };
            if (tone.Length > 0) cfg.StyleOptions[Architecte.Core.Styles.BrickStyle.ToneOptionKey] = tone;
            var b = gen.Generate(cfg, gopts);
            meshes.Add((b.ForLevel(level).Lod0!, TexT(b.TextureThemeId).Albedo, x0));
            x0 += w * 8f;
        }
        foreach (var (tag, eyeDir, dist) in new[] { ("street", new Vec3(-0.45f, 0.9f, -1f), 1.0f), ("street_far", new Vec3(-0.45f, 0.9f, -1f), 1.9f), ("street_low", new Vec3(-0.3f, 0.2f, -1f), 0.75f) })
        {
            var r = new SoftwareRenderer(1600, 1000, 2);
            var ctr = new Vec3(x0 * 0.5f, 8f, 14f);
            r.LookAt(ctr + eyeDir.Normalized * (x0 * dist + 20f), ctr, 40f);
            r.DrawGround(-20, -15, x0 + 20, 60, ThumbnailRenderer.GroundColour);
            foreach (var (m, a, x) in meshes) r.Draw(m, a, new Vec3(x, 0, 0));
            PngWriter.WriteFile(r.Resolve(), Path.Combine(dir, $"{tag}_{look}.png"));
        }
    }
    Console.WriteLine($"Output: {Path.GetFullPath(dir)}");
    return;
}
// Styles study: Architecte.Preview --styles <outDir> [name-substring ...]
//   per Samples.Styles design: <name>_levels.png, <name>_street.png, <name>_aerial.png (as --themes);
//   compare_<lot>_L<level>.png: the same lot and seed in brick, glass, haussmann, altbau and swiss side by side;
//   street_<style>.png / street_<style>_low.png: a row of designs along one street from the game camera.
if (args.Length >= 2 && args[0] == "--styles")
{
    var dir = args[1];
    Directory.CreateDirectory(dir);
    var filters = args.Skip(2).ToArray();
    bool Want(string n) => filters.Length == 0 || filters.Any(f => n.Contains(f, StringComparison.OrdinalIgnoreCase));
    var gen = new BuildingGenerator();
    var gopts = new GenerationOptions { AtlasTileSize = 256 };
    var themesS = new ProceduralTextureThemes();
    var texS = new Dictionary<string, TextureSet>();
    TextureSet TexS(string id)
    {
        if (!texS.TryGetValue(id, out var ts))
        {
            ts = themesS.Generate(id, 256); texS[id] = ts;
            PngWriter.WriteFile(ts.Albedo, Path.Combine(dir, $"atlas_{id}_albedo.png"));
        }
        return ts;
    }
    foreach (var (n, c) in Samples.Styles())
    {
        if (!Want(n)) continue;
        var sw = Stopwatch.StartNew();
        var b = gen.Generate(c, gopts);
        var ts = TexS(b.TextureThemeId);
        var geoms = b.Geometries.Values.ToList();
        float lotW = c.Width * 8f, lotD = c.Depth * 8f;
        RenderRow(Path.Combine(dir, $"{n}_levels.png"), geoms.Select(g => g.Lod0!).ToList(), ts.Albedo, lotW, lotD, 6f);
        var top = b.ForLevel(5).Lod0!;
        var (mn, mx) = top.Bounds();
        {
            var r = new SoftwareRenderer(1400, 1000, 2);
            var target = new Vec3(System.Math.Min(lotW * 0.5f, 10f), 7f, 0f);
            r.LookAt(new Vec3(target.X - 8f, 1.7f, -18f), target, 60f);
            r.DrawGround(mn.X - 8, -10f, mx.X + 8, mx.Z + 8, ThumbnailRenderer.GroundColour);
            r.Draw(top, ts.Albedo, Vec3.Zero);
            PngWriter.WriteFile(r.Resolve(), Path.Combine(dir, $"{n}_street.png"));
        }
        foreach (var lvl in new[] { 3, 5 })
        {
            var m3 = b.ForLevel(lvl).Lod0!;
            var (a0, a1) = m3.Bounds();
            var ctr = (a0 + a1) * 0.5f;
            var size = System.Math.Max(a1.X - a0.X, System.Math.Max(a1.Z - a0.Z, a1.Y));
            var r = new SoftwareRenderer(1400, 1000, 2);
            r.LookAt(ctr + new Vec3(-0.7f, 0.75f, -1.0f).Normalized * (size * 1.3f + 12f), ctr, 40f);
            r.DrawGround(a0.X - 15, a0.Z - 15, a1.X + 15, a1.Z + 15, ThumbnailRenderer.GroundColour);
            r.Draw(m3, ts.Albedo, Vec3.Zero);
            PngWriter.WriteFile(r.Resolve(), Path.Combine(dir, $"{n}_aerial_L{lvl}.png"));
        }
        Console.WriteLine($"{n,-38} theme {b.TextureThemeId,-10} tris L1/L3/L5 {string.Join("/", new[] { 1, 3, 5 }.Select(l => b.ForLevel(l).Lod0!.TriangleCount))}  lod1 L5 {b.ForLevel(5).Lods[0].TriangleCount}  floors L1/L3/L5 {string.Join("/", new[] { 1, 3, 5 }.Select(l => b.ForLevel(l).Floors))} h L5 {b.ForLevel(5).HeightMeters:0.0} m  {sw.ElapsedMilliseconds} ms");
    }
    // Comparison sheets: one lot, five styles, side by side (same camera, same seed).
    var styleIds = new[] { "brick", "glass", "haussmann", "altbau", "swiss", "georgian" };
    foreach (var (tag, zone, dens, w, dp, seed) in new[]
    {
        ("mixed_4x4", ZoneKind.MixedUse, Density.Medium, 4, 4, 42UL),
        ("res_3x5", ZoneKind.Residential, Density.High, 3, 5, 17UL),
        ("com_6x4", ZoneKind.Commercial, Density.Medium, 6, 4, 9UL),
        ("res_courtyard_10x8", ZoneKind.Residential, Density.High, 10, 8, 23UL),
    })
    {
        if (!Want("compare_" + tag)) continue;
        foreach (var lvl in new[] { 1, 3, 5 })
        {
            var r = new SoftwareRenderer(2000, 900, 2);
            var step = w * 8f + 10f;
            var totalW = step * styleIds.Length - 10f;
            float maxH = 0f;
            var meshes = new List<(MeshData m, TextureImage a, float x)>();
            for (var i = 0; i < styleIds.Length; i++)
            {
                var cfg = new BuildingConfig { Id = "cmp", StyleId = styleIds[i], Zone = zone, Density = dens, Width = w, Depth = dp, Seed = seed };
                var b = gen.Generate(cfg, gopts);
                var g = b.ForLevel(lvl);
                maxH = System.Math.Max(maxH, g.HeightMeters + 6f);
                meshes.Add((g.Lod0!, TexS(b.TextureThemeId).Albedo, i * step));
            }
            var ctrC = new Vec3(totalW * 0.5f, maxH * 0.35f, dp * 4f);
            r.LookAt(ctrC + new Vec3(-0.1f, 0.5f, -1f).Normalized * (totalW * 0.7f + maxH), ctrC, 38f);
            r.DrawGround(-30, -30, totalW + 30, dp * 8f + 30, ThumbnailRenderer.GroundColour);
            foreach (var (m, a, x) in meshes) r.Draw(m, a, new Vec3(x, 0, 0));
            PngWriter.WriteFile(r.Resolve(), Path.Combine(dir, $"compare_{tag}_L{lvl}.png"));
        }
    }
    // Corner lots ("decorate sides"): a corner building (left side decorated, full lot) with a plain row neighbour on
    // its right, seen from the front-left corner of the crossing; L3 and L5. corner_haussmann_row: a street row of
    // Haussmann blocks ending (on the left) in a decorated corner building.
    BuildingConfig RowCfg(string style, ZoneKind z, Density d, int w, int dp, ulong seed, string? sides)
    {
        var c = new BuildingConfig { Id = "corner", StyleId = style, Zone = z, Density = d, Width = w, Depth = dp, Seed = seed, LayoutMode = LayoutMode.Manual };
        c.Cells = Enumerable.Repeat(CellFunction.Building, w * dp).ToArray();
        if (sides != null) c.StyleOptions[StyleBase.SidesOptionKey] = sides;
        return c;
    }
    foreach (var look in new[] { "haussmann", "altbau", "georgian" })
    {
        if (!Want("corner_" + look)) continue;
        foreach (var lvl in new[] { 3, 5 })
        {
            var corner = gen.Generate(RowCfg(look, ZoneKind.MixedUse, Density.Medium, 3, 4, 42, StyleBase.SidesLeft), gopts);
            var next = gen.Generate(RowCfg(look, ZoneKind.Residential, Density.Medium, 2, 4, 9, null), gopts);
            var a = TexS(corner.TextureThemeId).Albedo;
            var r = new SoftwareRenderer(1600, 1100, 2);
            var h = corner.ForLevel(lvl).HeightMeters;
            var ctr = new Vec3(14f, h * 0.45f, 12f);
            r.LookAt(ctr + new Vec3(-1f, 0.45f, -1f).Normalized * (h * 1.2f + 40f), ctr, 40f);
            r.DrawGround(-40, -40, 70, 70, ThumbnailRenderer.GroundColour);
            r.Draw(corner.ForLevel(lvl).Lod0!, a, Vec3.Zero);
            r.Draw(next.ForLevel(lvl).Lod0!, a, new Vec3(24f, 0, 0));
            PngWriter.WriteFile(r.Resolve(), Path.Combine(dir, $"corner_{look}_L{lvl}.png"));
        }
    }
    if (Want("corner_haussmann_row"))
    {
        var row = new (ZoneKind z, Density d, int w, int dp, ulong seed, int level, string? sides)[]
        {
            (ZoneKind.MixedUse, Density.High, 4, 4, 42, 5, StyleBase.SidesLeft), (ZoneKind.Residential, Density.High, 2, 4, 9, 5, null),
            (ZoneKind.MixedUse, Density.Medium, 3, 4, 77, 3, null), (ZoneKind.Commercial, Density.High, 3, 4, 13, 5, null),
            (ZoneKind.Residential, Density.Medium, 2, 4, 5, 3, null), (ZoneKind.Residential, Density.High, 3, 4, 31, 5, null),
        };
        var meshes = new List<(MeshData m, TextureImage a, float x)>();
        var x0 = 0f;
        foreach (var (z, d, w, dp, seed, level, sides) in row)
        {
            var b = gen.Generate(RowCfg("haussmann", z, d, w, dp, seed, sides), gopts);
            meshes.Add((b.ForLevel(level).Lod0!, TexS(b.TextureThemeId).Albedo, x0));
            x0 += w * 8f;
        }
        foreach (var (tag, eyeDir, dist) in new[] { ("corner_haussmann_row", new Vec3(-1.1f, 0.6f, -1f), 0.6f), ("corner_haussmann_row_low", new Vec3(-1.4f, 0.2f, -1f), 0.55f) })
        {
            var r = new SoftwareRenderer(1800, 1000, 2);
            var ctr = new Vec3(x0 * 0.33f, 10f, 14f);
            r.LookAt(ctr + eyeDir.Normalized * (x0 * dist + 20f), ctr, 40f);
            r.DrawGround(-40, -30, x0 + 20, 60, ThumbnailRenderer.GroundColour);
            foreach (var (m, a, x) in meshes) r.Draw(m, a, new Vec3(x, 0, 0));
            PngWriter.WriteFile(r.Resolve(), Path.Combine(dir, $"{tag}.png"));
        }
    }
    // Street rows.
    foreach (var look in new[] { "haussmann", "altbau", "swiss", "georgian" })
    {
        if (!Want("street_" + look)) continue;
        var row = look == "swiss"
            ? new (ZoneKind z, Density d, int w, int dp, ulong seed, int level)[]
            {
                (ZoneKind.Residential, Density.Medium, 4, 4, 42, 3), (ZoneKind.Residential, Density.Medium, 3, 4, 9, 5),
                (ZoneKind.MixedUse, Density.Medium, 4, 4, 77, 5), (ZoneKind.Residential, Density.Low, 3, 3, 13, 3),
                (ZoneKind.Residential, Density.Medium, 4, 4, 5, 1),
            }
            : new (ZoneKind z, Density d, int w, int dp, ulong seed, int level)[]
            {
                (ZoneKind.MixedUse, Density.High, 3, 4, 42, 5), (ZoneKind.Residential, Density.High, 2, 4, 9, 5),
                (ZoneKind.MixedUse, Density.Medium, 4, 4, 77, 3), (ZoneKind.Commercial, Density.High, 3, 4, 13, 5),
                (ZoneKind.Residential, Density.Medium, 2, 4, 5, 3), (ZoneKind.Office, Density.High, 4, 4, 31, 5),
            };
        var meshes = new List<(MeshData m, TextureImage a, float x)>();
        var x0 = 0f;
        foreach (var (z, d, w, dp, seed, level) in row)
        {
            var cfg = new BuildingConfig { Id = "street", StyleId = look, Zone = z, Density = d, Width = w, Depth = dp, Seed = seed };
            var b = gen.Generate(cfg, gopts);
            meshes.Add((b.ForLevel(level).Lod0!, TexS(b.TextureThemeId).Albedo, x0));
            x0 += w * 8f;
        }
        foreach (var (tag, eyeDir, dist) in new[] { ("street", new Vec3(-0.45f, 0.9f, -1f), 1.0f), ("street_low", new Vec3(-0.3f, 0.2f, -1f), 0.75f) })
        {
            var r = new SoftwareRenderer(1600, 1000, 2);
            var ctr = new Vec3(x0 * 0.5f, 9f, 14f);
            r.LookAt(ctr + eyeDir.Normalized * (x0 * dist + 20f), ctr, 40f);
            r.DrawGround(-20, -15, x0 + 20, 60, ThumbnailRenderer.GroundColour);
            foreach (var (m, a, x) in meshes) r.Draw(m, a, new Vec3(x, 0, 0));
            PngWriter.WriteFile(r.Resolve(), Path.Combine(dir, $"{tag}_{look}.png"));
        }
    }
    Console.WriteLine($"Output: {Path.GetFullPath(dir)}");
    return;
}
// Colour variation: Architecte.Preview --recolor <outDir>
//   per theme: recolor_<theme>.png = [before (painted albedo) | after (neutral x default colours) | |difference| x8 |
//   red/green/blue channel check] and variety_<theme>.png (the same design with the first 8 "varied" colour sets, as
//   the game would pick them per building); plus the control mask atlases.
if (args.Length >= 2 && args[0] == "--recolor")
{
    var dir = args[1];
    Directory.CreateDirectory(dir);
    var gen = new BuildingGenerator();
    var gopts = new GenerationOptions { AtlasTileSize = 256 };
    var themesR = new ProceduralTextureThemes();
    var designs = new (string theme, BuildingConfig cfg)[]
    {
        ("vanilla", new BuildingConfig { Id = "rc", StyleId = "vanilla", Zone = ZoneKind.MixedUse, Density = Density.Medium, Width = 4, Depth = 4, Seed = 42 }),
        ("metro-podium", new BuildingConfig { Id = "rc", StyleId = "metro-podium", Zone = ZoneKind.Office, Density = Density.High, Width = 4, Depth = 4, Seed = 42 }),
        ("metro-terrace", new BuildingConfig { Id = "rc", StyleId = "metro-terrace", Zone = ZoneKind.Residential, Density = Density.Medium, Width = 4, Depth = 4, Seed = 17 }),
        ("brick", WithTone(new BuildingConfig { Id = "rc", StyleId = "brick", Zone = ZoneKind.MixedUse, Density = Density.Medium, Width = 3, Depth = 4, Seed = 42 }, "red")),
        ("brick-brown", WithTone(new BuildingConfig { Id = "rc", StyleId = "brick", Zone = ZoneKind.Commercial, Density = Density.Low, Width = 3, Depth = 3, Seed = 9 }, "brown")),
        ("brick-dark", WithTone(new BuildingConfig { Id = "rc", StyleId = "brick", Zone = ZoneKind.MixedUse, Density = Density.Medium, Width = 4, Depth = 4, Seed = 77 }, "dark")),
        ("glass", new BuildingConfig { Id = "rc", StyleId = "glass", Zone = ZoneKind.Residential, Density = Density.High, Width = 4, Depth = 4, Seed = 17 }),
    };
    foreach (var (theme, cfg) in designs)
    {
        var b = gen.Generate(cfg, gopts);
        if (b.TextureThemeId != theme) throw new InvalidOperationException($"{theme}: design drew {b.TextureThemeId}");
        var set = themesR.Generate(theme, 256, true);
        PngWriter.WriteFile(set.Control!, Path.Combine(dir, $"control_{theme}.png"));
        var mesh = b.ForLevel(3).Lod0!;
        var after = ColorVariation.Apply(set.Albedo, set.Control!, set.DefaultTints!);
        var rgb = ColorVariation.Apply(set.Albedo, set.Control!, Architecte.Core.Styles.DesignColors.DebugRgb);
        var shots = new List<TextureImage> { Shot(mesh, set.LegacyAlbedo!), Shot(mesh, after) };
        shots.Add(Diff(shots[0], shots[1], 8));
        shots.Add(Shot(mesh, rgb));
        PngWriter.WriteFile(Grid(shots, 4), Path.Combine(dir, $"recolor_{theme}.png"));
        var sets = ColorVariation.VariationSets(set.DefaultTints!, ColorVariety.Varied, theme);
        var variety = sets.Take(8).Select(t => Shot(mesh, ColorVariation.Apply(set.Albedo, set.Control!, t), 560, 420)).ToList();
        PngWriter.WriteFile(Grid(variety, 4), Path.Combine(dir, $"variety_{theme}.png"));
        long maxD = 0, sum = 0; var a0 = shots[0].Pixels; var a1 = shots[1].Pixels;
        for (int i = 0; i < a0.Length; i += 4) { int d = System.Math.Max(System.Math.Abs(a0[i] - a1[i]), System.Math.Max(System.Math.Abs(a0[i + 1] - a1[i + 1]), System.Math.Abs(a0[i + 2] - a1[i + 2]))); sum += d; maxD = System.Math.Max(maxD, d); }
        Console.WriteLine($"{theme,-14} default {set.DefaultTints}  render before/after: mean |d| {(double)sum / (a0.Length / 4):0.000}, max {maxD}; {sets.Count} varied sets");
    }
    Console.WriteLine($"Output: {Path.GetFullPath(dir)}");
    return;

    static BuildingConfig WithTone(BuildingConfig c, string tone) { c.StyleOptions[Architecte.Core.Styles.BrickStyle.ToneOptionKey] = tone; return c; }

    static TextureImage Shot(MeshData m, TextureImage albedo, int w = 700, int h = 520)
    {
        var (a0, a1) = m.Bounds();
        var ctr = (a0 + a1) * 0.5f;
        var size = System.Math.Max(a1.X - a0.X, System.Math.Max(a1.Z - a0.Z, a1.Y));
        var r = new SoftwareRenderer(w, h, 2);
        r.LookAt(ctr + new Vec3(-0.7f, 0.55f, -1.0f).Normalized * (size * 1.3f + 10f), ctr, 40f);
        r.DrawGround(a0.X - 15, a0.Z - 15, a1.X + 15, a1.Z + 15, ThumbnailRenderer.GroundColour);
        r.Draw(m, albedo, Vec3.Zero);
        return r.Resolve();
    }

    static TextureImage Diff(TextureImage a, TextureImage b, int gain)
    {
        var o = new TextureImage(a.Width, a.Height);
        for (int i = 0; i < a.Pixels.Length; i += 4)
        {
            for (int c = 0; c < 3; c++) o.Pixels[i + c] = (byte)System.Math.Min(255, System.Math.Abs(a.Pixels[i + c] - b.Pixels[i + c]) * gain);
            o.Pixels[i + 3] = 255;
        }
        return o;
    }

    static TextureImage Grid(List<TextureImage> imgs, int cols)
    {
        int w = imgs[0].Width, h = imgs[0].Height, rows = (imgs.Count + cols - 1) / cols, gap = 6;
        var o = new TextureImage(cols * w + (cols - 1) * gap, rows * h + (rows - 1) * gap);
        o.Fill(new Rgba32(255, 255, 255, 255));
        for (int k = 0; k < imgs.Count; k++)
        {
            int ox = (k % cols) * (w + gap), oy = (k / cols) * (h + gap);
            for (int y = 0; y < h; y++)
                Buffer.BlockCopy(imgs[k].Pixels, y * w * 4, o.Pixels, ((oy + y) * o.Width + ox) * 4, w * 4);
        }
        return o;
    }
}
var outDir = "preview-out";
var writeObj = false;
var closeup = false;
var big = false;
var glassTint = false;
string? only = null;
for (var i = 0; i < args.Length; i++)
{
    if (args[i] == "--obj") writeObj = true;
    else if (args[i] == "--closeup") closeup = true;
    else if (args[i] == "--big") big = true;
    else if (args[i] == "--glass") glassTint = true;
    else if (args[i] == "--only" && i + 1 < args.Length) only = args[++i];
    else outDir = args[i];
}
Directory.CreateDirectory(outDir);

const int TileSize = 256;
var themes = new ProceduralTextureThemes();
var textureCache = new Dictionary<string, TextureSet>();
TextureSet Tex(string theme)
{
    if (!textureCache.TryGetValue(theme, out var set))
    {
        set = themes.Generate(theme, TileSize);
        textureCache[theme] = set;
        PngWriter.WriteFile(set.Albedo, Path.Combine(outDir, $"{theme}_albedo.png"));
        PngWriter.WriteFile(set.Normal, Path.Combine(outDir, $"{theme}_normal.png"));
        PngWriter.WriteFile(set.Mask, Path.Combine(outDir, $"{theme}_mask.png"));
    }
    return set;
}

var generator = new BuildingGenerator();
var opts = new GenerationOptions { AtlasTileSize = TileSize };
Console.WriteLine($"{"sample",-34} {"lvl",3} {"tris",6} {"lod1",5} {"lod2",5} {"lod3",5} {"height",7} {"floors",6} {"hh",4} {"jobs",5}");

foreach (var (name, cfg) in big ? Samples.Big() : Samples.All())
{
    if (only != null && !name.Contains(only, StringComparison.OrdinalIgnoreCase)) continue;
    var sw = Stopwatch.StartNew();
    var b = generator.Generate(cfg, opts);
    var genMs = sw.ElapsedMilliseconds;
    var tex = Tex(b.TextureThemeId);

    foreach (var issue in b.LayoutIssues) Console.WriteLine($"   layout {issue.Severity}: {issue.Message}");
    foreach (var lvl in new[] { 1, 2, 3, 4, 5 })
    {
        var g = b.ForLevel(lvl);
        var s = b.Stats[lvl - 1];
        Console.WriteLine($"{(lvl == 1 ? name : ""),-34} L{lvl,1} {g.Lod0!.TriangleCount,6} {g.Lods[0].TriangleCount,5} {g.Lods[1].TriangleCount,5} {g.Lods[2].TriangleCount,5} {g.HeightMeters,6:0.0}m {g.Floors,6} {s.Households,4} {s.Jobs,5}");
    }
    Console.WriteLine($"   ({genMs} ms, layout {Layout(b)})");

    // L1/L3/L5 (each distinct geometry level) side by side.
    var geoms = b.Geometries.Values.ToList();
    var lotW = cfg.Width * 8f; var lotD = cfg.Depth * 8f; var gap = 6f;
    RenderRow(Path.Combine(outDir, $"{name}_levels.png"), geoms.Select(g => g.Lod0!).ToList(), tex.Albedo, lotW, lotD, gap);
    var top = geoms[^1];
    var lods = new List<MeshData> { top.Lod0! }; lods.AddRange(top.Lods);
    RenderRow(Path.Combine(outDir, $"{name}_lods.png"), lods, tex.Albedo, lotW, lotD, gap);
    RenderProps(Path.Combine(outDir, $"{name}_props.png"), b, tex.Albedo, lotW, lotD, gap);

    if (closeup)
    {
        // Close view of the front-left corner of the top level (LOD0), sun from the front-right.
        var m = top.Lod0!;
        var (mn, mx) = m.Bounds();
        var r = new Architecte.Core.Preview.SoftwareRenderer(1400, 1000, 2);
        if (glassTint) r.GlassTint = new Vec3(0.55f, 1.25f, 1.6f);
        var h = System.Math.Min(mx.Y, 14f);
        var target = new Vec3(mn.X + System.Math.Min(6f, (mx.X - mn.X) * 0.35f), h * 0.45f, mn.Z);
        var eye = target + new Vec3(-9f, 4.5f, -13f);
        r.LookAt(eye, target, 50f);
        r.DrawGround(mn.X - 30, mn.Z - 30, mx.X + 30, mx.Z + 30, ThumbnailRenderer.GroundColour);
        r.Draw(m, tex.Albedo, Vec3.Zero);
        PngWriter.WriteFile(r.Resolve(), Path.Combine(outDir, $"{name}_closeup.png"));
    }

    if (writeObj)
        foreach (var g in geoms)
            ObjWriter.WriteFiles(outDir, $"{name}_G{g.GeometryLevel}", g.Lod0!,
                new ObjTextureNames { Albedo = $"{b.TextureThemeId}_albedo.png", Normal = $"{b.TextureThemeId}_normal.png" }, false);
}
Console.WriteLine($"Output: {Path.GetFullPath(outDir)}");

static string Layout(GeneratedBuilding b)
{
    var rows = new List<string>();
    for (var z = b.Layout.Depth - 1; z >= 0; z--)
    {
        var r = "";
        for (var x = 0; x < b.Layout.Width; x++) r += "·BWPCGZR"[(int)b.Layout[x, z]];
        rows.Add(r);
    }
    return string.Join("/", rows) + " (front last)";
}

static void RenderRow(string path, List<MeshData> meshes, TextureImage albedo, float lotW, float lotD, float gap)
    => PngWriter.WriteFile(ThumbnailRenderer.RenderRow(meshes, albedo, lotW, lotD, gap, 360 * meshes.Count, 480), path);

// Levels 1, 3, 5 with the planned props as coloured marker boxes (the game shows the real vanilla prefabs).
static void RenderProps(string path, GeneratedBuilding b, TextureImage albedo, float lotW, float lotD, float gap)
{
    var plan = Architecte.Core.Props.PropPlanner.Plan(b);
    var levels = new[] { 1, 3, 5 };
    var step = lotW + gap;
    var maxY = levels.Max(l => b.ForLevel(l).HeightMeters);
    var r = new SoftwareRenderer(360 * levels.Length, 480, 2);
    var totalW = step * levels.Length - gap;
    r.FrameBounds(new Vec3(0, 0, 0), new Vec3(totalW, System.Math.Max(maxY, 8f), lotD));
    r.DrawGround(-30, -30, totalW + 30, lotD + 30, ThumbnailRenderer.GroundColour);
    var counts = new List<string>();
    for (var i = 0; i < levels.Length; i++)
    {
        var off = new Vec3(i * step, 0, 0);
        r.Draw(b.ForLevel(levels[i]).Lod0!, albedo, off);
        var props = plan.ForLevel(levels[i]);
        r.Draw(PropMarkers.Build(props), null, off);
        r.Draw(PropMarkers.BuildSegments(plan.SegmentsForLevel(levels[i])), null, off);
        counts.Add($"L{levels[i]}: {props.Count} + {plan.SegmentsForLevel(levels[i]).Count} seg (" + string.Join(", ", props.GroupBy(p => p.Kind).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}")) + ")");
    }
    PngWriter.WriteFile(r.Resolve(), path);
    Console.WriteLine("   props " + string.Join(" | ", counts));
    // Close-up of level 5 (ground clutter is hard to see in the row).
    var big = new SoftwareRenderer(1000, 760, 2);
    big.FrameBounds(new Vec3(0, 0, 0), new Vec3(lotW, System.Math.Min(System.Math.Max(b.ForLevel(5).HeightMeters, 8f), 14f), lotD), 30f);
    big.DrawGround(-30, -30, lotW + 30, lotD + 30, ThumbnailRenderer.GroundColour);
    big.Draw(b.ForLevel(5).Lod0!, albedo, new Vec3(0, 0, 0));
    big.Draw(PropMarkers.Build(plan.ForLevel(5)), null, new Vec3(0, 0, 0));
    big.Draw(PropMarkers.BuildSegments(plan.SegmentsForLevel(5)), null, new Vec3(0, 0, 0));
    PngWriter.WriteFile(big.Resolve(), path.Replace("_props.png", "_props_L5.png"));
}
