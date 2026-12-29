using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Architecte.Mod.Prefabs;
using Game.Prefabs;
using Game.UI;
using HarmonyLib;
using Unity.Entities;

namespace Architecte.Mod.Patches
{
    /// <summary>Street addresses ("12 Elm Street", "Brand, 12 Elm Street") for Architecte's zoned buildings.
    ///
    /// Every Architecte zoned level prefab carries the plopped-growable tag <see cref="PlaceableZonedBuildingData"/>
    /// (<see cref="ArchitecteProtectedGrowable"/>). <see cref="NameSystem"/> checks that tag in two places and, for
    /// tagged prefabs, names the building after its prefab instead of its address:
    /// - <c>GetName(Entity, bool)</c>: skips <c>GetSpawnableBuildingName</c> (inspector title, hover tooltip, the
    ///   "home"/"workplace" links of citizens and companies all go through it);
    /// - <c>GetId(Entity, bool)</c>: uses the prefab's title instead of the zone's (rename-box default, the fallback
    ///   name of a building without a road).
    ///
    /// The transpiler replaces exactly that one <c>EntityManager.HasComponent&lt;PlaceableZonedBuildingData&gt;</c>
    /// call in each method with <see cref="HasTagUnlessArchitecte"/>, which answers "not tagged" for our zoned prefabs
    /// and asks the EntityManager as before for everything else. So our buildings take vanilla's own code path for an
    /// ordinary growable (custom name first, then the address, the brand for companies), and vanilla signature
    /// buildings keep their names. Nothing else about the tag changes (protection, levelling UI).
    ///
    /// Fail safe: a method that isn't found, or doesn't contain exactly one such call (a game update), is left
    /// unpatched with a warning. <see cref="Remove"/> unpatches on mod dispose.</summary>
    public static class AddressNamePatch
    {
        public const string HarmonyId = "Architecte";

        private static Harmony s_Harmony;
        private static PrefabSystem s_PrefabSystem;
        private static MethodInfo s_HasTag;
        private static bool s_LoggedLookupError;

        /// <summary>Names of the NameSystem methods actually patched ("GetName", "GetId"); empty when none.</summary>
        public static readonly List<string> Patched = new List<string>();

        public static void Apply(World world)
        {
            if (s_Harmony != null) return;
            try
            {
                s_PrefabSystem = world.GetOrCreateSystemManaged<PrefabSystem>();
                var targets = new[]
                {
                    AccessTools.Method(typeof(NameSystem), "GetName", new[] { typeof(Entity), typeof(bool) }),
                    AccessTools.Method(typeof(NameSystem), "GetId", new[] { typeof(Entity), typeof(bool) }),
                };
                var harmony = new Harmony(HarmonyId);
                foreach (var target in targets)
                {
                    if (target == null) { Mod.Log.Warn("[Architecte] Harmony: NameSystem.GetName/GetId(Entity, bool) not found (game update?); buildings keep their design names"); continue; }
                    var calls = PatchProcessor.ReadMethodBody(target).Count(op => IsHasTagCall(op.Value));
                    if (calls != 1)
                    {
                        Mod.Log.Warn($"[Architecte] Harmony: NameSystem.{target.Name} has {calls} PlaceableZonedBuildingData checks (expected 1; game update?); not patched");
                        continue;
                    }
                    harmony.Patch(target, transpiler: new HarmonyMethod(typeof(AddressNamePatch), nameof(Transpiler)));
                    Patched.Add(target.Name);
                }
                s_Harmony = harmony;
                Mod.Log.Info(Patched.Count > 0
                    ? $"[Architecte] Harmony {typeof(Harmony).Assembly.GetName().Version}: patched NameSystem.{string.Join(", NameSystem.", Patched)} (street addresses for Architecte buildings)"
                    : "[Architecte] Harmony: nothing patched; Architecte buildings keep their design names");
            }
            catch (Exception e)
            {
                Mod.Log.Warn(e, "[Architecte] Harmony: patching NameSystem failed; Architecte buildings keep their design names");
                Remove();
            }
        }

        public static void Remove()
        {
            try { s_Harmony?.UnpatchAll(HarmonyId); }
            catch (Exception e) { Mod.Log.Warn(e, "[Architecte] Harmony: unpatching failed"); }
            s_Harmony = null;
            s_PrefabSystem = null;
            Patched.Clear();
        }

        private static bool IsHasTagCall(object operand)
        {
            if (!(operand is MethodInfo m) || m.Name != "HasComponent" || m.DeclaringType != typeof(EntityManager) || !m.IsGenericMethod) return false;
            var args = m.GetGenericArguments();
            var pars = m.GetParameters();
            return args.Length == 1 && args[0] == typeof(PlaceableZonedBuildingData) && pars.Length == 1 && pars[0].ParameterType == typeof(Entity) && m.ReturnType == typeof(bool);
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var list = instructions.ToList();
            var hits = list.Where(i => (i.opcode == OpCodes.Call || i.opcode == OpCodes.Callvirt) && IsHasTagCall(i.operand)).ToList();
            if (hits.Count != 1)
            {
                Mod.Log.Warn($"[Architecte] Harmony: {original?.Name}: {hits.Count} tag checks at patch time; left unchanged");
                return list;
            }
            // Same stack shape: the instance call gets (ref EntityManager, Entity); a static call with those parameters
            // consumes the same two values. Labels and exception blocks stay on the instruction.
            s_HasTag ??= AccessTools.Method(typeof(AddressNamePatch), nameof(HasTagUnlessArchitecte));
            hits[0].opcode = OpCodes.Call;
            hits[0].operand = s_HasTag;
            return list;
        }

        /// <summary>Replacement for <c>EntityManager.HasComponent&lt;PlaceableZonedBuildingData&gt;(prefab)</c> in the
        /// patched methods: false for Architecte's zoned prefabs, the real answer otherwise.</summary>
        public static bool HasTagUnlessArchitecte(ref EntityManager entityManager, Entity prefab)
        {
            if (!entityManager.HasComponent<PlaceableZonedBuildingData>(prefab)) return false;
            return !IsArchitecteZoned(prefab);
        }

        /// <summary>One of our zoned level prefabs (main thread: NameSystem is a managed UI system).</summary>
        public static bool IsArchitecteZoned(Entity prefab)
        {
            try
            {
                var ps = s_PrefabSystem;
                if (ps == null) return false;
                PrefabRegistry.EnsureEntityMap(ps);
                return PrefabRegistry.TryGetByEntity(prefab, out var design, out _) && !design.IsService;
            }
            catch (Exception e)
            {
                if (!s_LoggedLookupError) { s_LoggedLookupError = true; Mod.Log.Warn(e, "[Architecte] Harmony: prefab lookup failed in NameSystem; using vanilla names"); }
                return false;
            }
        }
    }
}
