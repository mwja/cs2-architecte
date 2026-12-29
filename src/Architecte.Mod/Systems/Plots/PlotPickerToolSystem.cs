using Architecte.Mod.Prefabs;
using Game.Common;
using Game.Prefabs;
using Game.Tools;
using Unity.Jobs;

namespace Architecte.Mod.Systems.Plots
{
    /// <summary>Active while the plot size picker is open (Zones menu → Architecte → "Architecte plot", the panel's New
    /// building, or a service menu's "Architecte police station"-style shortcut tile). It does nothing
    /// in the world; it exists so the picker behaves like any toolbar tool: the tile stays highlighted and the Zones menu
    /// open (<see cref="GetPrefab"/> returns the tile), Escape / right-click / picking another tool closes it, and no
    /// other tool's state is touched. Picking a size hands over to the vanilla object tool (<see cref="PlotUISystem"/>).</summary>
    public partial class PlotPickerToolSystem : ToolBaseSystem
    {
        public const string ToolId = "ArchitectePlotPicker";
        public override string toolID => ToolId;

        /// <summary>The tile that opened the picker (the toolbar keeps it selected while this tool is active): the Zones
        /// menu's plot tile or a service shortcut tile.</summary>
        public ArchitecteShortcutPrefab Tile { get; private set; }

        /// <summary>Service type of the shortcut tile that opened the picker ("" = the plot tile: a growable plot).
        /// New plots placed from this picker start as a service draft of that type (<see cref="PlotSystem.DefaultDraft"/>).</summary>
        public string ServiceType { get; private set; } = "";

        /// <summary>Bumps each time the tile selects this tool.</summary>
        public int OpenSerial { get; private set; }

        public override PrefabBase GetPrefab() => Tile;

        public override bool TrySetPrefab(PrefabBase prefab)
        {
            if (!(prefab is ArchitecteShortcutPrefab tile)) return false;
            Tile = tile;
            ServiceType = tile is ArchitectePlotTile ? "" : tile.m_ServiceType ?? "";
            OpenSerial++;
            if (ServiceType != "") Mod.Log.Info($"[Architecte] Shortcut tile '{tile.name}': plot size picker for service type '{ServiceType}'");
            return true;
        }

        /// <summary>Opens the picker (as selecting the tile does). <paramref name="keepServiceType"/>: re-open with the
        /// same tile (e.g. "Change size" while placing service plots). False when the tile isn't registered.</summary>
        public bool Open(bool keepServiceType = false)
        {
            var tile = keepServiceType && Tile != null ? Tile : PlotTiles.Tile;
            if (tile == null) return false;
            return m_ToolSystem.ActivatePrefabTool(tile) && m_ToolSystem.activeTool == this;
        }

        /// <summary>Closes the picker (default tool).</summary>
        public void Close()
        {
            if (m_ToolSystem.activeTool == this) m_ToolSystem.activeTool = m_DefaultToolSystem;
        }

        public bool IsOpen => m_ToolSystem != null && m_ToolSystem.activeTool == this;

        public override void InitializeRaycast()
        {
            base.InitializeRaycast();
            m_ToolRaycastSystem.typeMask = TypeMask.None;
        }

        protected override void OnStartRunning()
        {
            base.OnStartRunning();
            requireZones = true; // show the zone cell grid in the world while a size is picked (as zoning tools do)
            Mod.Log.Info("[Architecte] Plot size picker open");
        }

        protected override JobHandle OnUpdate(JobHandle inputDeps)
        {
            requireZones = true;
            applyAction.shouldBeEnabled = false;
            cancelAction.shouldBeEnabled = true;
            if (cancelAction.WasPressedThisFrame()) Close(); // right-click
            return inputDeps;
        }
    }
}
