using System;
using System.Collections.Generic;
using System.Globalization;
using Architecte.Core.Config;

namespace Architecte.Core.Placement
{
    /// <summary>Pure rules for keeping placed copies of a design valid when the design's zone (or density) changes.
    ///
    /// A design's growable prefabs are named "{configId}_{zoneSlug}_L{level}", one set per matching game zone. When
    /// the player saves the design with another zone, the new zone's prefabs get new names; the old ones are no
    /// longer generated after a restart, and a save referencing them loads the building as a grey placeholder
    /// ("Unknown prefab ID"). The mod therefore rebuilds every placed copy that is on a retired variant (this
    /// session) or on a missing prefab of a known design (after a load) as a construction site of the current
    /// variant, at the same spot (front edge kept when the lot depth differs).</summary>
    /// <summary>What happens to a placed building of a design's zone variant (see <see cref="DesignMigration.Fate"/>).</summary>
    public enum VariantFate
    {
        /// <summary>Its variant is live (or a reload binds it): nothing to do.</summary>
        Keep,
        /// <summary>A valid variant that isn't registered this session: register it, record it in the variant index and
        /// ask for a reload, which binds the building with its level and residents.</summary>
        Register,
        /// <summary>The design's zone kind or density group changed (the variant is retired): rebuild the copy as a
        /// construction site of the current variant. Residents and companies move out.</summary>
        Rebuild,
        /// <summary>Can't tell: the variant's zone doesn't exist in this session (a region pack, DLC or mod zone that
        /// isn't loaded). The placeholder is left as it is; it binds again once the zone is back.</summary>
        LeaveAlone,
    }

    public static class DesignMigration
    {
        /// <summary>The migration decision for a placed building whose prefab is a zone variant of a library design.
        /// <paramref name="registered"/>: a variant of that name is registered this session; <paramref name="retired"/>:
        /// it was retired this session (a library Save changed the design's zone). <paramref name="zoneMatches"/>: the
        /// variant's zone accepts the design's current kind and density (<see cref="VariantGroup"/>), null when that
        /// zone doesn't exist in this session. <paramref name="newDesignFromSave"/>: the design was added from this save
        /// (its registration is still to come or just happened).
        /// Rebuild ONLY when the zone is known and no longer matches: a missing pack zone, an unregistered but valid
        /// variant or a variant dropped by the one-variant rule must never cost the building its level and residents.</summary>
        public static VariantFate Fate(bool registered, bool retired, bool? zoneMatches, bool newDesignFromSave)
        {
            if (registered) return retired && zoneMatches == false ? VariantFate.Rebuild : VariantFate.Keep;
            if (newDesignFromSave) return VariantFate.Register;
            if (zoneMatches == null) return VariantFate.LeaveAlone;
            return zoneMatches.Value ? VariantFate.Register : VariantFate.Rebuild;
        }

        /// <summary>Key of the set of game zones a growable design is registered for. Two zone/density pairs with
        /// the same key produce the same prefab names, so changing between them keeps placed copies as they are.
        /// Mirrors the mod's ZoneCatalog.Matches: residential matches the exact density; commercial and office
        /// split Low vs Medium/High; industrial and mixed use match every zone of their kind.</summary>
        public static string VariantGroup(ZoneKind kind, Density density)
        {
            switch (kind)
            {
                case ZoneKind.Residential:
                    return "Residential/" + density;
                case ZoneKind.Commercial:
                case ZoneKind.Office:
                    return kind + "/" + (density == Density.Low ? "Low" : "High");
                default:
                    return kind.ToString();
            }
        }

        /// <summary>True when saving a design changed from (fromKind, fromDensity) to (toKind, toDensity) registers
        /// it for other game zones, i.e. its placed copies must be rebuilt.</summary>
        public static bool ChangesVariants(ZoneKind fromKind, Density fromDensity, ZoneKind toKind, Density toDensity)
            => !string.Equals(VariantGroup(fromKind, fromDensity), VariantGroup(toKind, toDensity), StringComparison.Ordinal);

        /// <summary>Splits a growable prefab name "{configId}_{zoneSlug}_L{n}" into the config id (the longest
        /// of <paramref name="configIds"/> that prefixes the name followed by '_'), the variant id
        /// ("{configId}_{zoneSlug}") and the level (1..5). False for service prefabs ("{id}_Service"), plots and
        /// anything else.</summary>
        public static bool TryParseLevelPrefabName(string? name, IEnumerable<string>? configIds, out string configId, out string variantId, out int level)
        {
            configId = "";
            variantId = "";
            level = 0;
            if (string.IsNullOrEmpty(name) || configIds == null) return false;
            var cut = name!.LastIndexOf("_L", StringComparison.Ordinal);
            if (cut <= 0 || cut + 2 >= name.Length) return false;
            if (!int.TryParse(name.Substring(cut + 2), NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n < 1 || n > 5) return false;
            var variant = name.Substring(0, cut);
            string? best = null;
            foreach (var id in configIds)
            {
                if (string.IsNullOrEmpty(id) || variant.Length <= id.Length + 1) continue; // needs "{id}_{something}"
                if (!variant.StartsWith(id, StringComparison.Ordinal) || variant[id.Length] != '_') continue;
                if (best == null || id.Length > best.Length) best = id;
            }
            if (best == null) return false;
            configId = best;
            variantId = variant;
            level = n;
            return true;
        }

        /// <summary>Local Z offset (metres, along the building's forward axis) that keeps the lot's front edge (the
        /// road side) in place when a building of depth <paramref name="oldDepth"/> cells is replaced by one of
        /// <paramref name="newDepth"/> cells at the same transform. Positive moves the new centre forward. The game
        /// puts the front at local +Z depth*4 (BuildingUtils.CalculateFrontPosition), so the centre moves by
        /// (old - new) * 4.</summary>
        public static float FrontKeepingOffset(int oldDepth, int newDepth)
            => oldDepth <= 0 || newDepth <= 0 ? 0f : (oldDepth - newDepth) * 4f;

        /// <summary>Lot size to rebuild a copy with: the design's current size when one of its live variants has
        /// it, else the first live variant's size (a lot-size change that waits for a restart keeps the old prefabs).
        /// Null when the design has no live variants.</summary>
        public static (int width, int depth)? RebuildLot(int designWidth, int designDepth, IReadOnlyList<(int width, int depth)>? liveVariantLots)
        {
            if (liveVariantLots == null || liveVariantLots.Count == 0) return null;
            foreach (var l in liveVariantLots)
                if (l.width == designWidth && l.depth == designDepth) return l;
            return liveVariantLots[0];
        }
    }
}
