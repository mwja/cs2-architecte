#nullable enable
using System;
using Architecte.Core.Placement;
using Architecte.Mod.Systems.UI;
using Game.Prefabs;

namespace Architecte.Mod.Systems.Placement
{
    /// <summary>State of the lot tool for the panel and the tool-options box (TS: UI/src/buildTool.ts).</summary>
    public sealed class BuildToolDto
    {
        /// <summary>BuildToolPhase: 0 off, 1 picking, 2 editing (lot locked), 3 building.</summary>
        public int Phase { get; set; }
        /// <summary>BuildToolMode: 0 new building, 1 place existing.</summary>
        public int Mode { get; set; }
        public bool HasLot { get; set; }
        public int Width { get; set; }
        /// <summary>Depth of the lot (new: the lot depth setting; place: the design's).</summary>
        public int Depth { get; set; }
        /// <summary>Usable depth of the block from the road.</summary>
        public int Available { get; set; }
        /// <summary>LotStatus: 0 none, 1 ok, 2 replace, 3 not zoned, 4 occupied, 5 too shallow, 6 blocked, 7 too narrow.</summary>
        public int Status { get; set; }
        public int Replace { get; set; }
        /// <summary>ZoneKind the lot cells already have, -1 when unzoned / mixed / not ours.</summary>
        public int Zone { get; set; } = -1;
        public int Density { get; set; } = -1;
        public string ZoneName { get; set; } = "";
        /// <summary>New-building lot depth setting (1–6).</summary>
        public int LotDepth { get; set; }
        /// <summary>New building: a press-drag is marking the lot (width along the road, depth away from it).</summary>
        public bool Dragging { get; set; }
        public string PlaceId { get; set; } = "";
        public string PlaceName { get; set; } = "";
        public int PlaceWidth { get; set; }
        public int PlaceDepth { get; set; }
        public string PlaceThumb { get; set; } = "";
        /// <summary>Design being built (phase 3).</summary>
        public string BuildingName { get; set; } = "";
        public string MessageKey { get; set; } = "";
        public string MessageDetail { get; set; } = "";
        /// <summary>Bumps per message so the panel can show a toast for each.</summary>
        public int MessageSeq { get; set; }
    }

    /// <summary>Bindings for the lot tool (group "Architecte"): BuildTool value; StartNewBuilding,
    /// StartPlace(id), StopBuildTool, BuildBack, SetLotDepth(n), BuildDraft, BuildDesign(id) triggers.</summary>
    public partial class BuildInCityUISystem : ExtendedUISystemBase
    {
#nullable disable
        private ValueBindingHelper<BuildToolDto> _state;
        private BuildInCityToolSystem _tool;
        private ArchitecteUISystem _main;
#nullable enable
        private int _seenVersion = -1;
        private int _seenThumbs = -1;
        private int _seenLock;
        private int _seenShortcut;
        private int _forgetFrames;

        protected override void OnCreate()
        {
            base.OnCreate();
            _tool = World.GetOrCreateSystemManaged<BuildInCityToolSystem>();
            _main = World.GetOrCreateSystemManaged<ArchitecteUISystem>();
            _state = CreateBinding("BuildTool", new BuildToolDto());
            CreateTrigger("StartNewBuilding", () => Guard(_tool.ActivateNew));
            CreateTrigger("StartBuildTool", () => Guard(_tool.ActivateNew)); // older UI builds
            CreateTrigger<string>("StartPlace", id => Guard(() => _tool.ActivatePlace(id)));
            CreateTrigger("StopBuildTool", () => Guard(_tool.Deactivate));
            CreateTrigger("BuildBack", () => Guard(_tool.BackToPicking));
            CreateTrigger<int>("SetLotDepth", d => Guard(() => _tool.SetLotDepth(d)));
            CreateTrigger("BuildDraft", () => Guard(() => BuildDraft()));
            CreateTrigger<string>("BuildDesign", id => Guard(() => _tool.BuildDesign(id)));
        }

