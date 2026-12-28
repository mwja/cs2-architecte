using System;
using System.Collections.Generic;
using System.IO;
using Architecte.Core.Config;
using Architecte.Mod.Assets;

namespace Architecte.Mod.Systems.AutoTest
{
    /// <summary>ModsData/Architecte/autotest.json. The whole harness is inert unless this file exists (and
    /// "enabled" isn't false). Quick disable: delete/rename the file, or set "enabled": false.</summary>
    public sealed class AutoTestOptions
    {
        public const string FileName = "autotest.json";

        public static string FilePath => Path.Combine(ArchitecteDatabase.ModsDataPath, FileName);
        public static string OutputFolder => Path.Combine(ArchitecteDatabase.ModsDataPath, "autotest");

        public bool Enabled = true;
        /// <summary>Map display name / asset name / id (case-insensitive); null = first playable vanilla map.</summary>
        public string Map;
        /// <summary>Design ids (BuildingConfig.Id or variant DesignId "{id}_{zoneSlug}"); null/empty = all.</summary>
        public List<string> Designs;
        public List<int> Levels = new List<int> { 1, 3, 5 };
        public bool QuitWhenDone;
        public bool SaveLoadTest;
        /// <summary>Hour 0..24 forced via PlanetarySystem.overrideTime; null = leave the game's clock.</summary>
        public float? TimeOfDay = 12f;
        /// <summary>Extra overview shots at this hour (only when TimeOfDay is set); null = none.</summary>
        public float? NightHour = 22f;
        /// <summary>Rename autotest.json to autotest.json.done as soon as the run starts, so the next boot is normal.</summary>
        public bool RunOnce;
        public bool VanillaComparison = true;
        public bool CloseUps = true;
        /// <summary>Turn the experimental site lanes on for this boot (read at registration, before the run).</summary>
        public bool SiteLanes;
        /// <summary>Minimum frames to wait after each camera move before capturing (meshes stream in async).</summary>
        public int ShotMinFrames = 150;
        public int ShotMaxFrames = 1200;
        public int FirstShotMinFrames = 300;

        /// <summary>True if an enabled autotest.json asks for site lanes.</summary>
        public static bool WantsSiteLanes()
        {
            if (!Exists()) return false;
            var o = Load(out _);
            return o.Enabled && o.SiteLanes;
        }

        public static bool Exists()
        {
            try { return File.Exists(FilePath); }
            catch { return false; }
        }

        public static AutoTestOptions Load(out string error)
        {
            error = null;
            var o = new AutoTestOptions();
            string text;
            try { text = File.ReadAllText(FilePath); }
            catch (Exception e) { error = "read failed: " + e.Message; return o; }
            if (string.IsNullOrWhiteSpace(text)) return o; // empty file = all defaults
            if (!Json.TryParse(text, out var root, out var perr) || root == null || root.Kind != JsonKind.Object)
            {
                error = "parse failed (using defaults): " + (perr ?? "root is not an object");
                return o;
            }
            try
            {
                o.Enabled = Bool(root, "enabled", o.Enabled);
                o.Map = Str(root, "map");
                var d = root["designs"];
                if (d != null && d.Kind == JsonKind.Array)
                {
                    o.Designs = new List<string>();
                    foreach (var it in d.Items) if (it.Kind == JsonKind.String && !string.IsNullOrWhiteSpace(it.AsString)) o.Designs.Add(it.AsString.Trim());
                }
                var l = root["levels"];
                if (l != null && l.Kind == JsonKind.Array)
                {
                    var levels = new List<int>();
                    foreach (var it in l.Items) if (it.Kind == JsonKind.Number && it.TryGetInt64(out var v) && v >= 1 && v <= 5 && !levels.Contains((int)v)) levels.Add((int)v);
                    if (levels.Count > 0) { levels.Sort(); o.Levels = levels; }
                }
                o.QuitWhenDone = Bool(root, "quitWhenDone", o.QuitWhenDone);
                o.SaveLoadTest = Bool(root, "saveLoadTest", o.SaveLoadTest);
                o.TimeOfDay = Num(root, "timeOfDay", o.TimeOfDay);
                o.NightHour = Num(root, "nightHour", o.NightHour);
                if (root["night"] != null && root["night"].Kind == JsonKind.Bool && !root["night"].AsBool) o.NightHour = null;
                o.RunOnce = Bool(root, "runOnce", o.RunOnce);
                o.VanillaComparison = Bool(root, "vanillaComparison", o.VanillaComparison);
                o.CloseUps = Bool(root, "closeUps", o.CloseUps);
                o.SiteLanes = Bool(root, "siteLanes", o.SiteLanes);
                o.ShotMinFrames = Math.Max(10, (int)(Num(root, "shotMinFrames", o.ShotMinFrames) ?? o.ShotMinFrames));
                o.ShotMaxFrames = Math.Max(o.ShotMinFrames, (int)(Num(root, "shotMaxFrames", o.ShotMaxFrames) ?? o.ShotMaxFrames));
                o.FirstShotMinFrames = Math.Max(o.ShotMinFrames, (int)(Num(root, "firstShotMinFrames", o.FirstShotMinFrames) ?? o.FirstShotMinFrames));
            }
            catch (Exception e) { error = "option error (partially applied): " + e.Message; }
            return o;
        }

        public override string ToString() =>
            $"enabled={Enabled} map={(Map ?? "<first vanilla>")} designs={(Designs == null || Designs.Count == 0 ? "<all>" : string.Join(",", Designs))} " +
            $"levels=[{string.Join(",", Levels)}] quitWhenDone={QuitWhenDone} saveLoadTest={SaveLoadTest} timeOfDay={(TimeOfDay?.ToString() ?? "-")} " +
            $"nightHour={(NightHour?.ToString() ?? "-")} runOnce={RunOnce} siteLanes={SiteLanes} vanilla={VanillaComparison} closeUps={CloseUps} shotFrames={ShotMinFrames}..{ShotMaxFrames}";

        private static bool Bool(JsonValue o, string key, bool def)
        {
            var v = o[key];
            return v != null && v.Kind == JsonKind.Bool ? v.AsBool : def;
        }

        private static string Str(JsonValue o, string key)
        {
            var v = o[key];
            return v != null && v.Kind == JsonKind.String && !string.IsNullOrWhiteSpace(v.AsString) ? v.AsString.Trim() : null;
        }

        /// <summary>Missing = default, explicit null = null, number = value.</summary>
        private static float? Num(JsonValue o, string key, float? def)
        {
            var v = o[key];
            if (v == null) return def;
            if (v.Kind == JsonKind.Null) return null;
            return v.Kind == JsonKind.Number ? (float)v.AsDouble : def;
        }
    }
}
