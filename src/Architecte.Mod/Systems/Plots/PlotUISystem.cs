#nullable enable
using System;
using Architecte.Core.Config;
using Architecte.Mod.Prefabs;
using Architecte.Mod.Systems.Placement;
using Architecte.Mod.Systems.UI;
using Game.Prefabs;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;

namespace Architecte.Mod.Systems.Plots
{
    public enum PlotFlow
    {
        /// <summary>No picker, not placing plots.</summary>
        Closed = 0,
        /// <summary>The size picker is open (PlotPickerToolSystem active).</summary>
        Picking = 1,
        /// <summary>A size was picked; its plot prefab is being created / initialised.</summary>
        Preparing = 2,
        /// <summary>The vanilla object tool is placing plots of <see cref="PlotToolDto.Width"/> x Depth.</summary>
        Placing = 3,
    }

    /// <summary>State of the plot picker and the plot editor for the UI (TS: UI/src/plotTool.ts).</summary>
    public sealed class PlotToolDto
    {
        public int Flow { get; set; }
        /// <summary>Size being prepared / placed.</summary>
        public int Width { get; set; }
        public int Depth { get; set; }
        /// <summary>Last picked size (the picker shows it until hovered).</summary>
        public int LastWidth { get; set; }
        public int LastDepth { get; set; }
        public int MaxWidth { get; set; }
        public int MaxDepth { get; set; }
        /// <summary>Plots placed since the current size was picked.</summary>
        public int Placed { get; set; }
        /// <summary>The panel edits a plot's draft (or its build is under way).</summary>
        public bool Editing { get; set; }
        public int EditWidth { get; set; }
        public int EditDepth { get; set; }
        public bool Building { get; set; }
        public string BuildingName { get; set; } = "";
        public string MessageKey { get; set; } = "";
        public string MessageDetail { get; set; } = "";
        public int MessageSeq { get; set; }
        /// <summary>Place existing: the library design every plot placed now is built as ("" = plain plots).</summary>
        public string PlaceId { get; set; } = "";
        public string PlaceName { get; set; } = "";
        public string PlaceThumb { get; set; } = "";
        /// <summary>The picker was opened from a service menu's shortcut tile: new plots start as this service type.</summary>
        public string ServiceType { get; set; } = "";
        /// <summary>Placing: a new size was chosen (wheel / grid) and its plot type is not placed yet.</summary>
        public bool Resizing { get; set; }
    }

    /// <summary>Bindings and flow of the lot-first Platter route (group "Architecte"):
    /// Every way to build goes through plots: the panel's New building opens the same picker ("PlotOpenPicker"), a
    /// service menu's shortcut tile opens it for that service type, and the panel's Place existing ("PlotPlaceDesign"(id))
    /// places plots of the design's size with the vanilla object tool, each one built as that design as soon as it is
    /// placed (<see cref="PlotSystem.BuildExisting"/>; the tool stays on for more copies).
    /// - picker: the Zones-menu tile opens <see cref="PlotPickerToolSystem"/>; "PlotPick"(w*100+d) remembers the size,
    ///   requests its plot prefab, waits until it is initialised and hands over to the vanilla object tool
    ///   (ToolSystem.ActivatePrefabTool), which snaps the plot to the road side and places as many as the player
    ///   clicks. As soon as a plot is placed, placing ends (toolbar selection cleared, default tool, as "Done") and
    ///   the new plot opens in the editor (<see cref="PlotSystem.OpenInEditor"/>, as "Design this plot"). Leaving the
    ///   object tool with Escape (object tool → default tool) returns to the picker; Escape / right-click in the
    ///   picker closes it. "PlotChangeSize" goes back from placing to the picker, "PlotClosePicker" closes either.
    /// - editor: while <see cref="PlotSystem.EditingPlot"/> is set, the panel's edits (ArchitecteUISystem.DraftEdited,
    ///   already debounced by the UI) are written back to the plot's draft after a short quiet time (and at once on
    ///   Build / close / another draft), so closing and reopening keeps them and they are saved with the city.
    ///   "PlotBuild" builds the draft on the plot (PlotSystem.Build); "PlotBuildDesign"(id) builds an existing library
    ///   design of the same size on it (PlotSystem.BuildExisting).</summary>
    public partial class PlotUISystem : ExtendedUISystemBase
    {
        /// <summary>Frames of quiet after the last edit before it is written to the plot.</summary>
        public const int WriteBackFrames = 20;
        /// <summary>Give up waiting for a plot prefab after this many frames.</summary>
        public const int PrepareTimeoutFrames = 600;
        /// <summary>Wheel resizing to a size whose plot type doesn't exist yet waits this many quiet frames before
        /// creating it, so spinning the wheel through sizes doesn't create (and remember in plot-sizes.txt) every
        /// size passed on the way.</summary>
        public const int ResizeSettleFrames = 12;

#nullable disable
        private ValueBindingHelper<PlotToolDto> _state;
        private PlotPickerToolSystem _picker;
        private ToolSystem _toolSystem;
        private ObjectToolSystem _objectTool;
        private DefaultToolSystem _defaultTool;
        private PrefabSystem _prefabSystem;
        private ArchitecteUISystem _main;
#nullable enable

