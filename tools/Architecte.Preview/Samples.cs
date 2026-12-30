using System.Collections.Generic;
using Architecte.Core.Config;
using Architecte.Core.Layout;

namespace Architecte.Preview
{
    /// <summary>Representative designs covering every style, zone and density, and the lot sizes from the
    /// brief (6x4, 5x3, ...). Also used by the generator regression tests.</summary>
    public static class Samples
    {
        private static BuildingConfig V(BuildingConfig c)
        {
            c.StyleOptions[Architecte.Core.Styles.StyleBase.MassingOptionKey] = Architecte.Core.Styles.StyleBase.MassingVertical;
            return c;
        }

        public static IEnumerable<(string name, BuildingConfig cfg)> All()
        {
            yield return ("vanilla_res_low_2x3", C("vanilla", ZoneKind.Residential, Density.Low, 2, 3, 7));
            yield return ("vanilla_res_med_5x3", C("vanilla", ZoneKind.Residential, Density.Medium, 5, 3, 11));
            yield return ("vanilla_mixed_med_3x4", C("vanilla", ZoneKind.MixedUse, Density.Medium, 3, 4, 42));
            yield return ("vanilla_res_high_6x6", C("vanilla", ZoneKind.Residential, Density.High, 6, 6, 5));
            yield return ("vanilla_com_low_4x3", C("vanilla", ZoneKind.Commercial, Density.Low, 4, 3, 9));
            yield return ("vanilla_ind_6x4", C("vanilla", ZoneKind.Industrial, Density.Medium, 6, 4, 3));
            yield return ("podium_office_high_6x4", C("metro-podium", ZoneKind.Office, Density.High, 6, 4, 42));
            yield return ("podium_res_high_8x6", C("metro-podium", ZoneKind.Residential, Density.High, 8, 6, 17));
            yield return ("podium_mixed_med_5x3", C("metro-podium", ZoneKind.MixedUse, Density.Medium, 5, 3, 23));
            yield return ("terrace_mixed_med_4x6", C("metro-terrace", ZoneKind.MixedUse, Density.Medium, 4, 6, 42));
            yield return ("terrace_res_high_6x4", C("metro-terrace", ZoneKind.Residential, Density.High, 6, 4, 31));
            yield return ("podium_office_high_6x4_vertical", V(C("metro-podium", ZoneKind.Office, Density.High, 6, 4, 42)));
            yield return ("terrace_res_high_6x4_vertical", V(C("metro-terrace", ZoneKind.Residential, Density.High, 6, 4, 31)));
            // A painted (manual) layout: building U around a courtyard, parking at the back.
            var manual = C("vanilla", ZoneKind.Residential, Density.High, 5, 5, 77);
            manual.LayoutMode = LayoutMode.Manual;
            manual.Cells = Cells(5,
                "BBBBB", // z = 0 (road)
                "BCCCB",
                "BCCCB",
                "BWWWB",
                "PPPPP");
            yield return ("manual_courtyard_5x5", manual);
            // Citystate-style site: road cells (R) from the street, parking (P) beside them (2 bays per cell).
            var lot = C("vanilla", ZoneKind.Commercial, Density.Low, 6, 4, 12);
            lot.Id = "sample_vanilla_Commercial_Low_6x4_parking";
            lot.LayoutMode = LayoutMode.Manual;
            lot.Cells = Cells(6,
                "BBBRPG", // z = 0 (road)
                "BBBRPG",
                "BBBRRR",
                "WWWPPP");
            yield return ("manual_parking_6x4", lot);
        }

