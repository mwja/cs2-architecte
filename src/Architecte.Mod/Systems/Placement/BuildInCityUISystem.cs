#nullable enable
using System;
using System.Linq;
using Architecte.Core.Placement;
using Architecte.Mod.Library;
using Architecte.Mod.Systems.UI;
using Game.Prefabs;

namespace Architecte.Mod.Systems.Placement
{
    /// <summary>One card in the "Build in city" picker.</summary>
    public sealed class BuildCandidateDto
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public int Width { get; set; }
        public int Depth { get; set; }
        public string StyleId { get; set; } = "";
        public string Thumb { get; set; } = "";
        public float Height { get; set; }
        /// <summary>LotFit as int: 0 fits, 1 wrong width, 2 too deep for the lot, 3 too tall, 4 wrong zone.</summary>
        public int Fit { get; set; }
        public bool GrowsNaturally { get; set; }
    }

    /// <summary>State of the "Build in city" tool for the panel (TS: UI/src/buildTool.ts).</summary>
    public sealed class BuildToolDto
    {
        /// <summary>BuildToolPhase: 0 off, 1 picking, 2 choosing.</summary>
        public int Phase { get; set; }
        public bool HasLot { get; set; }
        public int Width { get; set; }
        /// <summary>Zoned depth available from the road.</summary>
        public int Depth { get; set; }
        /// <summary>LotStatus: 0 none, 1 ok, 2 replace, 3 not zoned, 4 occupied.</summary>
        public int Status { get; set; }
        public int Replace { get; set; }
        /// <summary>ZoneKind of the lot, -1 when none.</summary>
        public int Zone { get; set; } = -1;
        public int Density { get; set; } = -1;
        public string ZoneName { get; set; } = "";
        public string MessageKey { get; set; } = "";
        public string MessageDetail { get; set; } = "";
        public BuildCandidateDto[] Candidates { get; set; } = new BuildCandidateDto[0];
    }

    /// <summary>Bindings for the tool (group "Architecte"): BuildTool value; StartBuildTool, StopBuildTool,
    /// BuildBack, BuildDesign(id), NewDesignForLot triggers.</summary>
    public partial class BuildInCityUISystem : ExtendedUISystemBase
    {
#nullable disable
        private ValueBindingHelper<BuildToolDto> _state;
        private BuildInCityToolSystem _tool;
        private ArchitecteUISystem _main;
        private PrefabSystem _prefabSystem;
#nullable enable
        private int _seenVersion = -1;
        private int _seenThumbs = -1;
        private int _seenPolicy = -1;

        protected override void OnCreate()
        {
            base.OnCreate();
            _tool = World.GetOrCreateSystemManaged<BuildInCityToolSystem>();
            _main = World.GetOrCreateSystemManaged<ArchitecteUISystem>();
            _prefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            _state = CreateBinding("BuildTool", new BuildToolDto());
            CreateTrigger("StartBuildTool", () => Guard(_tool.Activate));
            CreateTrigger("StopBuildTool", () => Guard(_tool.Deactivate));
            CreateTrigger("BuildBack", () => Guard(_tool.BackToPicking));
            CreateTrigger<string>("BuildDesign", id => Guard(() => _tool.BuildDesign(id)));
            CreateTrigger("NewDesignForLot", () => Guard(NewDesignForLot));
        }

        protected override void OnUpdate()
        {
            // Closing the panel (X or the toolbar button) also ends the tool: it has no UI without the panel.
            if (_tool.Phase != BuildToolPhase.Off && !_main.IsPanelOpen) _tool.Deactivate();
            if (_tool.Version != _seenVersion || Assets.DesignThumbnails.Generation != _seenThumbs || SpawnPolicy.Version != _seenPolicy)
            {
                _seenVersion = _tool.Version;
                _seenThumbs = Assets.DesignThumbnails.Generation;
                _seenPolicy = SpawnPolicy.Version;
                _state.Value = Build();
            }
            base.OnUpdate();
        }

        private BuildToolDto Build()
        {
            var dto = new BuildToolDto { Phase = (int)_tool.Phase, MessageKey = _tool.MessageKey, MessageDetail = _tool.MessageDetail };
            var lot = _tool.Lot;
            if (lot == null) return dto;
            dto.HasLot = true;
            dto.Width = lot.Selection.Width;
            dto.Depth = lot.Selection.AvailableDepth;
            dto.Status = (int)lot.Selection.Status;
            dto.Replace = lot.Growables.Count;
            if (lot.Zone != null)
            {
                dto.Zone = lot.Zone.Kind.HasValue ? (int)lot.Zone.Kind.Value : -1;
                dto.Density = (int)LotAnalyzer.DensityFor(lot.Zone);
                dto.ZoneName = lot.Zone.Name;
            }
            if (_tool.Phase == BuildToolPhase.Choosing && DesignLibrary.Instance != null)
            {
                dto.Candidates = LotAnalyzer.Candidates(EntityManager, _prefabSystem, lot, DesignLibrary.Instance.StoredConfigs)
                    .Where(c => c.Fit == LotFit.Fits || c.Fit == LotFit.TooTall || c.Fit == LotFit.TooShallow)
                    .Select(c => new BuildCandidateDto
                    {
                        Id = c.Config.Id,
                        Name = c.Config.Name ?? "",
                        Width = c.Config.Width,
                        Depth = c.Config.Depth,
                        StyleId = c.Config.StyleId ?? "",
                        Thumb = Assets.DesignThumbnails.CardUrl(c.Config.Id),
                        Height = c.L1Height,
                        Fit = (int)c.Fit,
                        GrowsNaturally = GrowthPolicy.IsNatural(c.Config),
                    })
                    .ToArray();
            }
            return dto;
        }

        private void NewDesignForLot()
        {
            var lot = _tool.Lot;
            if (lot?.Zone?.Kind == null) return;
            var depth = Math.Max(1, Math.Min(lot.Selection.AvailableDepth, LotPicker.MaxLotDepth));
            _main.PresetDraftForLot(lot.Selection.Width, depth, lot.Zone.Kind.Value, LotAnalyzer.DensityFor(lot.Zone));
            _tool.Deactivate();
        }

        private static void Guard(Action a)
        {
            try { a(); }
            catch (Exception e) { Mod.Log.Warn($"[Architecte] Build-in-city UI action failed: {e}"); }
        }
    }
}
