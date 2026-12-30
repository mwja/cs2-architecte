using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Geometry;
using Architecte.Core.Layout;
using Architecte.Core.Styles;
using Architecte.Core.Textures;

namespace Architecte.Core.Tests.Styles
{
    /// <summary>Pins the exact output of the styles and themes that existed before 1.1 (vanilla, metro-podium,
    /// metro-terrace): adding styles / themes / palette options must never change a saved building or an existing
    /// atlas. If one of these fails, an old design would look different after the update.
    /// Regenerate (only for an intended, versioned change): set ARCHITECTE_DUMP_GOLDEN=&lt;file&gt; and run this class.</summary>
    public class LegacyOutputGoldenTests
    {
        private static readonly string[] LegacyThemes = { "vanilla", "metro-podium", "metro-terrace" };

        public static IEnumerable<(string name, BuildingConfig cfg)> LegacyDesigns()
        {
            var styles = new[] { "vanilla", "metro-podium", "metro-terrace" };
            var sizes = new[] { (2, 3), (6, 4), (16, 12) };
            foreach (var s in styles)
                foreach (ZoneKind z in Enum.GetValues(typeof(ZoneKind)))
                    foreach (Density d in Enum.GetValues(typeof(Density)))
                        foreach (var (w, dp) in sizes)
                        {
                            var seed = (ulong)(w * 131 + dp * 17 + (int)z * 7 + (int)d);
                            yield return ($"{s}_{z}_{d}_{w}x{dp}", new BuildingConfig
                            {
                                Id = "golden", StyleId = s, Zone = z, Density = d, Width = w, Depth = dp, Seed = seed,
                            });
                        }
        }

        private static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).Substring(0, 16);

