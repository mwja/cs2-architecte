using System;
using System.Collections.Generic;
using Architecte.Core.Placement;
using Architecte.Mod.Library;
using Architecte.Mod.Prefabs;
using RemoveAllSystem = Architecte.Mod.Systems.RemoveAllSystem;

namespace Architecte.Mod.Systems.Placement
{
    /// <summary>Main-thread cache: which library designs may also grow naturally (StyleOptions growth=natural,
    /// <see cref="GrowthPolicy"/>). Everything else is place-only. Rebuilt from the library whenever it changes
    /// (<see cref="Version"/> bumps so systems can react).</summary>
    public static class SpawnPolicy
    {
        private static readonly Dictionary<string, bool> s_Natural = new Dictionary<string, bool>(StringComparer.Ordinal);
        private static DesignLibrary s_Subscribed;
        private static bool s_Dirty = true;

        /// <summary>Increments every time the cache is rebuilt.</summary>
        public static int Version { get; private set; }

        /// <summary>Call once per frame (cheap when nothing changed).</summary>
        public static void Refresh()
        {
            var lib = DesignLibrary.Instance;
            if (!ReferenceEquals(lib, s_Subscribed))
            {
                if (s_Subscribed != null) s_Subscribed.Changed -= MarkDirty;
                s_Subscribed = lib;
                if (lib != null) lib.Changed += MarkDirty;
                s_Dirty = true;
            }
            if (!s_Dirty) return;
            s_Dirty = false;
            s_Natural.Clear();
            if (lib != null)
                foreach (var cfg in lib.StoredConfigs)
                    s_Natural[cfg.Id] = GrowthPolicy.IsNatural(cfg);
            Version++;
        }

        public static void MarkDirty() => s_Dirty = true;

        /// <summary>Set by "Remove all Architecte buildings" (<see cref="RemoveAllSystem"/>) until the next city loads:
        /// every design is place-only, so the cleared zones fill with vanilla buildings.</summary>
        public static bool GrowthPaused { get; set; }

        /// <summary>The phase-1 test design (no ConfigId) keeps the old behaviour (natural). A config that is no
        /// longer in the library (deleted this session) is place-only, and so is a retired zone variant (the design
        /// was saved with another zone).</summary>
        public static bool IsNatural(RegisteredDesign d) => !GrowthPaused && (d == null || (!d.Retired && IsNatural(d.ConfigId)));

        public static bool IsNatural(string configId)
            => !GrowthPaused && (configId == null || (s_Natural.TryGetValue(configId, out var natural) && natural));
    }
}