        private static int2 s_LastSize = new int2(4, 4);
        private int2 _request;
        private int _requestWait;
        private int2 _placingSize;
        private int _placedAtStart;
        private bool _wasPlacing;
        private int _seenPlaced;
        private bool _suppressReturn;
        private int _forgetFrames;
        private BuildingConfig? _pending;
        private int _pendingFrames;
        private LotOrder? _order;
        private bool _orderSpawned;
        private int _messageSeq;
        private string _messageKey = "", _messageDetail = "";
        private string _lastKey = "";
        private int _seenOpen;
        private PlotFlow _lastFlow;
        private string _placeId = "", _placeName = "";
        private int2 _resizeTarget;
        private int _resizeQuiet;

        /// <summary>Last picked size (session).</summary>
        public static int2 LastSize => s_LastSize;
        /// <summary>AutoTest screenshots: the size the picker shows as "last used".</summary>
        internal static void SetLastSizeForTest(int2 size) => s_LastSize = size;
        public PlotFlow Flow { get; private set; }
        /// <summary>The last plot build ordered from the panel (AutoTest).</summary>
        public LotOrder? LastOrder { get; private set; }
        /// <summary>Draft write-backs to plots (AutoTest).</summary>
        public int WriteBacks { get; private set; }
        public string MessageKey => _messageKey;
        /// <summary>The last plot opened in the editor right after it was placed (AutoTest).</summary>
        public Entity AutoOpened { get; private set; }

        protected override void OnCreate()
        {
            base.OnCreate();
            _picker = World.GetOrCreateSystemManaged<PlotPickerToolSystem>();
            _toolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
            _objectTool = World.GetOrCreateSystemManaged<ObjectToolSystem>();
            _defaultTool = World.GetOrCreateSystemManaged<DefaultToolSystem>();
            _prefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            _main = World.GetOrCreateSystemManaged<ArchitecteUISystem>();
            _state = CreateBinding("PlotTool", new PlotToolDto { LastWidth = s_LastSize.x, LastDepth = s_LastSize.y, MaxWidth = PlotPrefabFactory.MaxWidth, MaxDepth = PlotPrefabFactory.MaxDepth });
            CreateTrigger<int>("PlotPick", code => Guard(() => Pick(code / 100, code % 100)));
            CreateTrigger("PlotClosePicker", () => Guard(Close));
            CreateTrigger("PlotChangeSize", () => Guard(BackToPicker));
            CreateTrigger("PlotBuild", () => Guard(() => BuildEditing()));
            CreateTrigger<string>("PlotBuildDesign", id => Guard(() => BuildDesign(id)));
            CreateTrigger("PlotStopEditing", () => Guard(StopEditing));
            CreateTrigger("PlotOpenPicker", () => Guard(() => OpenPicker()));
            CreateTrigger<string>("PlotPlaceDesign", id => Guard(() => PlaceDesign(id)));
            _main.DraftEdited += OnDraftEdited;
            _main.DraftReplaced += OnDraftReplaced;
            _main.PanelClosed += OnPanelClosed;
        }