        public static string MeshHash(MeshData m)
        {
            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);
            foreach (var p in m.Positions) { bw.Write(p.X); bw.Write(p.Y); bw.Write(p.Z); }
            foreach (var u in m.Uv0) { bw.Write(u.X); bw.Write(u.Y); }
            foreach (var n in m.Normals) { bw.Write(n.X); bw.Write(n.Y); bw.Write(n.Z); }
            foreach (var sm in m.SubMeshes) { bw.Write(sm.Count); foreach (var i in sm) bw.Write(i); }
            bw.Flush();
            return Hash(ms.ToArray());
        }

        public static string BuildingHash(GeneratedBuilding b)
        {
            var parts = new List<string> { b.TextureThemeId };
            foreach (var g in b.Geometries.Values)
            {
                parts.Add(MeshHash(g.Lod0!));
                foreach (var l in g.Lods) parts.Add(MeshHash(l));
            }
            return Hash(System.Text.Encoding.UTF8.GetBytes(string.Join("|", parts)));
        }

        public static string ThemeHash(string theme)
        {
            var s = new ProceduralTextureThemes().Generate(theme, 64);
            return Hash(s.Albedo.Pixels.Concat(s.Normal.Pixels).Concat(s.Mask.Pixels).ToArray());
        }

        private static Dictionary<string, string> Expected()
        {
            var d = new Dictionary<string, string>();
            foreach (var line in Golden.Split('\n'))
            {
                var t = line.Trim();
                if (t.Length == 0) continue;
                var sp = t.Split(' ');
                d[sp[0]] = sp[1];
            }
            return d;
        }

        [Fact]
        public void LegacyThemesAndDesigns_AreByteIdentical()
        {
            var actual = new List<(string, string)>();
            foreach (var t in LegacyThemes) actual.Add(("theme:" + t, ThemeHash(t)));
            var gen = new BuildingGenerator();
            foreach (var (n, c) in LegacyDesigns()) actual.Add((n, BuildingHash(gen.Generate(c))));

            var dump = Environment.GetEnvironmentVariable("ARCHITECTE_DUMP_GOLDEN");
            if (!string.IsNullOrEmpty(dump))
            {
                File.WriteAllLines(dump, actual.Select(a => a.Item1 + " " + a.Item2));
                return;
            }
            var exp = Expected();
            var diffs = actual.Where(a => !exp.TryGetValue(a.Item1, out var h) || h != a.Item2).Select(a => a.Item1).ToList();
            Assert.True(diffs.Count == 0, "changed: " + string.Join(", ", diffs));
            Assert.Equal(exp.Count, actual.Count);
        }

        /// <summary>Brick and glass (1.1): pinned too, so they stay stable once shipped. Regenerate with
        /// ARCHITECTE_DUMP_GOLDEN_11=&lt;file&gt; only for an intended change before release.</summary>
        [Fact]
        public void BrickAndGlass_AreStable()
        {
            var actual = new List<(string, string)>();
            foreach (var t in new[] { "brick", "brick-brown", "brick-dark", "glass" }) actual.Add(("theme:" + t, ThemeHash(t)));
            var gen = new BuildingGenerator();
            foreach (var s in new[] { "brick", "glass" })
                foreach (ZoneKind z in Enum.GetValues(typeof(ZoneKind)))
                    foreach (var (w, dp, d) in new[] { (3, 4, Density.Medium), (8, 6, Density.High) })
                    {
                        var c = new BuildingConfig { Id = "golden", StyleId = s, Zone = z, Density = d, Width = w, Depth = dp, Seed = (ulong)(w * 31 + (int)z) };
                        actual.Add(($"{s}_{z}_{d}_{w}x{dp}", BuildingHash(gen.Generate(c))));
                    }
            var dump = Environment.GetEnvironmentVariable("ARCHITECTE_DUMP_GOLDEN_11");
            if (!string.IsNullOrEmpty(dump)) { File.WriteAllLines(dump, actual.Select(a => a.Item1 + " " + a.Item2)); return; }
            var exp = new Dictionary<string, string>();
            foreach (var line in Golden11.Split('\n')) { var t = line.Trim(); if (t.Length > 0) exp[t.Split(' ')[0]] = t.Split(' ')[1]; }
            var diffs = actual.Where(a => !exp.TryGetValue(a.Item1, out var h) || h != a.Item2).Select(a => a.Item1).ToList();
            Assert.True(diffs.Count == 0, "changed: " + string.Join(", ", diffs));
        }

        /// <summary>The street-row styles (1.3): themes, designs over zones and two lot shapes, plus street-row lots with
        /// decorated sides (corner buildings). Regenerate with ARCHITECTE_DUMP_GOLDEN_ROWS=&lt;file&gt; after an intended
        /// change.</summary>
        [Fact]
        public void StreetRowStyles_AreStable()
        {
            var actual = new List<(string, string)>();
            foreach (var t in new[] { "haussmann", "altbau", "georgian" }) actual.Add(("theme:" + t, ThemeHash(t)));
            var gen = new BuildingGenerator();
            foreach (var s in new[] { "haussmann", "altbau", "georgian" })
            {
                foreach (ZoneKind z in Enum.GetValues(typeof(ZoneKind)))
                    foreach (var (w, dp, d) in new[] { (3, 4, Density.Medium), (8, 6, Density.High) })
                    {
                        var c = new BuildingConfig { Id = "golden", StyleId = s, Zone = z, Density = d, Width = w, Depth = dp, Seed = (ulong)(w * 31 + (int)z) };
                        actual.Add(($"{s}_{z}_{d}_{w}x{dp}", BuildingHash(gen.Generate(c))));
                    }
                foreach (var sides in new[] { "left", "right", "both" })
                    foreach (var z in new[] { ZoneKind.Residential, ZoneKind.MixedUse })
                    {
                        var c = new BuildingConfig { Id = "golden", StyleId = s, Zone = z, Density = Density.Medium, Width = 3, Depth = 4, Seed = 7, LayoutMode = LayoutMode.Manual };
                        c.Cells = Enumerable.Repeat(CellFunction.Building, 12).ToArray();
                        c.StyleOptions[StyleBase.SidesOptionKey] = sides;
                        actual.Add(($"{s}_{z}_row3x4_sides-{sides}", BuildingHash(gen.Generate(c))));
                    }
            }
            var dump = Environment.GetEnvironmentVariable("ARCHITECTE_DUMP_GOLDEN_ROWS");
            if (!string.IsNullOrEmpty(dump)) { File.WriteAllLines(dump, actual.Select(a => a.Item1 + " " + a.Item2)); return; }
            var exp = new Dictionary<string, string>();
            foreach (var line in GoldenRows.Split('\n')) { var t = line.Trim(); if (t.Length > 0) exp[t.Split(' ')[0]] = t.Split(' ')[1]; }
            var diffs = actual.Where(a => !exp.TryGetValue(a.Item1, out var h) || h != a.Item2).Select(a => a.Item1).ToList();
            Assert.True(diffs.Count == 0, "changed: " + string.Join(", ", diffs));
        }

        private const string GoldenRows = @"
