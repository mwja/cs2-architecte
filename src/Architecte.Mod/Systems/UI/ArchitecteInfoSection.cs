using Architecte.Mod.Prefabs;
using Architecte.Mod.Services;
using Colossal.UI.Binding;
using Game.Buildings;
using Game.UI.InGame;
using UnityEngine.Scripting;

namespace Architecte.Mod.Systems.UI
{
    /// <summary>"Architecte" section of the game's selected-info panel (the inspector): shown when the selected
    /// building's prefab is one of ours. Writes the design's id, name and size / zone / density; the TS component
    /// (UI/src/components/InfoSection.tsx, registered under this type's full name) shows them with an
    /// "Edit design" button that calls the "EditDesignFromInfo" trigger of <see cref="ArchitecteUISystem"/>.
    /// Not in the update loop: <see cref="SelectedInfoUISystem"/> updates its sections itself (PerformUpdate).
    /// Create it once with <c>World.GetOrCreateSystemManaged&lt;ArchitecteInfoSection&gt;()</c>.</summary>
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

        [Preserve]
        protected override void OnCreate()
        {
            base.OnCreate();
            m_InfoUISystem.AddMiddleSection(this);
        }

        protected override void Reset()
        {
            ConfigId = "";
            DesignName = "";
            Level = 0;
            InLibrary = false;
            _width = _depth = _lotWidth = _lotDepth = _zone = _density = 0;
            _service = _template = "";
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
        }
    }
}
