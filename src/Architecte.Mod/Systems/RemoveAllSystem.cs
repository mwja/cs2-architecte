using System;
using System.Linq;
using Architecte.Core.Placement;
using Architecte.Mod.Library;
using Architecte.Mod.Prefabs;
using Architecte.Mod.Systems.Placement;
using Architecte.Mod.Systems.Plots;
using Colossal.Serialization.Entities;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Prefabs;
using Game.SceneFlow;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;

namespace Architecte.Mod.Systems
{
    /// <summary>Options > Architecte > "Remove all Architecte buildings from this city" (clean uninstall).
    ///
    /// Deletes, in the loaded city, every building on an Architecte prefab (growable levels and city services), every
    /// placeholder of a library design's variant that isn't registered this session, and every plot. Deletion is the
    /// game's own: the entity gets <see cref="Deleted"/>, exactly like vanilla CondemnedBuildingSystem (and our rebuild
    /// path), so the usual systems take the sub-objects, sub-nets and lanes with it and the renters move out. Plot
    /// drafts go with their plots (<see cref="PlotSystem"/> drops a deleted plot's draft). Designs that grow naturally
    /// stop growing for the rest of the session (<see cref="SpawnPolicy.GrowthPaused"/>), so the cleared zones fill
    /// with vanilla buildings before the player saves and removes the mod.</summary>
    public partial class RemoveAllSystem : GameSystemBase
    {
        private static bool s_Requested;
        private PrefabSystem m_PrefabSystem;
        private EntityQuery m_Buildings, m_Plots;

        /// <summary>Result of the last removal, for the options page ("" before any).</summary>
        public static string LastResult { get; private set; } = "";
        /// <summary>Totals of the last removal (harness).</summary>
        public static int LastBuildings { get; private set; }
        public static int LastPlots { get; private set; }
        /// <summary>Increments after each removal ran (harness).</summary>
        public static int RunCount { get; private set; }

        /// <summary>A city is loaded and running (the options button is disabled otherwise).</summary>
        public static bool CityLoaded => GameManager.instance != null && GameManager.instance.gameMode == GameMode.Game && !GameManager.instance.isGameLoading;

        /// <summary>Queue a removal for the next frame (ignored outside a loaded city).</summary>
        public static void Request()
        {
            if (!CityLoaded) { Mod.Log.Info("[Architecte] Remove all: ignored, no city is loaded"); return; }
            s_Requested = true;
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Buildings = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Game.Common.Owner>() },
            });
            m_Plots = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<ArchitectePlot>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            s_Requested = false;
            LastResult = "";
            if (SpawnPolicy.GrowthPaused) { SpawnPolicy.GrowthPaused = false; SpawnPolicy.MarkDirty(); }
        }

        protected override void OnUpdate()
        {
            if (!s_Requested) return;
            s_Requested = false;
            if (!CityLoaded) return;
            try { Run(); }
            catch (Exception ex) { Mod.Log.Error($"[Architecte] Remove all failed: {ex}"); LastResult = "Failed, see Logs/Architecte.log."; }
        }

        private void Run()
        {
            PrefabRegistry.EnsureEntityMap(m_PrefabSystem);
            var ids = DesignLibrary.Instance?.StoredConfigs.Select(c => c.Id).ToList() ?? new System.Collections.Generic.List<string>();
            int growables = 0, services = 0, placeholders = 0, plots = 0;
            PlotSystem.StopEditing();
            using (var entities = m_Buildings.ToEntityArray(Allocator.Temp))
            using (var refs = m_Buildings.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            {
                for (var i = 0; i < entities.Length; i++)
                {
                    var prefab = refs[i].m_Prefab;
                    if (PrefabRegistry.TryGetByEntity(prefab, out var d, out _))
                    {
                        if (d.IsService) services++; else growables++;
                    }
                    else if (IsOurPlaceholder(prefab, ids)) placeholders++;
                    else continue;
                    EntityManager.AddComponent<Deleted>(entities[i]);
                }
            }
            using (var entities = m_Plots.ToEntityArray(Allocator.Temp))
                foreach (var e in entities)
                {
                    // A plot is an object; its building-to-be is a draft that PlotSystem drops with it.
                    EntityManager.AddComponent<Deleted>(e);
                    plots++;
                }
            SpawnPolicy.GrowthPaused = true;
            SpawnPolicy.MarkDirty();
            ArchitecteSpawnGateSystem.MarkDirty();
            var buildings = growables + services + placeholders;
            LastBuildings = buildings;
            LastPlots = plots;
            RunCount++;
            LastResult = buildings + plots == 0
                ? $"Nothing to remove: this city has no Architecte buildings or plots ({DateTime.Now:HH:mm})."
                : $"Removed {buildings} building(s) and {plots} plot(s) at {DateTime.Now:HH:mm}. Save the city before removing the mod.";
            Mod.Log.Info($"[Architecte] Remove all: deleted {buildings} building(s) ({growables} growable, {services} service, {placeholders} unregistered-variant placeholder) and {plots} plot(s); designs that grow naturally are paused until the next city loads");
        }

        /// <summary>A missing-prefab placeholder ("Unknown prefab ID") named like one of our level prefabs.</summary>
        private bool IsOurPlaceholder(Entity prefab, System.Collections.Generic.List<string> ids)
        {
            if (!EntityManager.HasComponent<PrefabData>(prefab) || EntityManager.GetComponentData<PrefabData>(prefab).m_Index >= 0) return false;
            string name;
            try { name = m_PrefabSystem.GetObsoleteID(prefab).GetName(); }
            catch { return false; }
            if (string.IsNullOrEmpty(name)) return false;
            if (name.StartsWith(PlotPrefabFactory.Prefix, StringComparison.Ordinal)) return true;
            return DesignMigration.TryParseLevelPrefabName(name, ids, out _, out _, out _);
        }
    }
}
