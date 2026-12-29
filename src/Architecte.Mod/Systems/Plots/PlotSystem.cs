using System;
using System.Collections.Generic;
using Architecte.Core.Config;
using Architecte.Core.Layout;
using Architecte.Mod.Prefabs;
using Architecte.Mod.Systems.Placement;
using Colossal.Serialization.Entities;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace Architecte.Mod.Systems.Plots
{
    /// <summary>Architecte plots (lot-first Platter route, docs/PLATTER_PLAN.md):
    /// - a plot placed by the vanilla object tool gets its size and a fresh draft (W x D, clamped to what the core
    ///   generates today) the frame it is created;
    /// - a bulldozed plot drops its draft (a plot consumed by Build was already saved as a library design);
    /// - <see cref="Build"/> saves the plot's draft as a new design and orders it on the plot: LotSpawnSystem waits
    ///   for the registration, deletes the plot and creates the building at the plot's exact transform.
    /// Scheduled at ModificationEnd, where the frame's Created / Deleted tags are visible.</summary>
    public partial class PlotSystem : GameSystemBase
    {
        private EntityQuery m_NewPlots;
        private EntityQuery m_DeletedPlots;
        private PrefabSystem m_PrefabSystem;
        private static readonly HashSet<Entity> s_Consumed = new HashSet<Entity>();

        /// <summary>Total plots seen placed / removed this session (AutoTest).</summary>
        public static int PlacedCount, RemovedCount, BulldozedCount;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_NewPlots = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadWrite<ArchitectePlot>(), ComponentType.ReadOnly<Created>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            m_DeletedPlots = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<ArchitectePlot>(), ComponentType.ReadOnly<Deleted>() },
                None = new[] { ComponentType.ReadOnly<Temp>() },
            });
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            PlotDrafts.Clear(); // the deserializer refills it from the save's plots
            s_Consumed.Clear();
            EditingPlot = Entity.Null;
        }

        private static int2 s_ToolRequest;
        private int m_ToolWait;

        /// <summary>Dev trigger: activate the vanilla object tool with the W x D plot (created on first use; the tool
        /// is activated once its prefab entity is initialised, a frame or two later).</summary>
        public static void RequestPlotTool(int w, int d) => s_ToolRequest = new int2(w, d);

        private void ServeToolRequest()
        {
            if (!PlotPrefabFactory.IsValidSize(s_ToolRequest.x, s_ToolRequest.y)) { s_ToolRequest = default; return; }
            var prefab = PlotPrefabFactory.Request(s_ToolRequest.x, s_ToolRequest.y);
            if (prefab == null || !m_PrefabSystem.TryGetEntity(prefab, out var e) || !EntityManager.HasComponent<ObjectGeometryData>(e) || EntityManager.GetComponentData<ObjectGeometryData>(e).m_Size.y <= 0f)
            {
                if (++m_ToolWait > 300) { Mod.Log.Warn($"[Architecte] Plot tool: prefab '{prefab.name}' not initialised"); s_ToolRequest = default; m_ToolWait = 0; }
                return;
            }
            s_ToolRequest = default;
            m_ToolWait = 0;
            var ok = World.GetOrCreateSystemManaged<ToolSystem>().ActivatePrefabTool(prefab);
            Mod.Log.Info($"[Architecte] Plot tool: ActivatePrefabTool('{prefab.name}') -> {ok}");
        }

        protected override void OnUpdate()
        {
            if (s_ToolRequest.x > 0) ServeToolRequest();
            if (!m_NewPlots.IsEmptyIgnoreFilter) OnPlaced();
            if (!m_DeletedPlots.IsEmptyIgnoreFilter) OnRemoved();
        }

        private void OnPlaced()
        {
            using (var entities = m_NewPlots.ToEntityArray(Allocator.Temp))
                foreach (var e in entities)
                {
                    var plot = EntityManager.GetComponentData<ArchitectePlot>(e);
                    var prefab = EntityManager.GetComponentData<PrefabRef>(e).m_Prefab;
                    if (plot.Width <= 0 && PlotPrefabFactory.TryGetSize(EntityManager, prefab, out var size))
                    {
                        plot.Width = size.x;
                        plot.Depth = size.y;
                    }
                    var id = plot.DraftId.ToString();
                    var fresh = string.IsNullOrEmpty(id);
                    if (fresh)
                    {
                        id = PlotDrafts.NewId();
                        plot.DraftId = id;
                        PlotDrafts.Set(id, DefaultDraft(plot.Width, plot.Depth));
                    }
                    EntityManager.SetComponentData(e, plot);
                    if (fresh) PlacedCount++;
                    Mod.Log.Info($"[Architecte] Plot {(fresh ? "placed" : "seen")}: {Describe(EntityManager, e)}");
                }
        }

        private void OnRemoved()
        {
            using (var entities = m_DeletedPlots.ToEntityArray(Allocator.Temp))
                foreach (var e in entities)
                {
                    var id = EntityManager.GetComponentData<ArchitectePlot>(e).DraftId.ToString();
                    var built = s_Consumed.Remove(e);
                    if (EditingPlot == e) EditingPlot = Entity.Null;
                    PlotDrafts.Remove(id);
                    RemovedCount++;
                    if (!built) BulldozedCount++;
                    Mod.Log.Info($"[Architecte] Plot removed ({(built ? "replaced by its building" : "bulldozed; draft dropped")}): entity {e.Index}:{e.Version} draft '{id}'");
                }
        }

        /// <summary>The draft a new plot starts with: its size (clamped to the core's current lot limits), defaults
        /// for everything else.</summary>
        public static BuildingConfig DefaultDraft(int w, int d)
        {
            return new BuildingConfig
            {
                Width = Math.Max(LotLayout.MinSize, Math.Min(LotLayout.MaxWidth, w)),
                Depth = Math.Max(LotLayout.MinSize, Math.Min(LotLayout.MaxDepth, d)),
                Name = $"Plot {w}×{d}",
                Seed = (ulong)Environment.TickCount,
            };
        }

        /// <summary>A placed (not preview, not deleted) plot.</summary>
        public static bool IsLivePlot(EntityManager em, Entity e)
            => e != Entity.Null && em.Exists(e) && em.HasComponent<ArchitectePlot>(e) && !em.HasComponent<Temp>(e) && !em.HasComponent<Deleted>(e) && em.HasComponent<Transform>(e);

        public static string DraftIdOf(EntityManager em, Entity plot)
            => em.HasComponent<ArchitectePlot>(plot) ? em.GetComponentData<ArchitectePlot>(plot).DraftId.ToString() : "";

        public static BuildingConfig DraftOf(EntityManager em, Entity plot) => PlotDrafts.Get(DraftIdOf(em, plot));

        /// <summary>The plot whose draft the editor shows (Entity.Null = none).</summary>
        public static Entity EditingPlot { get; private set; }

        /// <summary>Q4 / inspector: opens the editor on the plot's draft and remembers the plot as the target of the
        /// editor's next Build. False when the plot has no draft.</summary>
        public static bool OpenInEditor(World world, Entity plot)
        {
            var em = world.EntityManager;
            if (!IsLivePlot(em, plot)) return false;
            var draft = DraftOf(em, plot);
            if (draft == null) return false;
            world.GetOrCreateSystemManaged<UI.ArchitecteUISystem>().OpenDraftEditor(draft);
            EditingPlot = plot;
            Mod.Log.Info($"[Architecte] Plot opened in the editor: {Describe(em, plot)}");
            return true;
        }

        /// <summary>LotSpawnSystem is deleting this plot to build on it (so its removal isn't a bulldoze).</summary>
        internal static void MarkConsumed(Entity plot) { s_Consumed.Add(plot); if (EditingPlot == plot) EditingPlot = Entity.Null; }

        /// <summary>Replaces the plot's draft (the editor's save path).</summary>
        public static bool SetDraft(EntityManager em, Entity plot, BuildingConfig draft)
        {
            var id = DraftIdOf(em, plot);
            if (string.IsNullOrEmpty(id) || draft == null) return false;
            PlotDrafts.Set(id, draft);
            return true;
        }

        /// <summary>"Build" for a plot: saves <paramref name="draft"/> (default: the plot's stored draft) as a NEW
        /// library design (registration starts) and orders it on the plot. The returned order reports through
        /// OnSpawned / OnFailed. Null when the plot isn't live, has no draft or the library isn't ready.</summary>
        public static LotOrder Build(EntityManager em, Entity plot, BuildingConfig draft = null, string source = "plot", bool construction = true)
        {
            if (!IsLivePlot(em, plot)) { Mod.Log.Warn($"[Architecte] Plot build: entity {plot.Index}:{plot.Version} is not a placed plot"); return null; }
            var p = em.GetComponentData<ArchitectePlot>(plot);
            draft = draft ?? PlotDrafts.Get(p.DraftId.ToString());
            if (draft == null) { Mod.Log.Warn($"[Architecte] Plot build: plot {plot.Index}:{plot.Version} has no draft '{p.DraftId}'"); return null; }
            if (draft.Width != p.Width || draft.Depth != p.Depth)
            {
                Mod.Log.Warn($"[Architecte] Plot build: draft is {draft.Width}x{draft.Depth}, the plot {p.Width}x{p.Depth}; the building must fill the plot");
                return null;
            }
            var library = Library.DesignLibrary.Instance;
            if (library == null) return null;
            var cfg = BuildingConfigSerializer.TryFromJson(BuildingConfigSerializer.ToJson(draft, pretty: false), out var copy, out _) ? copy : draft;
            cfg.Id = "";
            var stored = library.Save(cfg); // queues the runtime registration
            var order = new LotOrder
            {
                ConfigId = stored.Id,
                Name = stored.Name,
                Plot = plot,
                Width = p.Width,
                Depth = p.Depth,
                ZoneLot = false,
                Construction = construction,
                Seed = (int)(stored.Seed & 0x7fffffff),
                Source = source,
            };
            LotSpawnSystem.Enqueue(order);
            Mod.Log.Info($"[Architecte] Plot build: '{stored.Name}' saved as {stored.Id} ({stored.Width}x{stored.Depth} {stored.Zone}/{stored.Density}), ordered on plot {Describe(em, plot)}");
            return order;
        }

        public static string Describe(EntityManager em, Entity e)
        {
            if (!em.Exists(e)) return $"{e.Index}:{e.Version} (gone)";
            var s = $"{e.Index}:{e.Version}";
            if (em.HasComponent<ArchitectePlot>(e))
            {
                var p = em.GetComponentData<ArchitectePlot>(e);
                s += $" {p.Width}x{p.Depth} draft '{p.DraftId}'";
            }
            if (em.HasComponent<Transform>(e))
            {
                var t = em.GetComponentData<Transform>(e);
                s += $" at ({t.m_Position.x:0.00},{t.m_Position.y:0.00},{t.m_Position.z:0.00}) rot ({t.m_Rotation.value.x:0.0000},{t.m_Rotation.value.y:0.0000},{t.m_Rotation.value.z:0.0000},{t.m_Rotation.value.w:0.0000})";
            }
            if (em.HasComponent<Building>(e)) s += $" roadEdge={(em.GetComponentData<Building>(e).m_RoadEdge == Entity.Null ? "none" : "yes")}";
            return s;
        }
    }
}