        protected override void OnDestroy()
        {
            _main.DraftEdited -= OnDraftEdited;
            _main.DraftReplaced -= OnDraftReplaced;
            _main.PanelClosed -= OnPanelClosed;
            base.OnDestroy();
        }

        // ------------------------------------------------------------------ picker

        /// <summary>The picker's click (and the AutoTest's): remember the size, then place plots of it with the vanilla
        /// object tool as soon as the prefab is ready. False for an invalid size.</summary>
        public bool Pick(int w, int d) => Pick(w, d, remember: true);

        private bool Pick(int w, int d, bool remember)
        {
            if (!PlotPrefabFactory.IsValidSize(w, d)) { Mod.Log.Warn($"[Architecte] Plot picker: invalid size {w}x{d}"); return false; }
            if (remember) { s_LastSize = new int2(w, d); ClearPlaceDesign(); }
            _resizeTarget = default;
            _request = new int2(w, d);
            _requestWait = 0;
            PlotPrefabFactory.Request(w, d);
            Mod.Log.Info($"[Architecte] Plot picker: {w}x{d} picked{(IsPlacingPlots(out _) ? " while placing (the object tool keeps placing, with the new size)" : "")}");
            ServeRequest();
            Publish();
            return true;
        }

        /// <summary>While placing plain plots: changes the size by (dw, dd) cells (Ctrl / Alt + wheel). The object tool
        /// stays active and only its prefab changes (ObjectToolSystem.prefab setter: no OnStartRunning, so the cursor
        /// position, rotation and snapping carry over). A size whose plot type exists is swapped in at once; a new one
        /// is created when the wheel has been quiet for <see cref="ResizeSettleFrames"/>. False when not placing plain
        /// plots or the size wouldn't change.</summary>
        public bool Resize(int dw, int dd)
        {
            if (_placeId != "" || !IsPlacingPlots(out var placing)) return false;
            var from = _resizeTarget.x > 0 ? _resizeTarget : _request.x > 0 ? _request : placing;
            var to = new int2(math.clamp(from.x + dw, 1, PlotPrefabFactory.MaxWidth), math.clamp(from.y + dd, 1, PlotPrefabFactory.MaxDepth));
            if (to.Equals(from)) return false;
            if (PlotPrefabFactory.Exists(to.x, to.y)) return Pick(to.x, to.y);
            _resizeTarget = to;
            _resizeQuiet = 0;
            Publish();
            return true;
        }

        /// <summary>Placing → picker ("Change size"), for the same kind of plot (service tile kept).</summary>
        public void BackToPicker()
        {
            _request = default;
            _suppressReturn = true; // we switch tools ourselves
            ClearPlaceDesign();
            if (!_picker.Open(keepServiceType: true)) Mod.Log.Warn("[Architecte] Plot picker: the tile isn't registered");
            Publish();
        }

        /// <summary>The panel's New building: close the panel and open the size picker (a growable plot). False when the
        /// tile isn't registered.</summary>
        public bool OpenPicker()
        {
            ClearPlaceDesign();
            _main.SetPanelOpen(false);
            var ok = _picker.Open();
            if (!ok) { Message("Plot.Msg.Failed", ""); Mod.Log.Warn("[Architecte] Plot picker: the tile isn't registered"); }
            Publish();
            return ok;
        }