theme:haussmann 2D47946BD9B35DE4
theme:altbau AC5B8E716A4318E9
theme:georgian 50245A93414B2454
haussmann_Residential_Medium_3x4 2F47E84E73372CCB
haussmann_Residential_High_8x6 2AE0091D7DD9CE6C
haussmann_Commercial_Medium_3x4 FA8ABD970C13673E
haussmann_Commercial_High_8x6 257B98034869730D
haussmann_Office_Medium_3x4 0787DC828D17BEE1
haussmann_Office_High_8x6 A365BFFB593AAD03
haussmann_Industrial_Medium_3x4 BC23E8FA2471CACC
haussmann_Industrial_High_8x6 B38A66772B9A34AE
haussmann_MixedUse_Medium_3x4 2105B84044063553
haussmann_MixedUse_High_8x6 F9FE6D94F45B4FF6
haussmann_Residential_row3x4_sides-left 641777F605283FEF
haussmann_MixedUse_row3x4_sides-left 31661DAC8098B36B
haussmann_Residential_row3x4_sides-right E226D79FE3D9D5AE
haussmann_MixedUse_row3x4_sides-right D721514E9544731D
haussmann_Residential_row3x4_sides-both A9C477DF75F99EF4
haussmann_MixedUse_row3x4_sides-both 12E28295167E8A3C
altbau_Residential_Medium_3x4 770ABF73A8637552
altbau_Residential_High_8x6 514FD687568D9EEF
altbau_Commercial_Medium_3x4 EC0D821AA3A014B3
altbau_Commercial_High_8x6 C5901BAD4C81F81C
altbau_Office_Medium_3x4 5CF8C61F7B6D1F92
altbau_Office_High_8x6 52A8EBCEBDE918F5
altbau_Industrial_Medium_3x4 2A15DB8275E03B76
altbau_Industrial_High_8x6 9AEB15687B397FD5
altbau_MixedUse_Medium_3x4 8B4E23C6C4C1F0C2
altbau_MixedUse_High_8x6 F06C2738C4E836C2
altbau_Residential_row3x4_sides-left 0B2FD3B1C170F482
altbau_MixedUse_row3x4_sides-left EAC4B5091AAE24E9
altbau_Residential_row3x4_sides-right 757415C2DA07DD0F
altbau_MixedUse_row3x4_sides-right D7548A22198E3F54
altbau_Residential_row3x4_sides-both 1F4059E3D32CCB6F
altbau_MixedUse_row3x4_sides-both EA9286D194B07F2D
georgian_Residential_Medium_3x4 6E20B66592FDBDA3
georgian_Residential_High_8x6 F36115332FD11248
georgian_Commercial_Medium_3x4 C2D9908698755EEC
georgian_Commercial_High_8x6 78AEFCE6772FB408
georgian_Office_Medium_3x4 A56CAA119BFA6534
georgian_Office_High_8x6 1F30E20694BE7F13
georgian_Industrial_Medium_3x4 0381BCB99FE2F982
georgian_Industrial_High_8x6 228F542E0431C2EB
georgian_MixedUse_Medium_3x4 4C182ACBE670587D
georgian_MixedUse_High_8x6 143F612878A1C0EC
georgian_Residential_row3x4_sides-left BFD66348B37A6C04
georgian_MixedUse_row3x4_sides-left 09E89FD04222749C
georgian_Residential_row3x4_sides-right 39BF7246AF7254EE
georgian_MixedUse_row3x4_sides-right D7A3019706FFAAD4
georgian_Residential_row3x4_sides-both 35E7F7D2072C7218
georgian_MixedUse_row3x4_sides-both 38A149E8410AF772
";

        private const string Golden11 = @"
