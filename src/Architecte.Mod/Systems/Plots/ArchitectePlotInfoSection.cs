using Architecte.Mod.Prefabs;
using Colossal.UI.Binding;
using Game.UI.InGame;
using Unity.Entities;
using UnityEngine.Scripting;

namespace Architecte.Mod.Systems.Plots
{
    /// <summary>"Architecte plot" section of the selected-info panel, shown when a placed plot is selected: size,
    /// draft name and a "Design this plot" button (TS: UI/src/components/PlotInfoSection.tsx, registered under this
    /// type's full name) that calls the "ArchitectePlot.EditSelected" trigger → <see cref="PlotSystem.OpenInEditor"/>.
    /// Separate from ArchitecteInfoSection (designs) so the two evolve independently. Not in the update loop:
    /// SelectedInfoUISystem updates its sections; create it once with GetOrCreateSystemManaged.</summary>
    public partial class ArchitectePlotInfoSection : InfoSectionBase
    {
        public const string Group = "ArchitectePlot";
        protected override string group => nameof(ArchitectePlotInfoSection);

        public int Width { get; private set; }
        public int Depth { get; private set; }
        public string DraftName { get; private set; } = "";
        /// <summary>The plot this section last showed (AutoTest).</summary>
        public Entity Plot { get; private set; }
        public bool IsVisible => visible;

        [Preserve]
        protected override void OnCreate()
        {
            base.OnCreate();
            m_InfoUISystem.AddMiddleSection(this);
            AddBinding(new TriggerBinding(Group, "EditSelected", EditSelected));
        }

        /// <summary>The section's button: open the selected plot's draft in the editor.</summary>
        public void EditSelected()
        {
            var plot = Plot;
            if (plot == Entity.Null) return;
            if (!PlotSystem.OpenInEditor(World, plot)) Mod.Log.Warn($"[Architecte] Plot {plot.Index}:{plot.Version}: nothing to edit");
        }

        protected override void Reset()
        {
            Width = Depth = 0;
            DraftName = "";
            Plot = Entity.Null;
        }

        [Preserve]
        protected override void OnUpdate()
        {
            visible = false;
            var e = selectedEntity;
            if (e == Entity.Null || !PlotSystem.IsLivePlot(EntityManager, e)) return;
            var p = EntityManager.GetComponentData<ArchitectePlot>(e);
            visible = true;
            Plot = e;
            Width = p.Width;
            Depth = p.Depth;
            DraftName = PlotSystem.DraftOf(EntityManager, e)?.Name ?? "";
        }

        protected override void OnProcess()
        {
        }

        public override void OnWriteProperties(IJsonWriter writer)
        {
            writer.PropertyName("width");
            writer.Write(Width);
            writer.PropertyName("depth");
            writer.Write(Depth);
            writer.PropertyName("draftName");
            writer.Write(DraftName);
        }
    }
}