        /// <summary>Plopped-size lots beyond the vanilla 8x6 (up to 16x12): every style x zone at 16x12 plus odd sizes.
        /// Preview with <c>--big</c>.</summary>
        public static IEnumerable<(string name, BuildingConfig cfg)> Big()
        {
            yield return ("big_vanilla_res_low_16x12", C("vanilla", ZoneKind.Residential, Density.Low, 16, 12, 7));
            yield return ("big_vanilla_res_med_16x12", C("vanilla", ZoneKind.Residential, Density.Medium, 16, 12, 11));
            yield return ("big_vanilla_res_high_16x12", C("vanilla", ZoneKind.Residential, Density.High, 16, 12, 5));
            yield return ("big_vanilla_com_med_16x12", C("vanilla", ZoneKind.Commercial, Density.Medium, 16, 12, 9));
            yield return ("big_vanilla_ind_16x12", C("vanilla", ZoneKind.Industrial, Density.Medium, 16, 12, 3));
            yield return ("big_podium_office_high_16x12", C("metro-podium", ZoneKind.Office, Density.High, 16, 12, 42));
            yield return ("big_podium_res_high_16x12", C("metro-podium", ZoneKind.Residential, Density.High, 16, 12, 17));
            yield return ("big_podium_mixed_med_13x7", C("metro-podium", ZoneKind.MixedUse, Density.Medium, 13, 7, 23));
            yield return ("big_terrace_mixed_med_16x12", C("metro-terrace", ZoneKind.MixedUse, Density.Medium, 16, 12, 42));
            yield return ("big_terrace_res_high_16x12", C("metro-terrace", ZoneKind.Residential, Density.High, 16, 12, 31));
            yield return ("big_vanilla_office_high_12x10", C("vanilla", ZoneKind.Office, Density.High, 12, 10, 8));
            yield return ("big_vanilla_com_high_16x1", C("vanilla", ZoneKind.Commercial, Density.High, 16, 1, 4));
            yield return ("big_vanilla_res_med_1x12", C("vanilla", ZoneKind.Residential, Density.Medium, 1, 12, 4));
            yield return ("big_vanilla_mixed_med_16x12", C("vanilla", ZoneKind.MixedUse, Density.Medium, 16, 12, 21));
        }

        private static BuildingConfig T(BuildingConfig c, string tone) { c.StyleOptions[Architecte.Core.Styles.BrickStyle.ToneOptionKey] = tone; c.Id += "_" + tone; return c; }

        private static BuildingConfig M(BuildingConfig c, params string[] rows) { c.LayoutMode = LayoutMode.Manual; c.Cells = Cells(c.Width, rows); return c; }

        private static readonly string[] Courtyard16x12 =
        {
            "BBBBBBBBBBBBBBBB", "BBBBBBBBBBBBBBBB", "BBBBBBBBBBBBBBBB", "BBBCCCCCCCCCCBBB", "BBBCCCCCCCCCCBBB", "BBBCCCCCCCCCCBBB",
            "BBBCCCCCCCCCCBBB", "BBBCCCCCCCCCCBBB", "BBBCCCCCCCCCCBBB", "BBBBBBBBBBBBBBBB", "BBBBBBBBBBBBBBBB", "BBBBBBBBBBBBBBBB",
        };

        /// <summary>The brick and glass looks (--themes): a small lot, a 16x12 courtyard block and a tall / podium design each.</summary>
        public static IEnumerable<(string name, BuildingConfig cfg)> Themes()
        {
            yield return ("brick_small_mixed_med_3x4", T(C("brick", ZoneKind.MixedUse, Density.Medium, 3, 4, 42), "red"));
            yield return ("brick_small_com_low_2x3", T(C("brick", ZoneKind.Commercial, Density.Low, 2, 3, 9), "brown"));
            yield return ("brick_court_mixed_med_16x12", M(T(C("brick", ZoneKind.MixedUse, Density.Medium, 16, 12, 21), "red"), Courtyard16x12));
            yield return ("brick_tall_mixed_high_8x6", T(C("brick", ZoneKind.MixedUse, Density.High, 8, 6, 17), "dark"));
            yield return ("brick_office_med_4x4", T(C("brick", ZoneKind.Office, Density.Medium, 4, 4, 5), "brown"));
            yield return ("brick_ind_6x4", T(C("brick", ZoneKind.Industrial, Density.Medium, 6, 4, 3), "red"));
            yield return ("glass_small_res_med_3x4", C("glass", ZoneKind.Residential, Density.Medium, 3, 4, 42));
            yield return ("glass_small_com_low_3x3", C("glass", ZoneKind.Commercial, Density.Low, 3, 3, 9));
            yield return ("glass_court_mixed_med_16x12", M(C("glass", ZoneKind.MixedUse, Density.Medium, 16, 12, 21), Courtyard16x12));
            yield return ("glass_tower_office_high_6x4", C("glass", ZoneKind.Office, Density.High, 6, 4, 42));
            yield return ("glass_tower_res_high_8x6", C("glass", ZoneKind.Residential, Density.High, 8, 6, 17));
            yield return ("glass_tower_mixed_high_8x6_vertical", V(C("glass", ZoneKind.MixedUse, Density.High, 8, 6, 23)));
        }

