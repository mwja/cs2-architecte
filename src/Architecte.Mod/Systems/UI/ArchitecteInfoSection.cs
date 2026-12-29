using System.Collections.Generic;
using Architecte.Core.Placement;
using Architecte.Mod.Prefabs;
using Architecte.Mod.Services;
using Colossal.Entities;
using Colossal.UI.Binding;
using Game.Buildings;
using Game.Citizens;
using Game.City;
using Game.Companies;
using Game.Objects;
using Game.Prefabs;
using Game.UI.InGame;
using Game.Zones;
using Unity.Entities;
using UnityEngine.Scripting;

namespace Architecte.Mod.Systems.UI
{
    /// <summary>"Architecte" section of the game's selected-info panel (the inspector): shown when the selected
    /// building's prefab is one of ours. Writes the design's id, name and size / zone / density; the TS component
    /// (UI/src/components/InfoSection.tsx, registered under this type's full name) shows them with an
    /// "Edit design" button that calls the "EditDesignFromInfo" trigger of <see cref="ArchitecteUISystem"/>.
    /// Not in the update loop: <see cref="SelectedInfoUISystem"/> updates its sections itself (PerformUpdate).
    /// Create it once with <c>World.GetOrCreateSystemManaged&lt;ArchitecteInfoSection&gt;()</c>.
    ///
    /// Protected designs (every zoned design: prefab tag PlaceableZonedBuildingData, docs/PLATTER_PLAN.md P1):
    /// vanilla's LevelSection hides itself for tagged prefabs, so this section also writes "levelling", the same
    /// values LevelSection.OnUpdate/OnProcess compute (zone, level, max level = the design's top level, under
    /// construction, progress = condition / BuildingUtils.GetLevelingCost with the city modifiers), plus condition,
    /// costs, upkeep, rent per renter, residents/workers and free properties (read by the AutoTest). The TS side
    /// renders only the level bar (the vanilla LevelSection component) and one "Custom building · Architecte" line
    /// with a compact Edit button, so the panel looks like vanilla's for a growable.</summary>
    public partial class ArchitecteInfoSection : InfoSectionBase
    {
        protected override string group => nameof(ArchitecteInfoSection);

        // Our buildings can be selected while (re)building (first construction, level-up).
        protected override bool displayForUnderConstruction => true;

        /// <summary>BuildingConfig.Id of the selected building's design ("" when not ours).</summary>
        public string ConfigId { get; private set; } = "";
        public string DesignName { get; private set; } = "";
        public int Level { get; private set; }
        public bool InLibrary { get; private set; }
        private int _width, _depth, _lotWidth, _lotDepth, _zone, _density;
        private string _service = "", _template = "";
        private EntityQuery m_CityQuery;

        /// <summary>What vanilla's LevelSection would show, for protected (tagged) buildings: vanilla hides its
        /// own section for prefabs with PlaceableZonedBuildingData (LevelSection.Visible). Null otherwise.</summary>
        public LevellingInfo Levelling { get; private set; }

        public sealed class LevellingInfo
        {
            /// <summary>Zone prefab name (the vanilla component localises it as Assets.NAME[zone]).</summary>
            public string Zone = "";
            public int Level, MaxLevel;
            public bool IsUnderConstruction;
            /// <summary>Percent: condition / leveling cost (or construction progress).</summary>
            public float Progress;
            /// <summary>LevelSection's tooltip keys (Residential / Commercial / Office / Industrial / UnderConstruction).</summary>
            public readonly List<string> TooltipKeys = new List<string>();
            public int Condition, LevelingCost, AbandonCost;
            public LevelTrend Trend;
            public int Upkeep;
            public int Renters, Properties, FreeProperties;
            /// <summary>Average PropertyRenter.m_Rent per renter (0 without renters).</summary>
            public int RentPerRenter;
            public int Households, Residents, Workers, MaxWorkers;

            public override string ToString() =>
                $"zone={Zone} L{Level}/{MaxLevel} uc={IsUnderConstruction} progress={Progress:0.#}% condition={Condition}/{LevelingCost} abandonAt=-{AbandonCost} trend={Trend} " +
                $"upkeep={Upkeep} rent/renter={RentPerRenter} renters={Renters}/{Properties} free={FreeProperties} households={Households} residents={Residents} workers={Workers}/{MaxWorkers}";
        }

        [Preserve]
        protected override void OnCreate()
        {
            base.OnCreate();
            m_CityQuery = GetEntityQuery(ComponentType.ReadOnly<CityModifier>());
            if (!InsertAfterLevelSection()) m_InfoUISystem.AddMiddleSection(this);
        }

