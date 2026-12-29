using System;
using System.Collections.Generic;
using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Placement;
using Architecte.Mod.Library;
using Colossal.Mathematics;
using Game.Common;
using Game.Prefabs;
using Game.Rendering;
using Game.Tools;
using Game.Zones;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace Architecte.Mod.Systems.Placement
{
    public enum BuildToolPhase
    {
        Off = 0,
        /// <summary>Hovering / dragging along a road frontage (zoned or not).</summary>
        Picking = 1,
        /// <summary>New building: the lot is locked and the panel is the editor for it.</summary>
        Editing = 2,
        /// <summary>Build pressed: saving / registering / waiting for the prefab, then spawning.</summary>
        Building = 3,
    }

    public enum BuildToolMode
    {
        /// <summary>Drag a lot, design a unique building for it, build.</summary>
        New = 0,
        /// <summary>Place copies of a saved design: the lot is the design's size, a click builds.</summary>
        Place = 1,
    }

    /// <summary>Architecte's lot tool. No zoning needed: blocks exist along every zonable road even when unzoned,
    /// and building zones the lot cells for the building (<see cref="LotSpawnSystem"/>).
    ///
    /// New building: hover a road frontage to see a lot of the last used width and <see cref="LotDepth"/> rows,
    /// green when free, yellow when growables stand on it (they'll be replaced), red when it can't be built on
    /// (blocked roadside cells – water, steep slope, a network –, the block is too shallow, or a non-growable is in
    /// the way). Press and drag: along the road sets the width (1–16 cells), away from the road the depth (whole 8 m
    /// rows, 1 up to the block's depth, at most 6; only once the cursor leaves the row it was pressed on, so a drag
    /// straight along the road keeps the stepper's depth). The road side stays the anchor. Release locks the lot
    /// (Editing) and the panel becomes its editor; the dragged depth stays the stepper's depth. <see cref="BuildNew"/> then saves, registers, zones and spawns (Building), and the
    /// tool returns to Picking for the next one.
    ///
    /// Place existing: the lot is fixed to the chosen design's size; a click builds a copy, the tool stays on.
    ///
    /// Right-click / cancel steps back: drag → Picking (the depth from before the drag comes back), Editing → Picking, Picking → tool off.
    /// Snapping: lots start at the road (row 0) and cover whole 8 m cells; rotation is the block's (facing the
    /// road), like ZoneSpawnSystem.</summary>
    public partial class BuildInCityToolSystem : ToolBaseSystem
    {
        public const string ToolId = "ArchitecteBuildInCity";
        public const int DefaultLotDepth = 4;
        public override string toolID => ToolId;
        // No prefab while active: ToolbarUISystem then clears its selection (the service menu closes, our panel shows).
        public override PrefabBase GetPrefab() => null;

        /// <summary>Toolbar shortcut tiles (<see cref="Prefabs.ArchitecteShortcutPrefab"/>): ToolSystem.ActivatePrefabTool
        /// offers the tile to every tool; only this one accepts it. Switches to New building (picking) and asks the UI
        /// (<see cref="ShortcutSerial"/>) to open the panel with that service type preselected.</summary>
        public override bool TrySetPrefab(PrefabBase prefab)
        {
            if (!(prefab is Prefabs.ArchitecteShortcutPrefab tile) || prefab is Prefabs.ArchitectePlotTile) return false; // plot tile: PlotPickerToolSystem
            ShortcutServiceType = tile.m_ServiceType ?? "";
            ShortcutSerial++;
            if (Mode != BuildToolMode.New) { Mode = BuildToolMode.New; ClearLot(); }
            if (Phase == BuildToolPhase.Editing) { ClearLot(); SetPhase(BuildToolPhase.Picking); }
            Version++;
            Mod.Log.Info($"[Architecte] Shortcut tile '{tile.name}': New building with service type '{ShortcutServiceType}'");
            return true;
        }

        /// <summary>Bumps each time a shortcut tile selected this tool; <see cref="ShortcutServiceType"/> is its type.</summary>
        public int ShortcutSerial { get; private set; }
        public string ShortcutServiceType { get; private set; } = "";

        private OverlayRenderSystem m_Overlay;

        public BuildToolPhase Phase { get; private set; } = BuildToolPhase.Off;
        public BuildToolMode Mode { get; private set; } = BuildToolMode.New;
        /// <summary>Hovered lot while picking; the locked lot while editing / building. Null = nothing under the cursor.</summary>
        public PickedLot Lot { get; private set; }
        /// <summary>Bumps whenever anything the panel shows changes.</summary>
        public int Version { get; private set; }
        /// <summary>Bumps every time a lot is locked for a new building (the UI presets a fresh draft for it).</summary>
        public int LockSerial { get; private set; }
        /// <summary>Last result message for the panel (localization key suffix + detail); Seq bumps per message.</summary>
        public string MessageKey { get; private set; } = "";
        public string MessageDetail { get; private set; } = "";
        public int MessageSeq { get; private set; }
        /// <summary>New building: lot depth in cells from the road (1–6).</summary>
        public int LotDepth { get; private set; } = DefaultLotDepth;
        /// <summary>Place mode: the design being placed.</summary>
        public string PlaceConfigId { get; private set; } = "";
        public string PlaceName { get; private set; } = "";
        public int PlaceWidth { get; private set; }
        public int PlaceDepth { get; private set; }
        /// <summary>Name of the design being built (Building phase).</summary>
        public string BuildingName { get; private set; } = "";

        private int m_PreferredWidth = 2;
        private bool m_Dragging;
        private Entity m_AnchorBlock;
        private int m_AnchorX;
        private int m_AnchorRow;
        private int m_DepthBeforeDrag;
        private bool m_DepthEngaged;
        private (Entity block, int x0, int w, int d) m_LastKey;
        private int m_Frame;
        private LotOrder m_PendingOrder;
        // AutoTest uiTour: a scripted hover replaces the mouse while picking (off in normal play).
        private bool m_Scripted;
        private Entity m_ScriptBlock;
        private int m_ScriptX0, m_ScriptW;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Overlay = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
            Mod.Log.Info("[Architecte] Build-in-city tool created");
        }

        // ------------------------------------------------------------------ activation (from the UI system)

        /// <summary>Activates the tool in its current mode.</summary>
        public void Activate()
        {
            if (m_ToolSystem.activeTool != this) m_ToolSystem.activeTool = this;
        }

        /// <summary>"New building": activate, picking a lot for a unique design.</summary>
        public void ActivateNew()
        {
            if (Mode != BuildToolMode.New) { Mode = BuildToolMode.New; ClearLot(); Version++; }
            if (Phase == BuildToolPhase.Off) Activate();
        }

        /// <summary>"Place existing": activate with the lot fixed to this saved design's size.</summary>
        public bool ActivatePlace(string configId)
        {
            var cfg = DesignLibrary.Instance?.Get(configId);
            if (cfg == null) { SetMessage("Build.Msg.NotFound", configId); return false; }
            if (cfg.IsService)
            {
                // Service designs are placed with the vanilla object tool (cost, snapping, relocation, refunds).
                var svc = Prefabs.PrefabRegistry.ServiceFor(cfg.Id);
                var prefab = svc?.Levels[0];
                if (prefab == null) { SetMessage("Build.Msg.Failed", $"{cfg.Name}: not registered"); return false; }
                var ok = m_ToolSystem.ActivatePrefabTool(prefab);
                Mod.Log.Info($"[Architecte] Place existing: service design '{cfg.Name}' -> vanilla tool ({(ok ? "active: " + m_ToolSystem.activeTool?.toolID : "rejected")})");
                if (ok) SetMessage("Build.Msg.VanillaTool", cfg.Name ?? "");
                else SetMessage("Build.Msg.Failed", $"{cfg.Name}: the object tool rejected the prefab");
                return ok;
            }
            Mode = BuildToolMode.Place;
            PlaceConfigId = cfg.Id;
            PlaceName = cfg.Name ?? "";
            PlaceWidth = cfg.Width;
            PlaceDepth = cfg.Depth;
            ClearLot();
            if (Phase == BuildToolPhase.Editing) SetPhase(BuildToolPhase.Picking);
            Version++;
            Activate();
            return true;
        }

        public void Deactivate()
        {
            if (m_ToolSystem.activeTool == this) m_ToolSystem.activeTool = m_DefaultToolSystem;
        }

        /// <summary>"Change lot": Editing → Picking (the draft stays; it is resized to the next lot).</summary>
        public void BackToPicking()
        {
            if (Phase == BuildToolPhase.Editing) { ClearLot(); SetPhase(BuildToolPhase.Picking); }
        }

        /// <summary>New building: a press-drag is marking the lot.</summary>
        public bool Dragging => m_Dragging;

        public void SetLotDepth(int depth)
        {
            depth = LotPicker.ClampDepth(depth);
            if (depth == LotDepth) return;
            LotDepth = depth;
            m_LastKey = default;
            Version++;
        }

        protected override void OnStartRunning()
        {
            base.OnStartRunning();
            requireZones = true; // show the zone grid, as the zone tool does
            m_Dragging = false;
            ClearLot();
            SetMessage("", "");
            // A build still waiting for its prefab keeps its phase (the tool was switched away and back).
            if (Phase != BuildToolPhase.Building) SetPhase(BuildToolPhase.Picking);
            Mod.Log.Info($"[Architecte] Build-in-city tool active ({Mode})");
        }

        protected override void OnStopRunning()
        {
            m_Dragging = false;
            ClearLot();
            if (Phase != BuildToolPhase.Building) SetPhase(BuildToolPhase.Off);
            base.OnStopRunning();
        }

        public override void InitializeRaycast()
        {
            base.InitializeRaycast();
            m_ToolRaycastSystem.typeMask = TypeMask.Terrain | TypeMask.Zones;
            m_ToolRaycastSystem.collisionMask = CollisionMask.OnGround | CollisionMask.Overground;
        }

        private void ClearLot()
        {
            if (Lot != null) Version++;
            Lot = null;
            m_LastKey = default;
        }

        // ------------------------------------------------------------------ update

        private int TargetDepth => Mode == BuildToolMode.Place ? PlaceDepth : LotDepth;

        protected override JobHandle OnUpdate(JobHandle inputDeps)
        {
            m_Frame++;
            applyAction.shouldBeEnabled = true;
            cancelAction.shouldBeEnabled = true;

            if (cancelAction.WasPressedThisFrame())
            {
                if (m_Dragging) { m_Dragging = false; SetLotDepth(m_DepthBeforeDrag); m_LastKey = default; Version++; }
                else if (Phase == BuildToolPhase.Editing) BackToPicking();
                else if (Phase == BuildToolPhase.Picking) { Deactivate(); return inputDeps; }
            }

            if (Phase == BuildToolPhase.Editing || Phase == BuildToolPhase.Building)
            {
                // The locked lot stays highlighted (re-checked now and then); world clicks don't move it.
                if (Phase == BuildToolPhase.Editing && Lot != null && (m_Frame % 30) == 0) Refresh(Lot.Block, Lot.Selection.X0, Lot.Selection.Width, Lot.Selection.Depth, force: true);
                Draw(inputDeps, locked: true);
                return inputDeps;
            }

            if (m_Scripted)
            {
                // AutoTest uiTour: the hovered lot is fixed by the harness; the mouse and clicks are ignored.
                m_Dragging = false;
                if (m_ScriptBlock != Entity.Null && EntityManager.Exists(m_ScriptBlock)) Refresh(m_ScriptBlock, m_ScriptX0, m_ScriptW, TargetDepth, force: (m_Frame % 30) == 0);
                else if (Lot != null) ClearLot();
                Draw(inputDeps, locked: false);
                return inputDeps;
            }

            if (m_Dragging && Mode != BuildToolMode.New) { m_Dragging = false; Version++; }
            if (m_Dragging)
            {
                // The drag stays on the anchor's block; the cursor is projected into its cell frame, so it keeps
                // working past the block's ends, over the road or behind the block (it just clamps).
                if (!LotAnalyzer.TryReadGrid(EntityManager, m_AnchorBlock, out var ab, out _)) { m_Dragging = false; ClearLot(); }
                else if (GetCursor(out var cursor))
                {
                    var r = DragLot(ab, m_AnchorX, m_AnchorRow, cursor, m_PreferredWidth, m_DepthBeforeDrag, ref m_DepthEngaged);
                    if (r.depth != LotDepth) { LotDepth = r.depth; Version++; } // the stepper follows the drag
                    Refresh(m_AnchorBlock, r.x0, r.width, r.depth, force: (m_Frame % 30) == 0);
                }
            }
            else if (GetCell(out var block, out var cellX, out var cellY))
            {
                var bw = LotAnalyzer.TryReadGrid(EntityManager, block, out var b, out _) ? b.m_Size.x : 1;
                (int x0, int width) span;
                if (Mode == BuildToolMode.Place)
                {
                    // Fixed size: the hovered cell is the lot's middle column (like placing an asset).
                    span = LotPicker.HoverSpan(bw, cellX - (PlaceWidth - 1) / 2, PlaceWidth);
                    if (applyAction.WasPressedThisFrame()) { Refresh(block, span.x0, span.width, PlaceDepth, force: true); Place(); }
                }
                else
                {
                    if (applyAction.WasPressedThisFrame())
                    {
                        m_Dragging = true;
                        m_AnchorBlock = block;
                        m_AnchorX = cellX;
                        m_AnchorRow = cellY;
                        m_DepthBeforeDrag = LotDepth;
                        m_DepthEngaged = false;
                        Version++;
                    }
                    // A plain click (no drag) keeps the hover width rather than collapsing to 1 cell.
                    span = LotPicker.HoverSpan(bw, cellX, m_PreferredWidth);
                }
                Refresh(block, span.x0, span.width, TargetDepth, force: (m_Frame % 30) == 0);
            }
            else if (Lot != null) ClearLot();

            if (m_Dragging && applyAction.WasReleasedThisFrame())
            {
                m_Dragging = false;
                Version++;
                if (Lot != null && Lot.Selection.CanBuild) Lock("");
                else if (Lot != null) SetMessage("Build.Msg.CantBuild", Lot.Selection.Status.ToString());
            }

            Draw(inputDeps, locked: false);
            return inputDeps;
        }

        private bool GetCell(out Entity block, out int cellX, out int cellY)
        {
            block = Entity.Null;
            cellX = -1;
            cellY = -1;
            if (!GetRaycastResult(out Entity e, out Game.Common.RaycastHit hit)) return false;
            if (e == Entity.Null || !EntityManager.HasComponent<Block>(e) || hit.m_CellIndex.x < 0 || hit.m_CellIndex.y < 0) return false;
            block = e;
            cellX = hit.m_CellIndex.x;
            cellY = hit.m_CellIndex.y;
            return true;
        }

        /// <summary>Where the cursor hits the ground or a zone cell (any block), for the drag projection.</summary>
        private bool GetCursor(out float3 position)
        {
            position = default;
            if (!GetRaycastResult(out Entity _, out Game.Common.RaycastHit hit)) return false;
            position = hit.m_HitPosition;
            return true;
        }

        /// <summary>The cell of <paramref name="block"/> a world position falls in, unclamped (may be outside the
        /// block: negative y = over the road). Axes come from the block's own cell centres (ZoneUtils), so they match
        /// the raycast's cell indices and LotGrid.</summary>
        public static int2 CellAt(Block block, float3 position)
        {
            var c00 = ZoneUtils.GetCellPosition(block, new int2(0, 0)).xz;
            var ax = math.normalizesafe(ZoneUtils.GetCellPosition(block, new int2(1, 0)).xz - c00);
            var ay = math.normalizesafe(ZoneUtils.GetCellPosition(block, new int2(0, 1)).xz - c00);
            var d = position.xz - c00;
            return new int2(LotPicker.CellFromOffset(math.dot(d, ax)), LotPicker.CellFromOffset(math.dot(d, ay)));
        }

        /// <summary>The drag's lot on the anchor block for a cursor position: <see cref="LotPicker.DragRect"/> on the
        /// projected cell (public for the AutoTest harness, which checks the projection on real blocks).</summary>
        public static (int x0, int width, int depth) DragLot(Block block, int anchorX, int anchorRow, float3 cursor, int preferredWidth, int fallbackDepth, ref bool engaged)
        {
            var cell = CellAt(block, cursor);
            return LotPicker.DragRect(block.m_Size.x, block.m_Size.y, anchorX, anchorRow, cell.x, cell.y, preferredWidth, fallbackDepth, ref engaged);
        }

        private void Refresh(Entity block, int x0, int w, int d, bool force)
        {
            var key = (block, x0, w, d);
            if (!force && key.Equals(m_LastKey) && Lot != null) return;
            m_LastKey = key;
            var old = Lot;
            Lot = LotAnalyzer.PickSite(EntityManager, block, x0, w, d);
            if (Lot != null && Mode == BuildToolMode.Place && w < PlaceWidth) Lot.Selection.Status = LotStatus.TooNarrow;
            // Periodic re-checks only republish when something visible changed.
            if (old == null || Lot == null || old.Block != Lot.Block || !old.Selection.Equals(Lot.Selection) || old.Growables.Count != Lot.Growables.Count || old.Others != Lot.Others || old.Zone != Lot.Zone)
                Version++;
        }

        private void Lock(string how)
        {
            m_PreferredWidth = Lot.Selection.Width;
            SetMessage("", "");
            LockSerial++;
            SetPhase(BuildToolPhase.Editing);
            Mod.Log.Info($"[Architecte] Build in city: lot locked{how} {Describe(Lot)}");
        }

        private void SetPhase(BuildToolPhase p)
        {
            if (Phase == p) return;
            Phase = p;
            Version++;
        }

        private void SetMessage(string key, string detail)
        {
            MessageKey = key;
            MessageDetail = detail ?? "";
            MessageSeq++;
            Version++;
        }

        /// <summary>Choose a lot without the mouse, exactly as a drag release on it would (AutoTest harness): the
        /// same PickSite, then the Editing phase. Depth: the tool's lot depth (or <paramref name="depth"/>).
        /// Returns false (lot stays unchosen) when it can't be built on.</summary>
        public bool ChooseLot(Entity block, int anchorX, int x0, int width, int depth = 0)
        {
            m_Dragging = false;
            if (Mode != BuildToolMode.New) { Mode = BuildToolMode.New; Version++; }
            if (depth > 0) SetLotDepth(depth);
            Refresh(block, x0, width, LotDepth, force: true);
            if (Lot == null || !Lot.Selection.CanBuild)
            {
                SetMessage("Build.Msg.CantBuild", Lot?.Selection.Status.ToString() ?? "gone");
                return false;
            }
            Lock(" (scripted)");
            return true;
        }

        /// <summary>AutoTest uiTour: while picking, show this lot as hovered instead of the one under the mouse
        /// (<paramref name="block"/> Null = no lot at all, whatever the mouse is over).</summary>
        public void SetScriptedHover(Entity block, int x0, int width)
        {
            m_Scripted = true;
            m_ScriptBlock = block;
            m_ScriptX0 = x0;
            m_ScriptW = width;
            m_LastKey = default;
            if (block == Entity.Null) ClearLot();
        }

        /// <summary>AutoTest uiTour: back to the mouse.</summary>
        public void ClearScriptedHover()
        {
            m_Scripted = false;
            m_LastKey = default;
        }

        public static string Describe(PickedLot l) => l == null ? "none"
            : $"block {l.Block.Index}:{l.Block.Version} {l.Selection} zone '{l.Zone?.Name ?? "-"}' growables {l.Growables.Count} others {l.Others}";

        // ------------------------------------------------------------------ build

        /// <summary>"Build" for a new unique building: <paramref name="stored"/> is the design just saved under a
        /// new id (its size is the locked lot's). Waits for its registration, zones the lot, spawns it.</summary>
        public bool BuildNew(BuildingConfig stored)
        {
            if (Phase != BuildToolPhase.Editing || Lot == null) { SetMessage("Build.Msg.NoLot", ""); return false; }
            if (stored == null) { SetMessage("Build.Msg.NotFound", ""); return false; }
            if (stored.Width != Lot.Selection.Width || stored.Depth != Lot.Selection.Depth)
            {
                SetMessage("Build.Msg.NoFit", $"{stored.Width}x{stored.Depth} ≠ {Lot.Selection.Width}x{Lot.Selection.Depth}");
                return false;
            }
            return Order(stored, Lot.Block, Lot.Selection.X0, Lot.Selection.Width, Lot.Selection.Depth, Lot.Zone?.Name, "tool", toBuilding: true);
        }

        /// <summary>Builds a saved design on the locked lot (AutoTest harness and older callers). The lot is
        /// re-checked at the design's depth; its width must match.</summary>
        public bool BuildDesign(string configId)
        {
            if (Phase != BuildToolPhase.Editing || Lot == null) { SetMessage("Build.Msg.NoLot", ""); return false; }
            var cfg = DesignLibrary.Instance?.Get(configId);
            if (cfg == null) { SetMessage("Build.Msg.NotFound", configId); return false; }
            if (cfg.Width != Lot.Selection.Width) { SetMessage("Build.Msg.NoFit", LotFit.WrongWidth.ToString()); return false; }
            var lot = LotAnalyzer.PickSite(EntityManager, Lot.Block, Lot.Selection.X0, cfg.Width, cfg.Depth);
            if (lot == null || !lot.Selection.CanBuild) { SetMessage("Build.Msg.CantBuild", lot?.Selection.Status.ToString() ?? "gone"); return false; }
            return Order(cfg, lot.Block, lot.Selection.X0, cfg.Width, cfg.Depth, lot.Zone?.Name, "tool", toBuilding: true);
        }

        /// <summary>Place mode click: a copy of the chosen design on the hovered lot; the tool stays on.</summary>
        private void Place()
        {
            if (Lot == null || !Lot.Selection.CanBuild) { if (Lot != null) SetMessage("Build.Msg.CantBuild", Lot.Selection.Status.ToString()); return; }
            var cfg = DesignLibrary.Instance?.Get(PlaceConfigId);
            if (cfg == null) { SetMessage("Build.Msg.NotFound", PlaceName); return; }
            Order(cfg, Lot.Block, Lot.Selection.X0, Lot.Selection.Width, Lot.Selection.Depth, Lot.Zone?.Name, "place", toBuilding: false);
        }

        private bool Order(BuildingConfig cfg, Entity block, int x0, int w, int d, string currentZone, string source, bool toBuilding)
        {
            var order = new LotOrder
            {
                ConfigId = cfg.Id,
                Name = cfg.Name ?? cfg.Id,
                Block = block,
                X0 = x0,
                Width = w,
                Depth = d,
                PreferZoneName = currentZone,
                ZoneLot = !cfg.IsService,      // service buildings never zone their lot
                Recheck = true,
                Construction = !cfg.IsService, // the vanilla object tool builds service buildings finished
                Seed = UnityEngine.Random.Range(int.MinValue, int.MaxValue),
                Source = source,
            };
            order.OnSpawned = o => OnOrderDone(o, null);
            order.OnFailed = (o, problem) => OnOrderDone(o, problem);
            LotSpawnSystem.Enqueue(order);
            Mod.Log.Info($"[Architecte] Build in city: '{order.Name}' ({cfg.Id}, {cfg.Zone}/{cfg.Density} {w}x{d}) ordered on block {block.Index}:{block.Version} x{x0}+{w} depth {d}; current zone '{currentZone ?? "-"}'");
            if (toBuilding)
            {
                m_PendingOrder = order;
                BuildingName = order.Name;
                SetMessage("", "");
                SetPhase(BuildToolPhase.Building);
            }
            else SetMessage("Build.Msg.Placing", order.Name);
            return true;
        }

        private void OnOrderDone(LotOrder o, string problem)
        {
            if (problem == null) SetMessage("Build.Msg.Built", o.Name);
            else SetMessage("Build.Msg.Failed", $"{o.Name}: {problem}");
            if (o != m_PendingOrder) return;
            m_PendingOrder = null;
            BuildingName = "";
            ClearLot();
            // Back to picking the next lot (or off, if the tool was closed while building).
            SetPhase(m_ToolSystem.activeTool == this ? BuildToolPhase.Picking : BuildToolPhase.Off);
        }

        // ------------------------------------------------------------------ overlay

        private static readonly Color Green = new Color(0.25f, 0.95f, 0.4f, 1f);
        private static readonly Color Yellow = new Color(1f, 0.8f, 0.15f, 1f);
        private static readonly Color Red = new Color(1f, 0.25f, 0.2f, 1f);
        private static readonly Color Locked = new Color(0.35f, 0.7f, 1f, 1f);

        private void Draw(JobHandle inputDeps, bool locked)
        {
            var lot = Lot;
            if (lot == null || !EntityManager.Exists(lot.Block) || !EntityManager.HasComponent<Block>(lot.Block)) return;
            var block = EntityManager.GetComponentData<Block>(lot.Block);
            var s = lot.Selection;
            // Red lots show what's available (the requested depth may not fit); others the lot itself.
            var depth = math.max(1, s.CanBuild ? s.Depth : math.max(s.AvailableDepth, s.Depth));
            var color = locked ? Locked : s.Status == LotStatus.Ok ? Green : s.Status == LotStatus.Replace ? Yellow : Red;
            if (locked && s.Status == LotStatus.Replace) color = Yellow;
            var fill = color;
            fill.a = locked ? 0.35f : 0.22f;

            var buffer = m_Overlay.GetBuffer(out var deps);
            JobHandle.CombineDependencies(inputDeps, deps).Complete(); // drawing on the main thread
            LotSpawner.LotFrame(block, s.X0, s.Width, depth, out var c, out var fwd, out var right);
            var f3 = new float3(fwd.x, 0, fwd.y);
            var r3 = new float3(right.x, 0, right.y);
            var halfD = depth * 4f;
            var halfW = s.Width * 4f;
            // Filled lot: one wide straight segment from the back edge to the road edge.
            buffer.DrawLine(color, fill, 0.6f, OverlayRenderSystem.StyleFlags.Projected, new Line3.Segment(c - f3 * halfD, c + f3 * halfD), s.Width * 8f, default);
            // Cell grid inside the lot (8 m).
            var grid = color;
            grid.a = 0.6f;
            for (var i = 1; i < s.Width; i++)
            {
                var off = r3 * (-halfW + i * 8f);
                buffer.DrawLine(grid, grid, 0f, OverlayRenderSystem.StyleFlags.Projected, new Line3.Segment(c + off - f3 * halfD, c + off + f3 * halfD), 0.25f, default);
            }
            for (var j = 1; j < depth; j++)
            {
                var off = f3 * (-halfD + j * 8f);
                buffer.DrawLine(grid, grid, 0f, OverlayRenderSystem.StyleFlags.Projected, new Line3.Segment(c + off - r3 * halfW, c + off + r3 * halfW), 0.25f, default);
            }
            // Road edge marker (the side the building will face).
            buffer.DrawLine(color, color, 0f, OverlayRenderSystem.StyleFlags.Projected, new Line3.Segment(c + f3 * halfD - r3 * halfW, c + f3 * halfD + r3 * halfW), 1.2f, default);
        }
    }
}