theme:brick A210FBE082D8B77A
theme:brick-brown B72CBFEF9438EAF6
theme:brick-dark E4AADA69A65E2D14
theme:glass 65DD0BCBDDC206D3
brick_Residential_Medium_3x4 E61801186BA5C5F7
brick_Residential_High_8x6 077E0A118B7526C4
brick_Commercial_Medium_3x4 8E4417F0622777D7
brick_Commercial_High_8x6 B184F6C87916742A
brick_Office_Medium_3x4 63C955520CDD91C1
brick_Office_High_8x6 95F59165065764F0
brick_Industrial_Medium_3x4 1C08CF7D6BA3CFFE
brick_Industrial_High_8x6 2969AF3529AFFBF9
brick_MixedUse_Medium_3x4 9F9B7B4AA288C825
brick_MixedUse_High_8x6 0CE0C8C2E5B01954
glass_Residential_Medium_3x4 6E181A6F1A59C760
glass_Residential_High_8x6 DB015E22DEDC3A72
glass_Commercial_Medium_3x4 A9C5FBE22290F059
glass_Commercial_High_8x6 0A4CD2E552FC01EF
glass_Office_Medium_3x4 F931DBDC7AE04BB4
glass_Office_High_8x6 D07179E539A72E27
glass_Industrial_Medium_3x4 A6A2D61113350E9B
glass_Industrial_High_8x6 8ADBFC6847C2E9DE
glass_MixedUse_Medium_3x4 FD2B70B69F7B1A58
glass_MixedUse_High_8x6 FD379B58CAAFFCBF
";

        private const string Golden = @"