        /// <summary>The panel's Place existing: place plots of the design's size; each placed plot is built as that design
        /// at once (the vanilla object tool stays on for more copies; Escape / Done ends). Service designs have their own
        /// placeable prefab: the vanilla object tool places it directly (cost, snapping, relocation, refunds).</summary>
        public bool PlaceDesign(string configId)
        {
            var cfg = Library.DesignLibrary.Instance?.Get(configId);
            if (cfg == null) { Message("Plot.Msg.Failed", configId ?? ""); Publish(); return false; }
            if (cfg.IsService)
            {
                var prefab = PrefabRegistry.ServiceFor(cfg.Id)?.Levels[0];
                var ok = prefab != null && _toolSystem.ActivatePrefabTool(prefab);
                Mod.Log.Info($"[Architecte] Place existing: service design '{cfg.Name}' -> vanilla tool ({(ok ? "active: " + _toolSystem.activeTool?.toolID : prefab == null ? "not registered" : "rejected")})");
                if (ok) _main.SetPanelOpen(false);
                else Message("Plot.Msg.Failed", cfg.Name ?? "");
                Publish();
                return ok;
            }
            if (!PlotPrefabFactory.IsValidSize(cfg.Width, cfg.Depth)) { Message("Plot.Msg.Failed", $"{cfg.Width}×{cfg.Depth}"); Publish(); return false; }
            _main.SetPanelOpen(false);
            if (!_picker.Open()) { Message("Plot.Msg.Failed", ""); Publish(); return false; }
            _placeId = cfg.Id;
            _placeName = cfg.Name ?? "";
            Mod.Log.Info($"[Architecte] Place existing: '{cfg.Name}' ({cfg.Id}) as {cfg.Width}x{cfg.Depth} plots");
            var picked = Pick(cfg.Width, cfg.Depth, remember: false);
            if (!picked) ClearPlaceDesign();
            return picked;
        }

        /// <summary>The design Place existing is placing ("" = none).</summary>
        public string PlacingDesignId => _placeId;

        private void ClearPlaceDesign()
        {
            _placeId = "";
            _placeName = "";
        }

        /// <summary>Closes the picker or ends placing (default tool).</summary>
        public void Close()
        {
            _request = default;
            _suppressReturn = true;
            ClearPlaceDesign();
            if (_toolSystem.activeTool == _picker || IsPlacingPlots(out _))
            {
                // As Escape in a vanilla menu: clear the toolbar selection (closes the Zones menu) and the tool.
                var toolbar = World.GetExistingSystemManaged<Game.UI.InGame.ToolbarUISystem>();
                if (toolbar != null) toolbar.ClearAssetSelection();
                if (_toolSystem.activeTool != _defaultTool) _toolSystem.activeTool = _defaultTool;
            }
            Publish();
        }

        private void ServeRequest()
        {
            if (_request.x <= 0) return;
            // Requests come from the picker or from a resize while placing; once neither is active (Escape, another
            // tool) the request is stale and must not re-activate the object tool.
            if (_toolSystem.activeTool != _picker && !IsPlacingPlots(out _)) { _request = default; return; }
            var prefab = PlotPrefabFactory.Request(_request.x, _request.y);
            var ready = prefab != null && _prefabSystem.TryGetEntity(prefab, out var e) && EntityManager.HasComponent<BuildingData>(e)
                        && EntityManager.HasComponent<ObjectGeometryData>(e) && EntityManager.GetComponentData<ObjectGeometryData>(e).m_Size.y > 0f;
            if (!ready)
            {
                if (++_requestWait > PrepareTimeoutFrames)
                {
                    Message("Plot.Msg.Failed", $"{_request.x}×{_request.y}");
                    Mod.Log.Warn($"[Architecte] Plot picker: prefab {_request.x}x{_request.y} not ready after {PrepareTimeoutFrames} frames");
                    _request = default;
                }
                return;
            }
            var size = _request;
            _request = default;
            _placingSize = size;
            _placedAtStart = PlotSystem.PlacedCount;
            var ok = _toolSystem.ActivatePrefabTool(prefab);
            Mod.Log.Info($"[Architecte] Plot picker: ActivatePrefabTool('{prefab!.name}') -> {ok}, active '{_toolSystem.activeTool?.toolID}' after {_requestWait} frame(s)");
            if (!ok) Message("Plot.Msg.Failed", $"{size.x}×{size.y}");
        }