        protected override void OnUpdate()
        {
            // A toolbar shortcut tile selected the tool: open the panel on New building with that service type (before
            // the close check below, which would end the tool while the panel is still closed).
            if (_tool.ShortcutSerial != _seenShortcut)
            {
                _seenShortcut = _tool.ShortcutSerial;
                _main.PrepareNewService(_tool.ShortcutServiceType);
                _forgetFrames = 30; // the toolbar may record the selection after this update: keep clearing a while
            }
            if (_forgetFrames > 0) { _forgetFrames--; ToolbarCleanup.ForgetShortcutSelection(World); }
            // Closing the panel (X or the toolbar button) also ends the tool: it has no UI without the panel.
            if (_tool.Phase != BuildToolPhase.Off && !_main.IsPanelOpen) _tool.Deactivate();
            // A lot was just locked for a new building: the editor gets a fresh draft of exactly that size.
            if (_tool.LockSerial != _seenLock)
            {
                _seenLock = _tool.LockSerial;
                PresetDraft();
            }
            if (_tool.Version != _seenVersion || Assets.DesignThumbnails.Generation != _seenThumbs)
            {
                _seenVersion = _tool.Version;
                _seenThumbs = Assets.DesignThumbnails.Generation;
                _state.Value = Build();
            }
            base.OnUpdate();
        }

        /// <summary>Applies a pending lot lock now (normally done in OnUpdate; the harness calls it to not depend on
        /// the update order).</summary>
        public void SyncDraftWithLot()
        {
            if (_tool.LockSerial == _seenLock) return;
            _seenLock = _tool.LockSerial;
            PresetDraft();
        }

        private void PresetDraft()
        {
            var lot = _tool.Lot;
            if (lot == null || _tool.Phase != BuildToolPhase.Editing) return;
            var zone = lot.Zone?.Kind;
            _main.PresetDraftForLot(lot.Selection.Width, lot.Selection.Depth, zone, zone.HasValue ? LotAnalyzer.DensityFor(lot.Zone!) : (Architecte.Core.Config.Density?)null);
        }

        /// <summary>"Build": save the draft as a new design, then order it on the locked lot (the tool waits for
        /// the registration, zones the lot and spawns).</summary>
        /// <summary>Config id of the design the last Build saved ("" = none yet).</summary>
        public string LastBuiltConfigId { get; private set; } = "";

        /// <summary>The Build button (public for the AutoTest harness). False when nothing was ordered.</summary>
        public bool BuildDraft()
        {
            if (_tool.Phase != BuildToolPhase.Editing || _tool.Lot == null) { Mod.Log.Warn("[Architecte] Build pressed without a locked lot"); return false; }
            var stored = _main.SaveDraftForBuild();
            if (stored == null) return false;
            LastBuiltConfigId = stored.Id;
            Mod.Log.Info($"[Architecte] Build: saved '{stored.Name}' as {stored.Id} ({stored.Width}x{stored.Depth} {(stored.IsService ? "service " + Architecte.Core.Generation.BuildingProfile.ServiceTypeOf(stored)?.Id : stored.Zone + "/" + stored.Density)} {stored.StyleId})");
            return _tool.BuildNew(stored);
        }

        private BuildToolDto Build()
        {
            var dto = new BuildToolDto
            {
                Phase = (int)_tool.Phase,
                Mode = (int)_tool.Mode,
                LotDepth = _tool.LotDepth,
                Dragging = _tool.Dragging,
                PlaceId = _tool.PlaceConfigId,
                PlaceName = _tool.PlaceName,
                PlaceWidth = _tool.PlaceWidth,
                PlaceDepth = _tool.PlaceDepth,
                PlaceThumb = string.IsNullOrEmpty(_tool.PlaceConfigId) ? "" : Assets.DesignThumbnails.CardUrl(_tool.PlaceConfigId),
                BuildingName = _tool.BuildingName,
                MessageKey = _tool.MessageKey,
                MessageDetail = _tool.MessageDetail,
                MessageSeq = _tool.MessageSeq,
            };
            var lot = _tool.Lot;
            if (lot == null) return dto;
            dto.HasLot = true;
            dto.Width = lot.Selection.Width;
            dto.Depth = lot.Selection.Depth;
            dto.Available = lot.Selection.AvailableDepth;
            dto.Status = (int)lot.Selection.Status;
            dto.Replace = lot.Growables.Count;
            if (lot.Zone != null)
            {
                dto.Zone = lot.Zone.Kind.HasValue ? (int)lot.Zone.Kind.Value : -1;
                dto.Density = (int)LotAnalyzer.DensityFor(lot.Zone);
                dto.ZoneName = lot.Zone.Name;
            }
            return dto;
        }

        private static void Guard(Action a)
        {
            try { a(); }
            catch (Exception e) { Mod.Log.Warn($"[Architecte] Build-in-city UI action failed: {e}"); }
        }
    }
}
