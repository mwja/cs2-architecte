using System;
using System.Collections.Generic;
using System.Linq;
using Architecte.Core.Placement;
using Architecte.Mod.Library;
using Architecte.Mod.Prefabs;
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
        /// <summary>Hovering / dragging along a zoned road frontage.</summary>
        Picking = 1,
        /// <summary>A lot is chosen; the panel shows the design picker.</summary>
        Choosing = 2,
    }

    /// <summary>"Build in city": pick a lot on a zone block, then build exactly one chosen design on it.
    ///
    /// Usage: hover a zoned cell. A lot of the last used width (2 at first) is shown from that column back to the
    /// zoned depth, green when free, yellow when growables stand on it (they'll be replaced), red when it can't
    /// be built on (unzoned / mixed zones, a zone Architecte doesn't build for, or a non-growable in the way).
    /// Click to choose it, or press and drag along the road to set the width (1–8 cells). The panel then lists
    /// the saved designs that fit (exact width, not deeper than the zoned depth, under the height limit). Picking
    /// one spawns its L1 prefab through <see cref="LotSpawnSystem"/>. Right-click / cancel steps back
    /// (drag → picking → tool off).
    ///
    /// Snapping: the lot always starts at the road (row 0) and covers whole cells. Rotation is the block's
    /// (facing the road), like ZoneSpawnSystem.</summary>
    public partial class BuildInCityToolSystem : ToolBaseSystem
    {
        public const string ToolId = "ArchitecteBuildInCity";
        public override string toolID => ToolId;
        public override PrefabBase GetPrefab() => null;
        public override bool TrySetPrefab(PrefabBase prefab) => false;

        private OverlayRenderSystem m_Overlay;

        public BuildToolPhase Phase { get; private set; } = BuildToolPhase.Off;
        /// <summary>Hovered lot while picking; the chosen lot while choosing. Null = nothing under the cursor.</summary>
        public PickedLot Lot { get; private set; }
        /// <summary>Bumps whenever Phase or Lot changes (the UI system republishes then).</summary>
        public int Version { get; private set; }
        /// <summary>Last result message for the panel (localization key suffix + detail).</summary>
        public string MessageKey { get; private set; } = "";
        public string MessageDetail { get; private set; } = "";

        private int m_PreferredWidth = 2;
        private bool m_Dragging;
        private Entity m_AnchorBlock;
        private int m_AnchorX;
        private (Entity block, int anchor, int x0, int w) m_LastKey;
        private int m_Frame;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Overlay = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
            Mod.Log.Info("[Architecte] Build-in-city tool created");
        }

        // ------------------------------------------------------------------ activation (from the UI system)

        public void Activate()
        {
            if (m_ToolSystem.activeTool != this) m_ToolSystem.activeTool = this;
        }

        public void Deactivate()
        {
            if (m_ToolSystem.activeTool == this) m_ToolSystem.activeTool = m_DefaultToolSystem;
        }

        public void BackToPicking()
        {
            if (Phase == BuildToolPhase.Choosing) SetPhase(BuildToolPhase.Picking);
        }

        protected override void OnStartRunning()
        {
            base.OnStartRunning();
            requireZones = true;
            m_Dragging = false;
            Lot = null;
            m_LastKey = default;
            SetMessage("", "");
            SetPhase(BuildToolPhase.Picking);
            Mod.Log.Info("[Architecte] Build-in-city tool active");
        }

        protected override void OnStopRunning()
        {
            m_Dragging = false;
            Lot = null;
            SetPhase(BuildToolPhase.Off);
            base.OnStopRunning();
        }

        public override void InitializeRaycast()
        {
            base.InitializeRaycast();
            m_ToolRaycastSystem.typeMask = TypeMask.Terrain | TypeMask.Zones;
            m_ToolRaycastSystem.collisionMask = CollisionMask.OnGround | CollisionMask.Overground;
        }

        // ------------------------------------------------------------------ update

        protected override JobHandle OnUpdate(JobHandle inputDeps)
        {
            m_Frame++;
            applyAction.shouldBeEnabled = true;
            cancelAction.shouldBeEnabled = true;

            if (cancelAction.WasPressedThisFrame())
            {
                if (m_Dragging) { m_Dragging = false; m_LastKey = default; }
                else if (Phase == BuildToolPhase.Choosing) SetPhase(BuildToolPhase.Picking);
                else { Deactivate(); return inputDeps; }
            }

            var hit = GetCell(out var block, out var cellX);
            if (Phase == BuildToolPhase.Choosing)
            {
                // A new press in the world starts a new pick; otherwise keep the chosen lot (re-checked now and then).
                if (hit && applyAction.WasPressedThisFrame()) SetPhase(BuildToolPhase.Picking);
                else
                {
                    if (Lot != null && (m_Frame % 30) == 0) Refresh(Lot.Block, m_LastKey.anchor, Lot.Selection.X0, Lot.Selection.Width, force: true);
                    Draw(inputDeps);
                    return inputDeps;
                }
            }

            if (m_Dragging && block != m_AnchorBlock) hit = false; // dragging stays on the anchor's block
            if (hit)
            {
                if (!m_Dragging && applyAction.WasPressedThisFrame())
                {
                    m_Dragging = true;
                    m_AnchorBlock = block;
                    m_AnchorX = cellX;
                }
                var w = LotAnalyzer.TryReadGrid(EntityManager, block, out var b, out _) ? b.m_Size.x : 1;
                var span = m_Dragging ? LotPicker.DragSpan(w, m_AnchorX, cellX) : LotPicker.HoverSpan(w, cellX, m_PreferredWidth);
                // A plain click (no drag) keeps the hover width rather than collapsing to 1 cell.
                if (m_Dragging && cellX == m_AnchorX) span = LotPicker.HoverSpan(w, m_AnchorX, m_PreferredWidth);
                Refresh(block, m_Dragging ? m_AnchorX : cellX, span.x0, span.width, force: (m_Frame % 30) == 0);
            }
            else if (!m_Dragging && Lot != null)
            {
                Lot = null;
                m_LastKey = default;
                Version++;
            }

            if (m_Dragging && applyAction.WasReleasedThisFrame())
            {
                m_Dragging = false;
                if (Lot != null && Lot.Selection.CanBuild)
                {
                    m_PreferredWidth = Lot.Selection.Width;
                    SetMessage("", "");
                    SetPhase(BuildToolPhase.Choosing);
                    Mod.Log.Info($"[Architecte] Build in city: lot chosen {Describe(Lot)}");
                }
                else if (Lot != null) SetMessage("Build.Msg.CantBuild", Lot.Selection.Status.ToString());
            }

            Draw(inputDeps);
            return inputDeps;
        }

        private bool GetCell(out Entity block, out int cellX)
        {
            block = Entity.Null;
            cellX = -1;
            if (!GetRaycastResult(out Entity e, out Game.Common.RaycastHit hit)) return false;
            if (e == Entity.Null || !EntityManager.HasComponent<Block>(e) || hit.m_CellIndex.x < 0 || hit.m_CellIndex.y < 0) return false;
            block = e;
            cellX = hit.m_CellIndex.x;
            return true;
        }

        private void Refresh(Entity block, int anchor, int x0, int w, bool force)
        {
            var key = (block, anchor, x0, w);
            if (!force && key.Equals(m_LastKey) && Lot != null) return;
            m_LastKey = key;
            var old = Lot;
            Lot = LotAnalyzer.Pick(EntityManager, block, anchor, x0, w);
            // Periodic re-checks only republish when something visible changed.
            if (old == null || Lot == null || old.Block != Lot.Block || !old.Selection.Equals(Lot.Selection) || old.Growables.Count != Lot.Growables.Count || old.Others != Lot.Others || old.Zone != Lot.Zone)
                Version++;
        }

        private void SetPhase(BuildToolPhase p)
        {
            if (Phase == p) return;
            Phase = p;
            Version++;
        }

        private void SetMessage(string key, string detail)
        {
            if (MessageKey == key && MessageDetail == detail) return;
            MessageKey = key;
            MessageDetail = detail ?? "";
            Version++;
        }

        /// <summary>Choose a lot without the mouse, exactly as a click/drag release on it would (AutoTest harness):
        /// the same LotAnalyzer.Pick, then the Choosing phase. Returns false (lot stays unchosen) when it can't be built on.</summary>
        public bool ChooseLot(Entity block, int anchorX, int x0, int width)
        {
            m_Dragging = false;
            Refresh(block, anchorX, x0, width, force: true);
            if (Lot == null || !Lot.Selection.CanBuild)
            {
                SetMessage("Build.Msg.CantBuild", Lot?.Selection.Status.ToString() ?? "gone");
                return false;
            }
            m_PreferredWidth = Lot.Selection.Width;
            SetMessage("", "");
            SetPhase(BuildToolPhase.Choosing);
            Mod.Log.Info($"[Architecte] Build in city: lot chosen (scripted) {Describe(Lot)}");
            return true;
        }

        public static string Describe(PickedLot l) => l == null ? "none"
            : $"block {l.Block.Index}:{l.Block.Version} {l.Selection} zone '{l.Zone?.Name ?? "-"}' growables {l.Growables.Count} others {l.Others}";

        // ------------------------------------------------------------------ build

        /// <summary>Called by the UI system when a design card is picked. Returns false (and sets a message) when
        /// the lot or design no longer fits.</summary>
        public bool BuildDesign(string configId)
        {
            if (Phase != BuildToolPhase.Choosing || Lot == null) { SetMessage("Build.Msg.NoLot", ""); return false; }
            var lib = DesignLibrary.Instance;
            var cfg = lib?.Get(configId);
            if (cfg == null) { SetMessage("Build.Msg.NotFound", configId); return false; }
            var lot = LotAnalyzer.Pick(EntityManager, Lot.Block, m_LastKey.anchor, Lot.Selection.X0, Lot.Selection.Width);
            if (lot == null || !lot.Selection.CanBuild) { SetMessage("Build.Msg.CantBuild", lot?.Selection.Status.ToString() ?? "gone"); return false; }
            var cand = LotAnalyzer.Candidates(EntityManager, m_PrefabSystem, lot, new[] { cfg }).FirstOrDefault();
            if (cand == null) { SetMessage("Build.Msg.NotForZone", cfg.Name); return false; }
            if (cand.Fit != LotFit.Fits) { SetMessage("Build.Msg.NoFit", cand.Fit.ToString()); return false; }
            var b = EntityManager.GetComponentData<Block>(lot.Block);
            var depth = cfg.Depth;
            if (EntityManager.HasComponent<BuildingData>(cand.L1)) depth = EntityManager.GetComponentData<BuildingData>(cand.L1).m_LotSize.y;
            var growables = new List<Entity>();
            LotAnalyzer.FindBuildings(EntityManager, b, lot.Selection.X0, lot.Selection.Width, depth, growables, out var others);
            if (others > 0) { SetMessage("Build.Msg.CantBuild", LotStatus.Occupied.ToString()); return false; }
            var order = new LotOrder
            {
                Prefab = cand.L1,
                PrefabName = m_PrefabSystem.GetPrefabName(cand.L1),
                Block = lot.Block,
                X0 = lot.Selection.X0,
                Width = lot.Selection.Width,
                Depth = depth,
                Replace = growables,
                Construction = true,
                Seed = UnityEngine.Random.Range(int.MinValue, int.MaxValue),
                Source = "tool",
            };
            LotSpawnSystem.Enqueue(order);
            Mod.Log.Info($"[Architecte] Build in city: '{cfg.Name}' ({order.PrefabName}) ordered on {Describe(lot)}; replacing {growables.Count} growable(s)");
            SetMessage("Build.Msg.Built", cfg.Name);
            Lot = null;
            m_LastKey = default;
            SetPhase(BuildToolPhase.Picking);
            return true;
        }

        // ------------------------------------------------------------------ overlay

        private static readonly Color Green = new Color(0.25f, 0.95f, 0.4f, 1f);
        private static readonly Color Yellow = new Color(1f, 0.8f, 0.15f, 1f);
        private static readonly Color Red = new Color(1f, 0.25f, 0.2f, 1f);

        private void Draw(JobHandle inputDeps)
        {
            var lot = Lot;
            if (lot == null || !EntityManager.Exists(lot.Block) || !EntityManager.HasComponent<Block>(lot.Block)) return;
            var block = EntityManager.GetComponentData<Block>(lot.Block);
            var s = lot.Selection;
            var depth = math.max(1, s.AvailableDepth);
            var color = s.Status == LotStatus.Ok ? Green : s.Status == LotStatus.Replace ? Yellow : Red;
            var fill = color;
            fill.a = Phase == BuildToolPhase.Choosing ? 0.35f : 0.22f;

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
