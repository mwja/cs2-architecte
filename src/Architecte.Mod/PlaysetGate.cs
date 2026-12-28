using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Architecte.Core.Config;
using Colossal.PSI.Environment;

namespace Architecte.Mod
{
    /// <summary>Local mods in Mods/ load in EVERY playset, so Architecte gates itself: it only activates when the active
    /// playset (as recorded in .cache/Mods/playset_config.json, which the game and Skyve keep current) is one of the
    /// allowed playsets. Default: "Mod Test". Override by listing playset names, one per line, in
    /// ModsData/Architecte/allowed_playsets.txt (a line "*" allows every playset).
    /// Anything unreadable or unexpected => dormant (the safe default for regular play).</summary>
    public static class PlaysetGate
    {
        public static readonly string[] DefaultAllowed = { "Mod Test" };

        public static bool IsAllowed(out string reason)
        {
            try
            {
                var allowed = LoadAllowed();
                if (allowed.Contains("*")) { reason = "allowed_playsets.txt contains '*'"; return true; }

                var path = Path.Combine(EnvPath.kUserDataPath, ".cache", "Mods", "playset_config.json");
                if (!File.Exists(path)) { reason = "playset_config.json not found at " + path; return false; }
                var root = Json.Parse(File.ReadAllText(path));
                var activeId = root["activePlaysetId"]?.AsString;
                string? activeName = null;
                var playsets = root["playsets"];
                if (playsets != null)
                    foreach (var p in playsets.Items)
                        if (p["id"]?.AsString == activeId) activeName = p["presentation"]?["name"]?.AsString;

                var ok = activeName != null && allowed.Any(a => string.Equals(a, activeName.Trim(), StringComparison.OrdinalIgnoreCase));
                reason = $"active playset '{activeName ?? "(unknown)"}' ({activeId}); allowed: {string.Join(", ", allowed.Select(a => "'" + a + "'"))}";
                return ok;
            }
            catch (Exception e)
            {
                reason = "could not read the active playset: " + e.Message;
                return false;
            }
        }

        private static List<string> LoadAllowed()
        {
            var file = Path.Combine(EnvPath.kUserDataPath, "ModsData", Mod.Id, "allowed_playsets.txt");
            if (!File.Exists(file)) return DefaultAllowed.ToList();
            var names = File.ReadAllLines(file).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("#")).ToList();
            return names.Count > 0 ? names : DefaultAllowed.ToList();
        }
    }
}
