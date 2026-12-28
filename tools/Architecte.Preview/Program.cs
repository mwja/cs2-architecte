using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Export;
using Architecte.Core.Generation;
using Architecte.Core.Geometry;
using Architecte.Core.Math;
using Architecte.Core.Textures;
using Architecte.Preview;

// Architecte headless preview.
//   Architecte.Preview [outDir] [--obj] [--only <name-substring>]
// Writes per sample: <name>_levels.png (L1/L3/L5 side by side), <name>_lods.png (LOD0..3 of the top level),
// and with --obj: <name>_G<level>.obj/.mtl referencing the theme atlases (<theme>_albedo.png etc.).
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
var outDir = "preview-out";
var writeObj = false;
string? only = null;
for (var i = 0; i < args.Length; i++)
{
    if (args[i] == "--obj") writeObj = true;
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

foreach (var (name, cfg) in Samples.All())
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
        for (var x = 0; x < b.Layout.Width; x++) r += "·BWPCGZ"[(int)b.Layout[x, z]];
        rows.Add(r);
    }
    return string.Join("/", rows) + " (front last)";
}

static void RenderRow(string path, List<MeshData> meshes, TextureImage albedo, float lotW, float lotD, float gap)
{
    var step = lotW + gap;
    var r = new SoftwareRenderer(360 * meshes.Count, 480);
    var max = new Vec3(0, 0, 0);
    foreach (var m in meshes) { var (_, mx) = m.Bounds(); max = Vec3.Max(max, mx); }
    var totalW = step * meshes.Count - gap;
    r.FrameBounds(new Vec3(0, 0, 0), new Vec3(totalW, System.Math.Max(max.Y, 8f), lotD));
    r.DrawGround(-30, -30, totalW + 30, lotD + 30, new Rgba32(120, 128, 110));
    for (var i = 0; i < meshes.Count; i++)
        r.Draw(meshes[i], albedo, new Vec3(i * step, 0, 0));
    PngWriter.WriteFile(r.Resolve(), path);
}