        /// <summary>Styles study (--styles): Haussmann, Altbau and Swiss designs on small street lots, a corner and a courtyard block.</summary>
        public static IEnumerable<(string name, BuildingConfig cfg)> Styles()
        {
            foreach (var st in new[] { "haussmann", "altbau", "georgian" })
            {
                yield return ($"{st}_small_mixed_med_3x4", C(st, ZoneKind.MixedUse, Density.Medium, 3, 4, 42));
                yield return ($"{st}_tall_mixed_high_4x4", C(st, ZoneKind.MixedUse, Density.High, 4, 4, 17));
                yield return ($"{st}_res_high_3x5", C(st, ZoneKind.Residential, Density.High, 3, 5, 9));
                yield return ($"{st}_office_high_6x4", C(st, ZoneKind.Office, Density.High, 6, 4, 5));
                yield return ($"{st}_court_mixed_high_16x12", M(C(st, ZoneKind.MixedUse, Density.High, 16, 12, 21), Courtyard16x12));
            }
            yield return ("swiss_res_med_5x3", C("swiss", ZoneKind.Residential, Density.Medium, 5, 3, 13));
            yield return ("swiss_res_low_3x3", C("swiss", ZoneKind.Residential, Density.Low, 3, 3, 12));
            yield return ("swiss_mixed_med_4x4", C("swiss", ZoneKind.MixedUse, Density.Medium, 4, 4, 77));
            yield return ("swiss_L_res_med_5x5", M(C("swiss", ZoneKind.Residential, Density.Medium, 5, 5, 14), "BBBBB", "BBBBB", "BBGGG", "BBGGG", "BBGGG"));
            yield return ("swiss_court_res_high_10x8", M(C("swiss", ZoneKind.Residential, Density.High, 10, 8, 17),
                "BBBBBBBBBB", "BBBBBBBBBB", "BBCCCCCCBB", "BBCCCCCCBB", "BBCCCCCCBB", "BBCCCCCCBB", "BBBBBBBBBB", "BBBBBBBBBB"));
        }

        private static BuildingConfig C(string style, ZoneKind zone, Density density, int w, int d, ulong seed) => new BuildingConfig
        {
            Id = $"sample_{style}_{zone}_{density}_{w}x{d}".Replace("-", "_"),
            Name = "Sample",
            StyleId = style, Zone = zone, Density = density, Width = w, Depth = d, Seed = seed,
        };

        /// <summary>Rows listed front (z = 0) first; B building, W walkway, P parking, C courtyard, G garden, Z plaza, R road, . empty.</summary>
        private static CellFunction[] Cells(int width, params string[] rows)
        {
            var cells = new CellFunction[width * rows.Length];
            for (var z = 0; z < rows.Length; z++)
                for (var x = 0; x < width; x++)
                    cells[z * width + x] = rows[z][x] switch
                    {
                        'B' => CellFunction.Building, 'W' => CellFunction.Walkway, 'P' => CellFunction.Parking,
                        'C' => CellFunction.Courtyard, 'G' => CellFunction.Garden, 'Z' => CellFunction.Plaza,
                        'R' => CellFunction.Road,
                        _ => CellFunction.Empty,
                    };
            return cells;
        }
    }
}