        /// <summary>Place the section where vanilla's level section sits (right after it in the middle list), so our
        /// level bar appears where players expect it. Reflection on a private list; falls back to the end of the
        /// list (AddMiddleSection) if the game changes.</summary>
        private bool InsertAfterLevelSection()
        {
            try
            {
                var f = typeof(SelectedInfoUISystem).GetField("m_MiddleSections", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                if (!(f?.GetValue(m_InfoUISystem) is List<ISectionSource> list)) return false;
                var i = list.FindIndex(x => x is LevelSection);
                if (i < 0) return false;
                list.Insert(i + 1, this);
                return true;
            }
            catch (System.Exception e)
            {
                Mod.Log.Warn($"[Architecte] info section: could not place it after the level section ({e.Message}); appended instead");
                return false;
            }
        }

        protected override void Reset()
        {
            ConfigId = "";
            DesignName = "";
            Level = 0;
            InLibrary = false;
            _width = _depth = _lotWidth = _lotDepth = _zone = _density = 0;
            _service = _template = "";
            Levelling = null;
        }

        [Preserve]
        protected override void OnUpdate()
        {
            visible = false;
            var prefab = selectedPrefab;
            if (prefab == Unity.Entities.Entity.Null || !EntityManager.HasComponent<Building>(selectedEntity)) return;
            PrefabRegistry.EnsureEntityMap(m_PrefabSystem);
            if (!PrefabRegistry.TryGetByEntity(prefab, out var design, out var level) || string.IsNullOrEmpty(design.ConfigId)) return;
            visible = true;
            ConfigId = design.ConfigId;
            Level = level;
            _lotWidth = design.LotWidth;
            _lotDepth = design.LotDepth;
            _service = design.IsService ? design.ServiceTypeId ?? "" : "";
            _template = design.IsService ? design.Figures?.Template?.Name ?? "" : "";
            var config = ArchitecteServices.Library?.Get(design.ConfigId);
            InLibrary = config != null;
            if (config != null)
            {
                DesignName = config.Name ?? "";
                _width = config.Width;
                _depth = config.Depth;
                _zone = (int)config.Zone;
                _density = (int)config.Density;
            }
            else
            {
                // Deleted from the library this session: the prefab stays registered until the next load.
                DesignName = design.ConfigId;
                _width = design.LotWidth;
                _depth = design.LotDepth;
                _zone = -1;
                _density = -1;
            }
        }

        protected override void OnProcess()
        {
            Levelling = null;
            var prefab = selectedPrefab;
            var building = selectedEntity;
            if (!EntityManager.HasComponent<PlaceableZonedBuildingData>(prefab) || !EntityManager.HasComponent<SpawnableBuildingData>(prefab)
                || !EntityManager.HasComponent<BuildingData>(prefab)) return;
            PrefabRegistry.TryGetByEntity(prefab, out var design, out _);
            var lv = new LevellingInfo();
            var sp = EntityManager.GetComponentData<SpawnableBuildingData>(prefab);
            lv.Zone = sp.m_ZonePrefab != Entity.Null ? m_PrefabSystem.GetPrefabName(sp.m_ZonePrefab) : "";
            lv.Level = sp.m_Level;
            lv.MaxLevel = ProtectedLevelling.MaxLevel(sp.m_Level, HighestLevel(design));
            var props = EntityManager.HasComponent<BuildingPropertyData>(prefab) ? EntityManager.GetComponentData<BuildingPropertyData>(prefab) : default;
            var hasTrend = false;
            if (EntityManager.TryGetComponent<UnderConstruction>(building, out var uc) && uc.m_NewPrefab == Entity.Null)
            {
                // First construction: vanilla shows the construction bar instead of the level.
                lv.IsUnderConstruction = true;
                lv.Progress = ProtectedLevelling.ConstructionProgress(uc.m_Progress);
                lv.TooltipKeys.Add("UnderConstruction");
            }
            else if (sp.m_ZonePrefab != Entity.Null && EntityManager.HasComponent<ZoneData>(sp.m_ZonePrefab))
            {
                var zone = EntityManager.GetComponentData<ZoneData>(sp.m_ZonePrefab);
                switch (zone.m_AreaType)
                {
                    case AreaType.Residential: lv.TooltipKeys.Add("Residential"); break;
                    case AreaType.Commercial: lv.TooltipKeys.Add("Commercial"); break;
                    case AreaType.Industrial: lv.TooltipKeys.Add((zone.m_ZoneFlags & ZoneFlags.Office) != 0 ? "Office" : "Industrial"); break;
                }
                lv.Condition = EntityManager.HasComponent<BuildingCondition>(building) ? EntityManager.GetComponentData<BuildingCondition>(building).m_Condition : 0;
                if (!m_CityQuery.IsEmptyIgnoreFilter)
                {
                    var modifiers = EntityManager.GetBuffer<CityModifier>(m_CityQuery.GetSingletonEntity(), isReadOnly: true);
                    lv.LevelingCost = BuildingUtils.GetLevelingCost(zone.m_AreaType, props, lv.Level, modifiers);
                    lv.AbandonCost = BuildingUtils.GetAbandonCost(zone.m_AreaType, props, lv.Level, lv.LevelingCost, modifiers);
                }
                lv.Progress = ProtectedLevelling.Progress(lv.Level, lv.MaxLevel, lv.Condition, lv.LevelingCost);
                hasTrend = true;
            }
            lv.Upkeep = EntityManager.HasComponent<ConsumptionData>(prefab) ? EntityManager.GetComponentData<ConsumptionData>(prefab).m_Upkeep : 0;
            lv.Properties = props.CountProperties();
            if (EntityManager.HasBuffer<Renter>(building))
            {
                var renters = EntityManager.GetBuffer<Renter>(building, isReadOnly: true);
                long rent = 0;
                var paying = 0;
                for (var i = 0; i < renters.Length; i++)
                {
                    var r = renters[i].m_Renter;
                    if (!EntityManager.Exists(r)) continue;
                    lv.Renters++;
                    if (EntityManager.TryGetComponent<PropertyRenter>(r, out var pr)) { rent += pr.m_Rent; paying++; }
                    if (EntityManager.HasComponent<Household>(r))
                    {
                        lv.Households++;
                        if (EntityManager.HasBuffer<HouseholdCitizen>(r)) lv.Residents += EntityManager.GetBuffer<HouseholdCitizen>(r, isReadOnly: true).Length;
                    }
                    if (EntityManager.HasBuffer<Employee>(r)) lv.Workers += EntityManager.GetBuffer<Employee>(r, isReadOnly: true).Length;
                    if (EntityManager.TryGetComponent<WorkProvider>(r, out var wp)) lv.MaxWorkers += wp.m_MaxWorkers;
                }
                lv.RentPerRenter = paying > 0 ? (int)(rent / paying) : 0;
            }
            lv.FreeProperties = System.Math.Max(0, lv.Properties - lv.Renters);
            // After the renter count: an empty building is neither improving nor declining.
            if (hasTrend) lv.Trend = ProtectedLevelling.Trend(lv.Level, lv.MaxLevel, lv.Condition, lv.AbandonCost, lv.Renters);
            Levelling = lv;
        }

        /// <summary>Highest level prefab the design has (all five today).</summary>
        private static int HighestLevel(RegisteredDesign d)
        {
            if (d == null) return ProtectedLevelling.TopLevel;
            for (var i = d.Levels.Length - 1; i >= 0; i--) if (d.Levels[i] != null) return i + 1;
            return 1;
        }

        public override void OnWriteProperties(IJsonWriter writer)
        {
            writer.PropertyName("designId");
            writer.Write(ConfigId);
            writer.PropertyName("name");
            writer.Write(DesignName);
            writer.PropertyName("inLibrary");
            writer.Write(InLibrary);
            writer.PropertyName("level");
            writer.Write(Level);
            writer.PropertyName("width");
            writer.Write(_width);
            writer.PropertyName("depth");
            writer.Write(_depth);
            // Lot of the placed buildings (the registered prefab); differs from width/depth after a lot-size
            // change that only applies after a restart.
            writer.PropertyName("lotWidth");
            writer.Write(_lotWidth);
            writer.PropertyName("lotDepth");
            writer.Write(_lotDepth);
            writer.PropertyName("zone");
            writer.Write(_zone);
            writer.PropertyName("density");
            writer.Write(_density);
            // Service designs: core ServiceType id and the vanilla template ("" for growables).
            writer.PropertyName("service");
            writer.Write(_service);
            writer.PropertyName("template");
            writer.Write(_template);
            // Protected designs: the level section vanilla hides for them (props of Game.UI.InGame.LevelSection,
            // plus economy figures). null for service designs.
            writer.PropertyName("levelling");
            var lv = Levelling;
            if (lv == null) { writer.WriteNull(); return; }
            writer.TypeBegin("Architecte.Levelling");
            writer.PropertyName("zone");
            writer.Write(lv.Zone);
            writer.PropertyName("level");
            writer.Write(lv.Level);
            writer.PropertyName("maxLevel");
            writer.Write(lv.MaxLevel);
            writer.PropertyName("isUnderConstruction");
            writer.Write(lv.IsUnderConstruction);
            writer.PropertyName("progress");
            writer.Write(lv.Progress);
            writer.PropertyName("tooltipKeys");
            writer.ArrayBegin((uint)lv.TooltipKeys.Count);
            foreach (var k in lv.TooltipKeys) writer.Write(k);
            writer.ArrayEnd();
            writer.PropertyName("condition");
            writer.Write(lv.Condition);
            writer.PropertyName("levelingCost");
            writer.Write(lv.LevelingCost);
            writer.PropertyName("abandonCost");
            writer.Write(lv.AbandonCost);
            writer.PropertyName("trend");
            writer.Write((int)lv.Trend);
            writer.PropertyName("upkeep");
            writer.Write(lv.Upkeep);
            writer.PropertyName("rentPerRenter");
            writer.Write(lv.RentPerRenter);
            writer.PropertyName("renters");
            writer.Write(lv.Renters);
            writer.PropertyName("properties");
            writer.Write(lv.Properties);
            writer.PropertyName("freeProperties");
            writer.Write(lv.FreeProperties);
            writer.PropertyName("households");
            writer.Write(lv.Households);
            writer.PropertyName("residents");
            writer.Write(lv.Residents);
            writer.PropertyName("workers");
            writer.Write(lv.Workers);
            writer.PropertyName("maxWorkers");
            writer.Write(lv.MaxWorkers);
            writer.TypeEnd();
        }
    }
}