theme:vanilla 9DC4CC4D17A1CBF4
theme:metro-podium C076433C815178A3
theme:metro-terrace 63FE92020F33150B
vanilla_Residential_Low_2x3 CABC9C5A009702E9
vanilla_Residential_Low_6x4 B5419F52AF786F85
vanilla_Residential_Low_16x12 608983C2203B250C
vanilla_Residential_Medium_2x3 F1A54B991E452373
vanilla_Residential_Medium_6x4 2EC1CFD3722395AB
vanilla_Residential_Medium_16x12 C895077C16C5B9A9
vanilla_Residential_High_2x3 7E82A9B67932DF4E
vanilla_Residential_High_6x4 97C6944D24E8BA78
vanilla_Residential_High_16x12 B9CB74CE30F37AE8
vanilla_Commercial_Low_2x3 2BF14C488B463BFB
vanilla_Commercial_Low_6x4 58C212AF3DF806E8
vanilla_Commercial_Low_16x12 53458BA8816D430E
vanilla_Commercial_Medium_2x3 A24BD583D8CB8FA5
vanilla_Commercial_Medium_6x4 03822DB153CAB10D
vanilla_Commercial_Medium_16x12 F8CA9E3FEF8DD8E0
vanilla_Commercial_High_2x3 AAD5448F4828058A
vanilla_Commercial_High_6x4 3E3672004D0DBDA2
vanilla_Commercial_High_16x12 03A253B32D25B87B
vanilla_Office_Low_2x3 9820AA33C7685A55
vanilla_Office_Low_6x4 AF92B62FE0D1EFAC
vanilla_Office_Low_16x12 18757921C957F75C
vanilla_Office_Medium_2x3 02E5564CD7CDF831
vanilla_Office_Medium_6x4 4E3338C054271832
vanilla_Office_Medium_16x12 152F856B4433BE61
vanilla_Office_High_2x3 ADAD993FDDF892EC
vanilla_Office_High_6x4 0203E904469E8D4C
vanilla_Office_High_16x12 08066760B6638D53
vanilla_Industrial_Low_2x3 37FA09725567D086
vanilla_Industrial_Low_6x4 EEC550D7CB92979D
vanilla_Industrial_Low_16x12 497D4B2FF8089ACF
vanilla_Industrial_Medium_2x3 164E89AA6A37A838
vanilla_Industrial_Medium_6x4 7EF75A44959099ED
vanilla_Industrial_Medium_16x12 7D48D17286CCDF7B
vanilla_Industrial_High_2x3 65C40E4F29970FA2
vanilla_Industrial_High_6x4 CD631BF491739941
vanilla_Industrial_High_16x12 1445FD8AF670E910
vanilla_MixedUse_Low_2x3 98C9F1780B4D6F38
vanilla_MixedUse_Low_6x4 FFD4F85B05528905
vanilla_MixedUse_Low_16x12 F4F4CA7EA048D223
vanilla_MixedUse_Medium_2x3 88C4C79E67BCA1FB
vanilla_MixedUse_Medium_6x4 205AF4F07A4A4422
vanilla_MixedUse_Medium_16x12 99D91E37941FD089
vanilla_MixedUse_High_2x3 52A555CB6FDE9C81
vanilla_MixedUse_High_6x4 CB03B5F21B0A6598
vanilla_MixedUse_High_16x12 4F88A4D4E1AE9765
metro-podium_Residential_Low_2x3 A5624FA823432372
metro-podium_Residential_Low_6x4 E95A09EB07F78BD9
metro-podium_Residential_Low_16x12 7B7A2F0DCD9A4DA1
metro-podium_Residential_Medium_2x3 C1CAA217E9E5CA26
metro-podium_Residential_Medium_6x4 53B9B4D8045761A8
metro-podium_Residential_Medium_16x12 139AE6C2C390C4E7
metro-podium_Residential_High_2x3 AE1617A09ACF19E7
metro-podium_Residential_High_6x4 AA9D837689C16531
metro-podium_Residential_High_16x12 12516CAC9345220A
metro-podium_Commercial_Low_2x3 F3618F47F2364E45
metro-podium_Commercial_Low_6x4 A188A46BF3160806
metro-podium_Commercial_Low_16x12 B9317E5967B04B8D
metro-podium_Commercial_Medium_2x3 BAFEFB79E082217E
metro-podium_Commercial_Medium_6x4 3839AC835754C3C9
metro-podium_Commercial_Medium_16x12 9DFF88B670F23018
metro-podium_Commercial_High_2x3 20F0BF13761E52A4
metro-podium_Commercial_High_6x4 B506026BF2EA2C3D
metro-podium_Commercial_High_16x12 04F745912CEED979
metro-podium_Office_Low_2x3 7F11C367A4E177FB
metro-podium_Office_Low_6x4 7D46A642CF3BAB0A
metro-podium_Office_Low_16x12 5BDA64E4E47BEA92
metro-podium_Office_Medium_2x3 970429372CE66F9C
metro-podium_Office_Medium_6x4 B8FD99EEF2A6619E
metro-podium_Office_Medium_16x12 B70E62FC164F038C
metro-podium_Office_High_2x3 2A2B33BC8BDA7E39
metro-podium_Office_High_6x4 1D5D47223E61FB55
metro-podium_Office_High_16x12 9C56447E0F5D6C98
metro-podium_Industrial_Low_2x3 7B9F8558DF7AC246
metro-podium_Industrial_Low_6x4 0B34D48EA4A44831
metro-podium_Industrial_Low_16x12 80D44D4C8D72D435
metro-podium_Industrial_Medium_2x3 6438FCB26DD2FE7C
metro-podium_Industrial_Medium_6x4 29B7E55318094F71
metro-podium_Industrial_Medium_16x12 620EF77DCA96FD7C
metro-podium_Industrial_High_2x3 2C7D99E94C5287D9
metro-podium_Industrial_High_6x4 4BD070287928591E
metro-podium_Industrial_High_16x12 95633FCE72E5F8A3
metro-podium_MixedUse_Low_2x3 4C85D7C61A84C515
metro-podium_MixedUse_Low_6x4 922C4191CB51AFB5
metro-podium_MixedUse_Low_16x12 D44F9C83D37A10FF
metro-podium_MixedUse_Medium_2x3 942D1E50610390A1
metro-podium_MixedUse_Medium_6x4 FB8CD8E7A186661C
metro-podium_MixedUse_Medium_16x12 87C360BDFB3E437C
metro-podium_MixedUse_High_2x3 851004C04A82DD7E
metro-podium_MixedUse_High_6x4 D065D011D1D2EAAD
metro-podium_MixedUse_High_16x12 1ECB155F808B55FE
metro-terrace_Residential_Low_2x3 D0C3636956A8512A
metro-terrace_Residential_Low_6x4 5E99DDDD576F1DD8
metro-terrace_Residential_Low_16x12 BAC997F72E1504DC
metro-terrace_Residential_Medium_2x3 88E260FE2D4A2322
metro-terrace_Residential_Medium_6x4 68A9B117FE63AB64
metro-terrace_Residential_Medium_16x12 315B49270153A5B7
metro-terrace_Residential_High_2x3 E20D5C00FAB34058
metro-terrace_Residential_High_6x4 63064C7875F352DE
metro-terrace_Residential_High_16x12 61438A0E6DBAD6C0
metro-terrace_Commercial_Low_2x3 884C9C89757AF052
metro-terrace_Commercial_Low_6x4 E68A1B3CEF78DB7E
metro-terrace_Commercial_Low_16x12 203899386BAE02AD
metro-terrace_Commercial_Medium_2x3 1B5432D0BB9871B8
metro-terrace_Commercial_Medium_6x4 405FE3B19CDEB2D8
metro-terrace_Commercial_Medium_16x12 A19B24E4EA80615A
metro-terrace_Commercial_High_2x3 64C01D1DAE29BEA4
metro-terrace_Commercial_High_6x4 03F36742B59F8515
metro-terrace_Commercial_High_16x12 2E86C8045B84FA4C
metro-terrace_Office_Low_2x3 AD12607B65FC1BEF
metro-terrace_Office_Low_6x4 31A13713E7EE65BB
metro-terrace_Office_Low_16x12 50CE821E2A11D1F9
metro-terrace_Office_Medium_2x3 E5DA3EA51A1AA5A9
metro-terrace_Office_Medium_6x4 BFD0BC914FAA7DA0
metro-terrace_Office_Medium_16x12 003F24F240412B61
metro-terrace_Office_High_2x3 07D33B3DA91AA3A7
metro-terrace_Office_High_6x4 F732D5B12144B273
metro-terrace_Office_High_16x12 B97E4309EF04D9A9
metro-terrace_Industrial_Low_2x3 5E718AE98F6D6E9C
metro-terrace_Industrial_Low_6x4 B5A386917DF9D44A
metro-terrace_Industrial_Low_16x12 96506A93E1DBFADB
metro-terrace_Industrial_Medium_2x3 DBCA136A6E77FC10
metro-terrace_Industrial_Medium_6x4 4D5DA4B4DFF7C071
metro-terrace_Industrial_Medium_16x12 88CB1CB70A16C46D
metro-terrace_Industrial_High_2x3 F67E49783A1D8567
metro-terrace_Industrial_High_6x4 524F3E98BB168B42
metro-terrace_Industrial_High_16x12 C8F216033FF618AA
metro-terrace_MixedUse_Low_2x3 9B7E79190826D180
metro-terrace_MixedUse_Low_6x4 F5B7C9AB6D167B8E
metro-terrace_MixedUse_Low_16x12 9DFC4170B9D5D99B
metro-terrace_MixedUse_Medium_2x3 8324A515F8A4F263
metro-terrace_MixedUse_Medium_6x4 A406DC9DC2555E86
metro-terrace_MixedUse_Medium_16x12 829245284A2BE18A
metro-terrace_MixedUse_High_2x3 71AE2FB6FE0136FC
metro-terrace_MixedUse_High_6x4 ABEC60A5BBEACE7C
metro-terrace_MixedUse_High_16x12 17AEC7A19DCD55C7
";
    }
}