        /// <summary>Ends placing (as "Done": toolbar selection cleared, default tool) and opens the plot just placed in
        /// the editor (as the plot's "Design this plot"). False when there is no live new plot to open.</summary>
        private bool OpenPlaced()
        {
            var plot = PlotSystem.LastPlaced;
            if (!PlotSystem.IsLivePlot(EntityManager, plot)) return false;
            Mod.Log.Info($"[Architecte] Plot picker: plot placed; ending placement and opening it in the editor");
            Close();
            if (!PlotSystem.OpenInEditor(World, plot)) { Mod.Log.Warn($"[Architecte] Plot {plot.Index}:{plot.Version}: placed but could not open it in the editor"); return true; }
            AutoOpened = plot;
            return true;
        }

        /// <summary>Place existing: the plot just placed is built as the chosen design (a new order per plot; the panel
        /// stays closed, the tool stays on).</summary>
        private void BuildPlacedAsDesign()
        {
            var plot = PlotSystem.LastPlaced;
            if (!PlotSystem.IsLivePlot(EntityManager, plot)) return;
            var order = PlotSystem.BuildExisting(EntityManager, plot, _placeId, "place-existing");
            if (order == null) { Message("Plot.Msg.BuildFailed", _placeName); return; }
            LastOrder = order;
            var name = order.Name ?? "";
            order.OnFailed = (o, why) => Message("Plot.Msg.BuildFailed", why);
            Message("Plot.Msg.Building", name);
        }

        /// <summary>The vanilla object tool is active with a plot prefab.</summary>
        public bool IsPlacingPlots(out int2 size)
        {
            size = default;
            if (_toolSystem.activeTool != _objectTool || !(_objectTool.prefab is BuildingPrefab b) || b.GetComponent<ArchitectePlotMarker>() == null) return false;
            size = new int2(b.m_LotWidth, b.m_LotDepth);
            return true;
        }

        // ------------------------------------------------------------------ editor

        private void OnDraftEdited(BuildingConfig draft)
        {
            var plot = PlotSystem.EditingPlot;
            if (!PlotSystem.IsLivePlot(EntityManager, plot)) return;
            var p = EntityManager.GetComponentData<ArchitectePlot>(plot);
            if (draft.Width != p.Width || draft.Depth != p.Depth)
            {
                Mod.Log.Warn($"[Architecte] Plot editor: edited draft is {draft.Width}x{draft.Depth}, the plot {p.Width}x{p.Depth}; not written back");
                return;
            }
            _pending = draft;
            _pendingFrames = 0;
        }

        private void OnDraftReplaced()
        {
            FlushDraft();
            PlotSystem.StopEditing();
        }

        private void OnPanelClosed()
        {
            FlushDraft();
            PlotSystem.StopEditing();
        }

        /// <summary>Writes a pending edit to the plot being edited now.</summary>
        public void FlushDraft()
        {
            var draft = _pending;
            _pending = null;
            if (draft == null) return;
            var plot = PlotSystem.EditingPlot;
            if (PlotSystem.IsLivePlot(EntityManager, plot) && PlotSystem.SetDraft(EntityManager, plot, draft)) WriteBacks++;
        }

        /// <summary>The plot editor's "Close": keep the edits on the plot, end plot editing, close the panel.</summary>
        private void StopEditing()
        {
            FlushDraft();
            PlotSystem.StopEditing();
            _main.SetPanelOpen(false);
            Publish();
        }

        /// <summary>The plot editor's Build: the panel's draft (flushed by the UI first) is built on the plot. False
        /// when nothing was ordered.</summary>
        public bool BuildEditing()
        {
            var plot = PlotSystem.EditingPlot;
            if (!PlotSystem.IsLivePlot(EntityManager, plot)) { Message("Plot.Msg.NoPlot", ""); return false; }
            if (_order != null) return false;
            FlushDraft();
            var draft = _main.CurrentDraft;
            PlotSystem.SetDraft(EntityManager, plot, draft); // a failed build keeps the latest edits on the plot
            return Track(PlotSystem.Build(EntityManager, plot, draft, "plot-editor"));
        }

