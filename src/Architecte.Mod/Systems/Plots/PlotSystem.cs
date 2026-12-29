using System;
using System.Collections.Generic;
using System.Linq;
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

        /// <summary>The plot placed most recently this session (fresh, not loaded from a save); PlotUISystem opens it in
        /// the editor when it was placed by the plot flow's object tool.</summary>
        public static Entity LastPlaced { get; private set; }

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
            LastPlaced = Entity.Null;
        }

        protected override void OnUpdate()
        {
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
                    if (fresh) { PlacedCount++; LastPlaced = e; }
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

        /// <summary>The draft a new plot starts with: exactly its size, the zone / density / style / massing the
        /// player last chose in the panel (<see cref="UI.DraftChoices"/>), auto layout with the current generator
        /// (v3 randomiser), a random seed and a free default name; a service design of <see cref="NextServiceType"/>
        /// when the plot came from a service shortcut tile.</summary>
        /// <summary>Service type ("" = growable) for the next plots placed: set while the size picker was opened from a
        /// service menu's shortcut tile (PlotUISystem).</summary>
        public static string NextServiceType { get; set; } = "";

        public static BuildingConfig DefaultDraft(int w, int d)
        {
            var c = new BuildingConfig
            {
                Width = Math.Max(LotLayout.MinSize, Math.Min(LotLayout.MaxWidth, w)),
                Depth = Math.Max(LotLayout.MinSize, Math.Min(LotLayout.MaxDepth, d)),
                Seed = BitConverter.ToUInt64(Guid.NewGuid().ToByteArray(), 0) & ((1UL << 53) - 1),
                LayoutMode = LayoutMode.Auto,
                Cells = null,
                GeneratorVersion = BuildingConfig.CurrentGeneratorVersion,
            };
            UI.DraftChoices.ApplyTo(c);
            var service = string.IsNullOrEmpty(NextServiceType) ? null : Architecte.Core.Generation.ServiceTypes.ById(NextServiceType);
            if (service != null) Architecte.Core.Generation.BuildingProfile.SetServiceType(c, service);
            var names = new List<string>();
            var lib = Library.DesignLibrary.Instance;
            if (lib != null) names.AddRange(lib.Designs.Select(x => x.Name));
            c.Name = Architecte.Core.Placement.BuildPlan.DefaultName(names);
            return c;
        }

        /// <summary>A placed (not preview, not deleted) plot.</summary>
        public static bool IsLivePlot(EntityManager em, Entity e)
            => e != Entity.Null && em.Exists(e) && em.HasComponent<ArchitectePlot>(e) && !em.HasComponent<Temp>(e) && !em.HasComponent<Deleted>(e) && em.HasComponent<Transform>(e);

        public static string DraftIdOf(EntityManager em, Entity plot)
            => em.HasComponent<ArchitectePlot>(plot) ? em.GetComponentData<ArchitectePlot>(plot).DraftId.ToString() : "";

        public static BuildingConfig DraftOf(EntityManager em, Entity plot) => PlotDrafts.Get(DraftIdOf(em, plot));

        /// <summary>The plot whose draft the editor shows (Entity.Null = none).</summary>
        public static Entity EditingPlot { get; private set; }

        /// <summary>The editor no longer shows the plot's draft (another draft was loaded, the panel closed).</summary>
        public static void StopEditing()
        {
            if (EditingPlot == Entity.Null) return;
            Mod.Log.Info($"[Architecte] Plot editing ended (plot {EditingPlot.Index}:{EditingPlot.Version})");
            EditingPlot = Entity.Null;
        }

        /// <summary>Q4 / inspector: opens the editor on the plot's draft and remembers the plot as the target of the
        /// editor's next Build. False when the plot has no draft.</summary>
        public static bool OpenInEditor(World world, Entity plot)
        {
            var em = world.EntityManager;
            if (!IsLivePlot(em, plot)) return false;
            var draft = DraftOf(em, plot);
            if (draft == null) return false;
            world.GetOrCreateSystemManaged<UI.ArchitecteUISystem>().OpenDraftEditor(draft); // ends any earlier plot editing
            EditingPlot = plot;
            EditSerial++;
            world.GetExistingSystemManaged<PlotUISystem>()?.Publish(); // the panel opens in plot mode this frame
            Mod.Log.Info($"[Architecte] Plot opened in the editor: {Describe(em, plot)}");
            return true;
        }

        /// <summary>Bumps every time a plot is opened in the editor.</summary>
        public static int EditSerial { get; private set; }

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
            draft.Id = ""; // always a NEW design: the plot's building never changes another design's prefabs
            var stored = library.Save(draft); // stores a copy, queues the runtime registration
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
                // The design exists only for this building: if the order fails nothing was built, so don't leave it
                // in the library (registration needs the library entry, so it can't wait until the building stands).
                DeleteDesignOnFail = true,
            };
            LotSpawnSystem.Enqueue(order);
            Mod.Log.Info($"[Architecte] Plot build: '{stored.Name}' saved as {stored.Id} ({stored.Width}x{stored.Depth} {stored.Zone}/{stored.Density}), ordered on plot {Describe(em, plot)}");
            return order;
        }

        /// <summary>"Place existing" on a plot: orders an existing library design of exactly the plot's size on it
        /// (no new design is saved). Null when the plot isn't live, the design is missing or has another size.</summary>
        public static LotOrder BuildExisting(EntityManager em, Entity plot, string configId, string source = "plot-existing", bool construction = true)
        {
            if (!IsLivePlot(em, plot)) { Mod.Log.Warn($"[Architecte] Plot build: entity {plot.Index}:{plot.Version} is not a placed plot"); return null; }
            var p = em.GetComponentData<ArchitectePlot>(plot);
            var cfg = Library.DesignLibrary.Instance?.Get(configId);
            if (cfg == null) { Mod.Log.Warn($"[Architecte] Plot build: design '{configId}' not in the library"); return null; }
            if (cfg.Width != p.Width || cfg.Depth != p.Depth) { Mod.Log.Warn($"[Architecte] Plot build: design '{cfg.Name}' is {cfg.Width}x{cfg.Depth}, the plot {p.Width}x{p.Depth}"); return null; }
            var order = new LotOrder
            {
                ConfigId = cfg.Id,
                Name = cfg.Name,
                Plot = plot,
                Width = p.Width,
                Depth = p.Depth,
                ZoneLot = false,
                Construction = construction,
                Seed = (int)(cfg.Seed & 0x7fffffff),
                Source = source,
            };
            LotSpawnSystem.Enqueue(order);
            Mod.Log.Info($"[Architecte] Plot build: existing design '{cfg.Name}' ({cfg.Id}) ordered on plot {Describe(em, plot)}");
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
