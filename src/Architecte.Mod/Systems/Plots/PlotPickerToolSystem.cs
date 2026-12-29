using Architecte.Mod.Prefabs;
using Game.Common;
using Game.Prefabs;
using Game.Tools;
using Unity.Jobs;

namespace Architecte.Mod.Systems.Plots
{
    /// <summary>Active while the plot size picker is open (Zones menu → Architecte → "Architecte plot"). It does nothing
    /// in the world; it exists so the picker behaves like any toolbar tool: the tile stays highlighted and the Zones menu
    /// open (<see cref="GetPrefab"/> returns the tile), Escape / right-click / picking another tool closes it, and no
    /// other tool's state is touched. Picking a size hands over to the vanilla object tool (<see cref="PlotUISystem"/>).</summary>
    public partial class PlotPickerToolSystem : ToolBaseSystem
    {
        public const string ToolId = "ArchitectePlotPicker";
        public override string toolID => ToolId;

        /// <summary>The tile that opened the picker (the toolbar keeps it selected while this tool is active).</summary>
        public ArchitectePlotTile Tile { get; private set; }

        /// <summary>Bumps each time the tile selects this tool.</summary>
        public int OpenSerial { get; private set; }

        public override PrefabBase GetPrefab() => Tile;

        public override bool TrySetPrefab(PrefabBase prefab)
        {
            if (!(prefab is ArchitectePlotTile tile)) return false;
            Tile = tile;
            OpenSerial++;
            return true;
        }

        /// <summary>Opens the picker (as selecting the tile does). False when the tile isn't registered.</summary>
        public bool Open()
        {
            if (PlotTiles.Tile == null) return false;
            return m_ToolSystem.ActivatePrefabTool(PlotTiles.Tile) && m_ToolSystem.activeTool == this;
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
            Mod.Log.Info("[Architecte] Plot size picker open");
        }

        protected override JobHandle OnUpdate(JobHandle inputDeps)
        {
            applyAction.shouldBeEnabled = false;
            cancelAction.shouldBeEnabled = true;
            if (cancelAction.WasPressedThisFrame()) Close(); // right-click
            return inputDeps;
        }
    }
}