        /// <summary>Place existing on the plot being edited: build that library design (same size) on it.</summary>
        public bool BuildDesign(string configId)
        {
            var plot = PlotSystem.EditingPlot;
            if (!PlotSystem.IsLivePlot(EntityManager, plot)) { Message("Plot.Msg.NoPlot", ""); return false; }
            if (_order != null) return false;
            FlushDraft();
            return Track(PlotSystem.BuildExisting(EntityManager, plot, configId, "plot-place-existing"));
        }

        private bool Track(LotOrder? order)
        {
            if (order == null) { Message("Plot.Msg.Failed", ""); Publish(); return false; }
            _order = order;
            _orderSpawned = false;
            LastOrder = order;
            var keepSpawned = order.OnSpawned;
            order.OnSpawned = o => { _orderSpawned = true; keepSpawned?.Invoke(o); };
            Message("Plot.Msg.Building", order.Name ?? "");
            Publish();
            return true;
        }

        private void WatchOrder()
        {
            if (_order == null) return;
            if (_orderSpawned)
            {
                Mod.Log.Info($"[Architecte] Plot editor: '{_order.Name}' built on the plot; closing the panel");
                Message("Plot.Msg.Built", _order.Name ?? "");
                _order = null;
                PlotSystem.StopEditing();
                _main.SetPanelOpen(false);
            }
            else if (_order.Problem != null)
            {
                Message("Plot.Msg.BuildFailed", _order.Problem);
                _order = null;
            }
        }

        // ------------------------------------------------------------------ update

        protected override void OnUpdate()
        {
            ServeRequest();
            var placing = IsPlacingPlots(out var placingSize);
            if (placing) _placingSize = placingSize;
            // Ctrl / Alt + wheel resize plain plots while placing (Place existing has the design's size).
            var resizable = placing && _placeId == "";
            PlotSizeInput.SetEnabled(resizable);
            if (resizable)
            {
                var step = PlotSizeInput.Read();
                if (step.Any) Resize(step.Width, step.Depth);
                else if (_resizeTarget.x > 0 && ++_resizeQuiet >= ResizeSettleFrames) Pick(_resizeTarget.x, _resizeTarget.y);
            }
            else _resizeTarget = default;
            // A plot was placed by the plot flow's object tool: Place existing builds the design on it and keeps placing;
            // otherwise stop placing and open it in the editor.
            if (placing && PlotSystem.PlacedCount != _seenPlaced && _placeId != "") BuildPlacedAsDesign();
            else if (placing && PlotSystem.PlacedCount != _seenPlaced && OpenPlaced())
            {
                placing = false;
                _wasPlacing = false;
            }
            _seenPlaced = PlotSystem.PlacedCount;
            // Escape in the object tool (object tool → default tool) returns to the picker.
            // Place existing ends instead: the player was placing copies of one design.
            if (_wasPlacing && !placing && _placeId != "" && _request.x <= 0)
            {
                Mod.Log.Info($"[Architecte] Place existing: placing '{_placeName}' ended");
                ClearPlaceDesign();
            }
            else if (_wasPlacing && !placing && _toolSystem.activeTool == _defaultTool && !_suppressReturn && _request.x <= 0)
            {
                Mod.Log.Info("[Architecte] Plot picker: placing ended with the default tool; back to the size picker");
                _picker.Open(keepServiceType: true);
            }
            _wasPlacing = placing;
            _suppressReturn = false;
            // The picker was closed while its prefab was being prepared: drop the request (a resize while placing
            // keeps it: the object tool swaps to the new size when it is ready).
            if (_request.x > 0 && _toolSystem.activeTool != _picker && !placing) _request = default;

            var flow = _toolSystem.activeTool == _picker ? (_request.x > 0 ? PlotFlow.Preparing : PlotFlow.Picking) : placing ? PlotFlow.Placing : PlotFlow.Closed;
            Flow = flow;
            // The toolbar remembers the last tile of a category / the last category of a menu and re-selects it when
            // the menu is opened again: forget ours while the picker isn't open (a few frames after it closes).
            if (flow == PlotFlow.Picking || flow == PlotFlow.Preparing) _forgetFrames = 30;
            else if (_forgetFrames > 0) { _forgetFrames--; ToolbarCleanup.ForgetPlotSelection(World); ToolbarCleanup.ForgetShortcutSelection(World); }
            // The picker was (re)opened: plots placed from it are growable, or a service of the tile's type.
            if (_picker.OpenSerial != _seenOpen) { _seenOpen = _picker.OpenSerial; PlotSystem.NextServiceType = _picker.ServiceType; }
            // The flow ended (picker closed / placing done): later plots are growable again.
            if (flow == PlotFlow.Closed && _lastFlow != PlotFlow.Closed) PlotSystem.NextServiceType = "";
            _lastFlow = flow;

            if (_pending != null && ++_pendingFrames >= WriteBackFrames) FlushDraft();
            if (PlotSystem.EditingPlot != Entity.Null && !PlotSystem.IsLivePlot(EntityManager, PlotSystem.EditingPlot) && _order == null) PlotSystem.StopEditing();
            WatchOrder();
            Publish();
            base.OnUpdate();
        }

        /// <summary>Pushes the state to the UI when it changed.</summary>
        public void Publish()
        {
            var plot = PlotSystem.EditingPlot;
            var editingLive = PlotSystem.IsLivePlot(EntityManager, plot);
            var p = editingLive ? EntityManager.GetComponentData<ArchitectePlot>(plot) : default;
            // While placing, a size being prepared (wheel / grid) is shown as the size.
            var resizing = Flow == PlotFlow.Placing && (_resizeTarget.x > 0 || _request.x > 0);
            var shown = Flow == PlotFlow.Preparing ? _request
                : Flow == PlotFlow.Placing && _resizeTarget.x > 0 ? _resizeTarget
                : Flow == PlotFlow.Placing && _request.x > 0 ? _request
                : _placingSize;
            var dto = new PlotToolDto
            {
                Flow = (int)Flow,
                Width = shown.x,
                Depth = shown.y,
                Resizing = resizing,
                LastWidth = s_LastSize.x,
                LastDepth = s_LastSize.y,
                MaxWidth = PlotPrefabFactory.MaxWidth,
                MaxDepth = PlotPrefabFactory.MaxDepth,
                Placed = Math.Max(0, PlotSystem.PlacedCount - _placedAtStart),
                Editing = editingLive || _order != null,
                EditWidth = editingLive ? p.Width : _order?.Width ?? 0,
                EditDepth = editingLive ? p.Depth : _order?.Depth ?? 0,
                Building = _order != null,
                BuildingName = _order?.Name ?? "",
                MessageKey = _messageKey,
                MessageDetail = _messageDetail,
                MessageSeq = _messageSeq,
                PlaceId = _placeId,
                PlaceName = _placeName,
                PlaceThumb = _placeId == "" ? "" : Assets.DesignThumbnails.CardUrl(_placeId),
                ServiceType = _picker.IsOpen || Flow == PlotFlow.Placing ? PlotSystem.NextServiceType : "",
            };
            var key = $"{dto.Flow}|{dto.Width}|{dto.Depth}|{dto.LastWidth}|{dto.LastDepth}|{dto.Placed}|{dto.Editing}|{dto.EditWidth}|{dto.EditDepth}|{dto.Building}|{dto.BuildingName}|{dto.MessageSeq}|{dto.PlaceId}|{dto.ServiceType}|{dto.Resizing}";
            if (key == _lastKey) return;
            _lastKey = key;
            _state.Value = dto;
        }

        private void Message(string key, string detail)
        {
            _messageKey = key;
            _messageDetail = detail ?? "";
            _messageSeq++;
        }

        private static void Guard(Action a)
        {
            try { a(); }
            catch (Exception e) { Mod.Log.Warn($"[Architecte] Plot UI action failed: {e}"); }
        }
    }
}
