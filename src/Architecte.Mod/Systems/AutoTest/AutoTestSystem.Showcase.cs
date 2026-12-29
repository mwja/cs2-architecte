using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Architecte.Mod.Library;
using Architecte.Mod.Prefabs;
using Architecte.Mod.Systems.Placement;
using Architecte.Mod.Systems.Plots;
using Architecte.Mod.Systems.UI;
using Game.Buildings;
using Game.Common;
using Game.Objects;
using Game.Prefabs;
using Game.Tools;
using Game.Zones;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace Architecte.Mod.Systems.AutoTest
{
    /// <summary>autotest.json "showcase" (with "loadSave", e.g. "Benchmark"): presentation pictures in a populated
    /// city. Each "showcaseItems" entry "configId|zoneTag|level" (zoneTag = a substring of the variant's zone name,
    /// e.g. "EU" / "NA", empty = first variant) gets a plot of its size, side by side along one road front where
    /// possible (growables and trees on the sites are removed), and the design's prefab of that level is built on
    /// the plot finished (the plot order path). Then the simulation runs "showcaseMinutes" real minutes (traffic,
    /// icons), the props / heights are logged, and the hero shots are taken with the UI hidden (street line-up by
    /// day / dusk / night, each building's 3/4 views, side and aerial views), then the info panel (UI on) and the
    /// editor on the first design (UI on). Nothing is saved.</summary>
    public partial class AutoTestSystem
    {
        private sealed class ShowItem
        {
            public string Spec, ConfigId, ZoneTag;
            public int Level;
            public RegisteredDesign Variant;
            public Entity Prefab, Plot, Building;
            public int W, D;
            public Transform Site;
            public bool Chained;
            /// <summary>Level token "plot": the plot is placed and left unbuilt.</summary>
            public bool PlotOnly;
            public LotOrder Order;
        }

        private readonly List<ShowItem> m_Show = new List<ShowItem>();
        private int m_ShowStage, m_ShowFrames;
        private float m_ShowRunStart;
        private AutoTestCapture.Request m_ShowCapture;
        private Action m_AfterShots;

        private void NextShow(int s) { m_ShowStage = s; m_ShowFrames = 0; }

        private void StartShowcase()
        {
            ApplyEnvironment(m_Options.TimeOfDay);
            NextShow(string.IsNullOrEmpty(m_Options.ShowcaseStory) ? 0 : StoryStart); // the one-plot UI story (Story.cs)
            Enter(Phase.Showcase);
        }

        private void TickShowcase()
        {
            m_ShowFrames++;
            if (m_ShowStage >= StoryStart) { TickStory(); return; }
            switch (m_ShowStage)
            {
                case 0: // resolve the items (designs registered at boot)
                {
                    if (m_Show.Count == 0)
                        foreach (var spec in m_Options.ShowcaseItems)
                        {
                            var parts = spec.Split('|');
                            var plotOnly = parts.Length > 2 && parts[2].Trim().Equals("plot", StringComparison.OrdinalIgnoreCase);
                            m_Show.Add(new ShowItem { Spec = spec, ConfigId = parts[0].Trim(), ZoneTag = parts.Length > 1 ? parts[1].Trim() : "", Level = parts.Length > 2 && int.TryParse(parts[2], out var l) ? math.clamp(l, 1, 5) : 1, PlotOnly = plotOnly });
                        }
                    var missing = new List<string>();
                    foreach (var it in m_Show)
                    {
                        if (it.Prefab != Entity.Null) continue;
                        var vars = PrefabRegistry.ForConfig(it.ConfigId);
                        it.Variant = vars.FirstOrDefault(v => !string.IsNullOrEmpty(it.ZoneTag) && v.ZoneName != null && v.ZoneName.IndexOf(it.ZoneTag, StringComparison.OrdinalIgnoreCase) >= 0) ?? vars.FirstOrDefault();
                        if (it.Variant != null) it.Prefab = PrefabRegistry.GetLevelEntity(m_PrefabSystem, it.Variant, it.Level);
                        if (it.Prefab == Entity.Null || !EntityManager.HasComponent<BuildingData>(it.Prefab)) { it.Prefab = Entity.Null; missing.Add(it.Spec + $" ({vars.Count} variant(s))"); continue; }
                        it.W = it.Variant.LotWidth; it.D = it.Variant.LotDepth;
                    }
                    if (missing.Count > 0 && m_ShowFrames < 1200) return;
                    m_Result.Step("show.items", missing.Count == 0, $"{m_Show.Count - missing.Count}/{m_Show.Count} resolved: " + string.Join("; ", m_Show.Where(i => i.Prefab != Entity.Null).Select(i => $"{i.Spec} → '{m_PrefabSystem.GetPrefabName(i.Prefab)}' {i.W}x{i.D}")) + (missing.Count > 0 ? " | missing: " + string.Join(", ", missing) : ""));
                    m_Show.RemoveAll(i => i.Prefab == Entity.Null);
                    if (m_Show.Count == 0) { ShowFinish(); return; }
                    LogFloorHeights();
                    foreach (var it in m_Show) PlotPrefabFactory.Request(it.W, it.D);
                    NextShow(1);
                    return;
                }
                case 1: // plot prefabs exist; find the sites
                {
                    var notReady = m_Show.Any(it => { var p = PlotPrefabFactory.Request(it.W, it.D); return p == null || !m_PrefabSystem.TryGetEntity(p, out var e) || !EntityManager.HasComponent<BuildingData>(e); });
                    if (notReady) { if (m_ShowFrames > 600) { m_Result.Step("show.plotPrefabs", false, "plot prefabs not created"); ShowFinish(); } return; }
                    if (!FindShowSites()) { ShowFinish(); return; }
                    NextShow(2);
                    return;
                }
                case 2: // clear the sites (growables, trees), then the plots
                {
                    if (m_ShowFrames == 1)
                    {
                        int growables = 0, trees = 0;
                        foreach (var it in m_Show)
                        {
                            foreach (var g in GrowablesIn(it.Site, it.W + 1, it.D + 1)) { EntityManager.AddComponent<Deleted>(g); growables++; }
                            trees += DeleteTreesIn(it.Site, it.W, it.D);
                        }
                        AutoTestResult.Info($"showcase: removed {growables} growable(s) and {trees} tree(s) on the sites");
                        return;
                    }
                    if (m_ShowFrames == 30)
                    {
                        var seed = 9100;
                        foreach (var it in m_Show)
                        {
                            m_PrefabSystem.TryGetEntity(PlotPrefabFactory.Request(it.W, it.D), out var pe);
                            LotSpawner.CreateDefinition(EntityManager, pe, it.Site.m_Position, it.Site.m_Rotation, seed++, construction: false);
                        }
                        return;
                    }
                    if (m_ShowFrames < 30) return;
                    foreach (var it in m_Show)
                        if (it.Plot == Entity.Null)
                        {
                            var p = FindLivePlot(it.Site.m_Position, 2f);
                            if (p != Entity.Null && !string.IsNullOrEmpty(PlotSystem.DraftIdOf(EntityManager, p))) it.Plot = p;
                        }
                    if (m_Show.Any(i => i.Plot == Entity.Null) && m_ShowFrames < 400) return;
                    m_Result.Step("show.plots", m_Show.All(i => i.Plot != Entity.Null), $"{m_Show.Count(i => i.Plot != Entity.Null)}/{m_Show.Count} plot(s) placed");
                    var seed2 = 500;
                    var unbuilt = m_Show.Where(i => i.Plot != Entity.Null && i.PlotOnly).ToList();
                    if (unbuilt.Count > 0) AutoTestResult.Info("showcase: left unbuilt (plot only): " + string.Join("; ", unbuilt.Select(i => $"{i.Spec} {PlotSystem.Describe(EntityManager, i.Plot)}")));
                    m_Show.RemoveAll(i => i.PlotOnly);
                    foreach (var it in m_Show.Where(i => i.Plot != Entity.Null))
                    {
                        it.Order = new LotOrder
                        {
                            Prefab = it.Prefab,
                            PrefabName = m_PrefabSystem.GetPrefabName(it.Prefab),
                            ConfigId = it.ConfigId,
                            Name = it.Spec,
                            Plot = it.Plot,
                            Width = it.W,
                            Depth = it.D,
                            ZoneLot = false,
                            Construction = false,
                            Seed = seed2++,
                            Source = "autotest-showcase",
                        };
                        LotSpawnSystem.Enqueue(it.Order);
                    }
                    NextShow(3);
                    return;
                }
                case 3: // the buildings
                {
                    foreach (var it in m_Show)
                        if (it.Order != null && it.Building == Entity.Null && it.Order.Problem == null)
                            it.Building = FindBuilding(it.Prefab, it.Site.m_Position, 2f);
                    if (m_Show.Any(i => i.Order != null && i.Building == Entity.Null && i.Order.Problem == null) && m_ShowFrames < 900) return;
                    m_Result.Step("show.built", m_Show.All(i => i.Building != Entity.Null), string.Join("; ", m_Show.Select(i => $"{i.Spec}: " + (i.Building != Entity.Null ? $"{PrefabName(i.Building)} L{Level(i.Building)}" : (i.Order?.Problem ?? "not built")))));
                    m_Show.RemoveAll(i => i.Building == Entity.Null);
                    if (m_Show.Count == 0) { ShowFinish(); return; }
                    m_SimSpeed = math.pow(2f, math.clamp(m_Options.PlotSpeed, 1, 3) - 1);
                    if (m_Options.ShowcaseMinutes > 0f) SimWindow(true);
                    m_ShowRunStart = Now;
                    NextShow(4);
                    return;
                }
                case 4: // simulate (traffic, pedestrians, notification icons)
                {
                    if (Now - m_ShowRunStart < m_Options.ShowcaseMinutes * 60f) return;
                    SimWindow(false);
                    m_SimSpeed = 1f;
                    foreach (var it in m_Show)
                    {
                        var alive = EntityManager.Exists(it.Building) && !EntityManager.HasComponent<Deleted>(it.Building);
                        var renters = alive && EntityManager.HasBuffer<Renter>(it.Building) ? EntityManager.GetBuffer<Renter>(it.Building, true).Length : 0;
                        var icons = alive && EntityManager.HasBuffer<Game.Notifications.IconElement>(it.Building) ? EntityManager.GetBuffer<Game.Notifications.IconElement>(it.Building, true).Length : 0;
                        var h = EntityManager.HasComponent<ObjectGeometryData>(it.Prefab) ? EntityManager.GetComponentData<ObjectGeometryData>(it.Prefab).m_Size.y : 0f;
                        AutoTestResult.Info($"  found   show {it.Spec}: {(alive ? PrefabName(it.Building) : "GONE")} L{(alive ? Level(it.Building) : 0)} height {h:0.0} m renters={renters} icons={icons} condemned={alive && EntityManager.HasComponent<Condemned>(it.Building)} roadEdge={(alive && EntityManager.GetComponentData<Building>(it.Building).m_RoadEdge != Entity.Null)} | "
                                            + (alive ? AutoTestProps.Describe(EntityManager, m_PrefabSystem, it.Building) : ""));
                    }
                    var ped = m_Show.Sum(i => EntityManager.Exists(i.Building) ? math.max(0, AutoTestProps.PedestrianAccessIcons(EntityManager, i.Building)) : 0);
                    m_Result.Step("show.pedAccessIcons", ped == 0, $"{ped} 'no pedestrian access' icon(s) on {m_Show.Count} showcase building(s) after {(Now - m_ShowRunStart) / 60f:0.0} real min");
                    m_Show.RemoveAll(i => !EntityManager.Exists(i.Building) || EntityManager.HasComponent<Deleted>(i.Building));
                    ReportHighlights();
                    QueueShowShots();
                    m_AfterShots = () => { NextShow(5); Enter(Phase.Showcase); };
                    Enter(Phase.Shots);
                    return;
                }
                case 5: // the info panel on the tallest building (UI on)
                {
                    DismissUnlockPopups();
                    var b = m_Show.OrderByDescending(i => i.Level * 1000 + i.W * i.D).First().Building;
                    if (m_ShowFrames == 1) { ApplyEnvironment(m_Options.TimeOfDay); ProtectedUiOn(b); return; }
                    HoldCamera(b);
                    ParkMouse(0.17f, 0.93f); // on the info panel's title
                    if (m_ShowFrames < 240) return;
                    if (m_ShowCapture == null) { m_ShowCapture = AutoTestCapture.Capture(Path.Combine(AutoTestOptions.OutputFolder, $"{m_Result.RunId}_show_infopanel.png"), keepUI: true); return; }
                    if (!m_ShowCapture.Done) return;
                    ShowCaptured("show.infoPanelShot");
                    NextShow(6);
                    return;
                }
                case 6: // the editor on the first item's design (UI on), the building behind
                {
                    DismissUnlockPopups();
                    var it = m_Show[0];
                    if (m_ShowFrames == 1)
                    {
                        var ts = World.GetOrCreateSystemManaged<ToolSystem>();
                        ts.selected = Entity.Null;
                        // What the info panel's "Edit design" does: Library → Edit on the saved design.
                        var opened = World.GetOrCreateSystemManaged<ArchitecteUISystem>().OpenDesignEditor(it.ConfigId);
                        AutoTestResult.Info($"showcase: editor opened on {it.ConfigId} via the Edit design path: {opened}");
                        return;
                    }
                    var t = EntityManager.GetComponentData<Transform>(it.Building);
                    var fwd = math.rotate(t.m_Rotation, new float3(0, 0, 1));
                    var right = math.rotate(t.m_Rotation, new float3(1, 0, 0));
                    var cam = GetCamera();
                    if (cam != null)
                    {
                        // The panel covers the left third: put the building right of the centre.
                        var p = t.m_Position - right * (it.W * 8f * 0.55f) + fwd * 6f;
                        cam.pivot = new UnityEngine.Vector3(p.x, p.y, p.z);
                        cam.zoom = math.clamp(math.max(it.W, it.D) * 8f * 1.9f + 30f, 80f, 420f);
                        cam.rotation = new UnityEngine.Vector3(38f, math.degrees(math.atan2(-fwd.x, -fwd.z)) - 20f, 0f);
                    }
                    ParkMouse(0.1f, 0.88f); // on the panel header
                    if (m_ShowFrames < 300) return;
                    if (m_ShowCapture == null) { m_ShowCapture = AutoTestCapture.Capture(Path.Combine(AutoTestOptions.OutputFolder, $"{m_Result.RunId}_show_editor.png"), keepUI: true); return; }
                    if (!m_ShowCapture.Done) return;
                    ShowCaptured("show.editorShot");
                    NextShow(7);
                    return;
                }
                case 7: // the same editor scrolled to its settings (zone, style, floors)
                {
                    ParkMouse(0.1f, 0.88f);
                    if (m_ShowFrames < 60) { AutoTestCapture.RunScript(AutoTestCapture.ScrollToEndJs); return; }
                    if (m_ShowFrames < 120) return;
                    if (m_ShowCapture == null) { m_ShowCapture = AutoTestCapture.Capture(Path.Combine(AutoTestOptions.OutputFolder, $"{m_Result.RunId}_show_editor_settings.png"), keepUI: true); return; }
                    if (!m_ShowCapture.Done) return;
                    ShowCaptured("show.editorSettingsShot");
                    NextShow(8);
                    return;
                }
                case 8: // one dropdown open (Style): a click on its toggle through the Gameface view
                {
                    ParkMouse(0.1f, 0.88f);
                    if (m_ShowFrames == 5) AutoTestResult.Info("showcase: open the Style dropdown: " + AutoTestCapture.RunScript(OpenDropdownJs));
                    if (m_ShowFrames < 70) return;
                    if (m_ShowCapture == null) { m_ShowCapture = AutoTestCapture.Capture(Path.Combine(AutoTestOptions.OutputFolder, $"{m_Result.RunId}_show_editor_dropdown.png"), keepUI: true); return; }
                    if (!m_ShowCapture.Done) return;
                    ShowCaptured("show.editorDropdownShot");
                    World.GetOrCreateSystemManaged<ArchitecteUISystem>().SetPanelOpenForTest(false);
                    ShowFinish();
                    return;
                }
            }
        }

        /// <summary>Diagnostic: plot-built buildings showed the blue selection outline (Game.Tools.Highlighted?) in the
        /// shots. Report which entities carry it, then clear it for the pictures.</summary>
        private void ReportHighlights()
        {
            // BatchInstanceSystem outlines objects with Error / Warning / Override (ValidationSystem) or Highlighted.
            var parts = new List<string>();
            var total = 0;
            foreach (var it in m_Show)
            {
                var list = new List<Entity> { it.Building };
                if (EntityManager.HasBuffer<Game.Objects.SubObject>(it.Building))
                    foreach (var so in EntityManager.GetBuffer<Game.Objects.SubObject>(it.Building, true)) list.Add(so.m_SubObject);
                var found = new Dictionary<string, int>();
                foreach (var e in list)
                {
                    if (!EntityManager.Exists(e)) continue;
                    var hit = false;
                    void Check<T>(string n) where T : unmanaged, IComponentData
                    {
                        if (!EntityManager.HasComponent<T>(e)) return;
                        var key = (e == it.Building ? "building:" : "sub:") + n;
                        found[key] = found.TryGetValue(key, out var c) ? c + 1 : 1;
                        EntityManager.RemoveComponent<T>(e);
                        hit = true;
                    }
                    Check<Highlighted>("Highlighted"); Check<Error>("Error"); Check<Warning>("Warning"); Check<Override>("Override");
                    if (hit) { total++; if (!EntityManager.HasComponent<BatchesUpdated>(e)) EntityManager.AddComponent<BatchesUpdated>(e); }
                }
                parts.Add($"{it.Spec}: " + (found.Count == 0 ? "none" : string.Join(", ", found.Select(kv => $"{kv.Key} x{kv.Value}"))));
            }
            // Temp copies (tools) at the buildings, and the building's own component types (vs a vanilla growable).
            using (var q = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Transform>()))
            using (var es = q.ToEntityArray(Allocator.Temp))
            {
                var temps = new List<string>();
                foreach (var e in es)
                {
                    var tp = EntityManager.GetComponentData<Transform>(e).m_Position;
                    foreach (var it in m_Show)
                        if (InLot(it.Site, it.W, it.D, tp, -4f)) { temps.Add($"{m_PrefabSystem.GetPrefabName(EntityManager.GetComponentData<PrefabRef>(e).m_Prefab)} flags {EntityManager.GetComponentData<Temp>(e).m_Flags} original {EntityManager.GetComponentData<Temp>(e).m_Original.Index}"); break; }
                }
                AutoTestResult.Info($"showcase: {es.Length} Temp object(s) in the city, {temps.Count} on the showcase lots: {string.Join("; ", temps.Take(12))}");
            }
            if (m_Show.Count > 0)
            {
                var types = EntityManager.GetComponentTypes(m_Show[0].Building);
                AutoTestResult.Info($"showcase: components of {PrefabName(m_Show[0].Building)}: {string.Join(", ", types.Select(t => t.GetManagedType()?.Name ?? t.ToString()).OrderBy(x => x))}");
                types.Dispose();
                var g = GrowablesIn(m_Show[0].Site, m_Show[0].W + 30, m_Show[0].D + 30).FirstOrDefault();
                if (g != Entity.Null)
                {
                    var gt = EntityManager.GetComponentTypes(g);
                    AutoTestResult.Info($"showcase: components of vanilla {PrefabName(g)}: {string.Join(", ", gt.Select(t => t.GetManagedType()?.Name ?? t.ToString()).OrderBy(x => x))}");
                    gt.Dispose();
                }
            }
            int err, warn;
            using (var q = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Error>())) err = q.CalculateEntityCount();
            using (var q = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Warning>())) warn = q.CalculateEntityCount();
            m_Result.Step("show.outlineMarkers", true, $"outline markers (Highlighted/Error/Warning/Override) removed from {total} entit(ies) of the showcase buildings for the shots; left in the city: Error {err}, Warning {warn}. " + string.Join("; ", parts));
        }

        private int m_PopupsCleared;

        /// <summary>The simulation can unlock a signature building / milestone (our buildings add many residents): its
        /// modal popup would cover the UI shots. Calls the game's own clear methods (SignatureBuildingUISystem
        /// .ClearUnlockedSignature, the milestone's ClearUnlockedMilestone), found by name on the world's UI systems.</summary>
        private void DismissUnlockPopups()
        {
            foreach (var sys in World.Systems)
            {
                var type = sys.GetType();
                if (type.Namespace == null || !type.Namespace.StartsWith("Game.UI")) continue;
                foreach (var name in new[] { "ClearUnlockedSignature", "ClearUnlockedMilestone" })
                {
                    var mi = type.GetMethod(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                    if (mi == null || mi.GetParameters().Length != 0) continue;
                    try { mi.Invoke(sys, null); if (m_PopupsCleared++ < 4) AutoTestResult.Info($"showcase: {type.Name}.{name}() called"); }
                    catch (Exception e) { if (m_PopupsCleared++ < 4) AutoTestResult.Warn($"showcase: {type.Name}.{name}: {e.InnerException?.Message ?? e.Message}"); }
                }
            }
        }

        /// <summary>The (synthetic) mouse over an empty spot low in the left panel column: no world hover tooltip.</summary>
        internal static void ParkMouse(float fx, float fy)
        {
            // Not InjectMouse: that clears InputManager.mouseOverUI, and the default tool then shows its hover
            // tooltip through the panel. Here the UI's own hit test decides.
            var mouse = UnityEngine.InputSystem.Mouse.current;
            if (mouse == null) return;
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(mouse, new UnityEngine.InputSystem.LowLevel.MouseState { position = new UnityEngine.Vector2(UnityEngine.Screen.width * fx, UnityEngine.Screen.height * fy) });
        }

        /// <summary>Clicks the third Architecte dropdown toggle (Zone, Density, Style, ...) with synthetic mouse events.</summary>
        private const string OpenDropdownJs =
            "(function(){var t=document.querySelectorAll('[class*=\"arch_dropdownToggle_\"]');var e=t.length>2?t[2]:t[0];if(!e)return;" +
            "var r=e.getBoundingClientRect();var o={bubbles:true,cancelable:true,clientX:r.left+r.width/2,clientY:r.top+r.height/2,button:0};" +
            "['mouseover','mouseenter','mousedown','mouseup','click'].forEach(function(n){e.dispatchEvent(new MouseEvent(n,o));});})();";

        private void ShowCaptured(string step)
        {
            var file = Path.GetFileName(m_ShowCapture.Path);
            if (m_ShowCapture.Ok) m_Result.File(file);
            m_Result.Step(step, m_ShowCapture.Ok, m_ShowCapture.Ok ? $"{file} ({m_ShowCapture.Width}x{m_ShowCapture.Height}, UI on)" : m_ShowCapture.Error);
            m_ShowCapture = null;
        }

        private void ShowFinish()
        {
            try { ProtectedUiOff(); } catch { }
            SimWindow(false);
            m_SimSpeed = 1f;
            Enter(Phase.Finish);
        }

        /// <summary>Heights per level of every showcase design (floor ranges: L1..L5 must grow as the range says).</summary>
        private void LogFloorHeights()
        {
            foreach (var cfgId in m_Show.Select(i => i.ConfigId).Distinct())
            {
                var v = m_Show.First(i => i.ConfigId == cfgId).Variant;
                var cfg = DesignLibrary.Instance?.Get(cfgId);
                var hs = new List<string>();
                for (var l = 1; l <= 5; l++)
                {
                    var e = PrefabRegistry.GetLevelEntity(m_PrefabSystem, v, l);
                    hs.Add(e != Entity.Null && EntityManager.HasComponent<ObjectGeometryData>(e) ? $"L{l} {EntityManager.GetComponentData<ObjectGeometryData>(e).m_Size.y:0.0} m" : $"L{l} -");
                }
                m_Result.Step("show.heights " + cfgId, true, $"'{cfg?.Name}' {cfg?.Zone}/{cfg?.Density} style {cfg?.StyleId} floors {(cfg == null ? "?" : cfg.MinFloors == 0 && cfg.MaxFloors == 0 ? "auto" : $"{cfg.MinFloors}-{cfg.MaxFloors}")}: {string.Join(", ", hs)}");
            }
        }

        private int DeleteTreesIn(Transform t, int w, int d)
        {
            var n = 0;
            using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Tree>(), ComponentType.ReadOnly<Transform>() }, None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Owner>() } }))
            using (var es = q.ToEntityArray(Allocator.Temp))
            using (var ts = q.ToComponentDataArray<Transform>(Allocator.Temp))
                for (var i = 0; i < es.Length; i++)
                    if (InLot(t, w, d, ts[i].m_Position, -2f)) { EntityManager.AddComponent<Deleted>(es[i]); n++; }
            return n;
        }

        // ------------------------------------------------------------------ sites

        /// <summary>Is the site usable: no road / non-growable on it, gentle, its front on a road parallel to it, and
        /// clear of the sites already taken.</summary>
        private bool ShowSiteOk(Transform t, int w, int d, List<(Transform t, int w, int d)> taken, out string why)
        {
            if (AreaBlocked(t, w, d, out why)) return false;
            var hd = m_TerrainSystem.GetHeightData(true);
            if (TooSteep(t, w, d, ref hd, out why)) return false;
            var fwd = math.rotate(t.m_Rotation, new float3(0, 0, 1));
            var right = math.rotate(t.m_Rotation, new float3(1, 0, 0));
            foreach (var k in new[] { -0.4f, 0f, 0.4f })
            {
                var front = t.m_Position + fwd * (d * 4f) + right * (w * 8f * k);
                var bestI = -1; var bestD = float.MaxValue;
                for (var i = 0; i < m_RoadPoints.Count; i++) { var dd = math.distance(m_RoadPoints[i].xz, front.xz); if (dd < bestD) { bestD = dd; bestI = i; } }
                var along = bestI >= 0 ? math.abs(math.dot(right.xz, math.normalizesafe(m_RoadTangents[bestI].xz))) : 0f;
                if (bestD > 16f || along < (m_Story != null ? m_StoryAlong : 0.96f)) { why = $"front not on a road ({bestD:0.0} m, dot {along:0.00})"; return false; }
            }
            foreach (var (ot, ow, od) in taken)
            {
                var r = math.length(new float2(w, d) * 4f) + math.length(new float2(ow, od) * 4f);
                if (math.distance(ot.m_Position.xz, t.m_Position.xz) > r) continue;
                // Corner / centre samples of the new lot inside the other one (plus the reverse).
                for (var i = -1; i <= 1; i++)
                    for (var j = -1; j <= 1; j++)
                    {
                        var p = t.m_Position + math.rotate(t.m_Rotation, new float3(i * (w * 4f - 1f), 0, j * (d * 4f - 1f)));
                        var q = ot.m_Position + math.rotate(ot.m_Rotation, new float3(i * (ow * 4f - 1f), 0, j * (od * 4f - 1f)));
                        if (InLot(ot, ow, od, p, 0f) || InLot(t, w, d, q, 0f)) { why = "overlaps another site"; return false; }
                    }
            }
            why = "";
            return true;
        }

        /// <summary>The next lot along the same road front, right (+1) or left (-1) of <paramref name="prev"/>: the
        /// straight-line guess is snapped to the nearest road point and turned to follow the road's tangent (curved
        /// streets), keeping <paramref name="prev"/>'s setback from the road centreline.</summary>
        private Transform NextAlong(Transform prev, int pw, int pd, int w, int d, int side, float gap)
        {
            var fwd = math.rotate(prev.m_Rotation, new float3(0, 0, 1));
            var right = math.rotate(prev.m_Rotation, new float3(1, 0, 0));
            var frontPrev = prev.m_Position + fwd * (pd * 4f);
            var setback = NearestRoad(frontPrev, out _, out _);
            var guess = frontPrev + right * (side * (pw * 4f + gap + w * 4f));
            NearestRoad(guess, out var rp, out var tan);
            var nr = math.normalizesafe(new float3(tan.x, 0f, tan.z));
            if (math.dot(nr, right) < 0f) nr = -nr;
            var nf = new float3(-nr.z, 0f, nr.x); // perpendicular; pick the side facing the road like prev
            if (math.dot(nf, fwd) < 0f) nf = -nf;
            var front = new float3(rp.x, 0f, rp.z) - nf * setback;
            var t = new Transform { m_Rotation = quaternion.LookRotationSafe(nf, new float3(0, 1, 0)), m_Position = front - nf * (d * 4f) };
            var hd = m_TerrainSystem.GetHeightData(true);
            if (hd.isCreated) t.m_Position.y = Game.Simulation.TerrainUtils.SampleHeight(ref hd, front);
            return t;
        }

        private float NearestRoad(float3 p, out float3 point, out float3 tangent)
        {
            var bestI = -1; var bestD = float.MaxValue;
            for (var i = 0; i < m_RoadPoints.Count; i++) { var dd = math.distance(m_RoadPoints[i].xz, p.xz); if (dd < bestD) { bestD = dd; bestI = i; } }
            point = bestI >= 0 ? m_RoadPoints[bestI] : p;
            tangent = bestI >= 0 ? m_RoadTangents[bestI] : new float3(1, 0, 0);
            return bestD;
        }

        private bool FindShowSites()
        {
            BuildObstacles();
            CountBuildings(out var centre);
            var blocks = new List<(Entity e, float dist)>();
            using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Block>(), ComponentType.ReadOnly<Cell>() }, None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() } }))
            using (var es = q.ToEntityArray(Allocator.Temp))
            using (var bs = q.ToComponentDataArray<Block>(Allocator.Temp))
                for (var i = 0; i < es.Length; i++) blocks.Add((es[i], math.distance(bs[i].m_Position.xz, centre)));
            blocks.Sort((a, b) => a.dist != b.dist ? a.dist.CompareTo(b.dist) : a.e.Index.CompareTo(b.e.Index));
            var hd = m_TerrainSystem.GetHeightData(true);
            var gap = m_Options.ShowcaseGap;

            // Best chain: start lots on block fronts; extend along the road with the following items, right then left.
            List<Transform> best = null;
            var tried = 0;
            var chainWhy = new Dictionary<string, int>();
            void Why(string w) { var k = w.StartsWith("non-growable") ? "non-growable" : w.StartsWith("front not on a road") ? "front not on a road" : w; chainWhy[k] = chainWhy.TryGetValue(k, out var c) ? c + 1 : 1; }
            var first = m_Show[0];
            foreach (var (e, _) in blocks)
            {
                if (++tried > 2500) break;
                var b = EntityManager.GetComponentData<Block>(e);
                if (b.m_Size.y < 2) continue;
                for (var x0 = 0; x0 + first.W <= math.max(b.m_Size.x, first.W); x0 += 2)
                {
                    var t0 = LotSpawner.LotTransform(b, x0, first.W, first.D, ref hd);
                    var taken = new List<(Transform, int, int)>();
                    if (!ShowSiteOk(t0, first.W, first.D, taken, out _)) continue;
                    taken.Add((t0, first.W, first.D));
                    var chain = new List<Transform> { t0 };
                    // Right of the last, then left of the first.
                    Transform leftEnd = t0; int lw = first.W, ld = first.D;
                    Transform rightEnd = t0; int rw = first.W, rd = first.D;
                    var rightOpen = true;
                    for (var k = 1; k < m_Show.Count; k++)
                    {
                        var it = m_Show[k];
                        var placed = false;
                        if (rightOpen)
                        {
                            var t = NextAlong(rightEnd, rw, rd, it.W, it.D, 1, gap);
                            if (ShowSiteOk(t, it.W, it.D, taken, out var wr)) { chain.Add(t); taken.Add((t, it.W, it.D)); rightEnd = t; rw = it.W; rd = it.D; placed = true; }
                            else { rightOpen = false; Why(wr); }
                        }
                        if (!placed)
                        {
                            var t = NextAlong(leftEnd, lw, ld, it.W, it.D, -1, gap);
                            if (ShowSiteOk(t, it.W, it.D, taken, out var wl)) { chain.Add(t); taken.Add((t, it.W, it.D)); leftEnd = t; lw = it.W; ld = it.D; placed = true; }
                            else Why(wl);
                        }
                        if (!placed) break;
                    }
                    if (best == null || chain.Count > best.Count) best = chain;
                    if (best.Count == m_Show.Count) break;
                }
                if (best != null && best.Count == m_Show.Count) break;
            }
            if (best == null) { m_Result.Step("show.sites", false, $"no site for {first.Spec} in {tried} block(s)"); return false; }
            var takenAll = new List<(Transform, int, int)>();
            for (var k = 0; k < best.Count; k++) { m_Show[k].Site = best[k]; m_Show[k].Chained = true; takenAll.Add((best[k], m_Show[k].W, m_Show[k].D)); }
            // The rest on their own sites (nearest block fronts).
            for (var k = best.Count; k < m_Show.Count; k++)
            {
                var it = m_Show[k];
                var found = false;
                foreach (var (e, _) in blocks)
                {
                    var b = EntityManager.GetComponentData<Block>(e);
                    if (b.m_Size.y < 2) continue;
                    for (var x0 = 0; x0 + it.W <= math.max(b.m_Size.x, it.W) && !found; x0 += 2)
                    {
                        var t = LotSpawner.LotTransform(b, x0, it.W, it.D, ref hd);
                        if (!ShowSiteOk(t, it.W, it.D, takenAll, out _)) continue;
                        it.Site = t; takenAll.Add((t, it.W, it.D)); found = true;
                    }
                    if (found) break;
                }
                if (!found) AutoTestResult.Info($"showcase: no site for {it.Spec}; dropped");
            }
            m_Show.RemoveAll(i => i.Site.m_Rotation.value.Equals(float4.zero));
            m_Result.Step("show.sites", m_Show.Count > 0, $"{best.Count} lot(s) side by side along one road, {m_Show.Count - best.Count} elsewhere: " + string.Join("; ", m_Show.Select(i => $"{i.Spec} {i.W}x{i.D} at ({i.Site.m_Position.x:0},{i.Site.m_Position.z:0}){(i.Chained ? " [street]" : "")}")) + $" | chain stops: {string.Join(", ", chainWhy.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} x{kv.Value}"))}");
            return m_Show.Count > 0;
        }

        // ------------------------------------------------------------------ shots

        private void QueueShowShots()
        {
            m_Shots.Clear(); m_ShotFiles.Clear(); m_ShotFailures = 0; m_ShotSetName = "showShots";
            var street = m_Show.Where(i => i.Chained).ToList();
            if (street.Count < 2 && m_Show.Count >= 2) QueueClusterShots();
            if (street.Count >= 2)
            {
                // The line-up from across the road: centre of the fronts, the long side in view.
                var rot = street[0].Site.m_Rotation;
                var fwd = math.rotate(rot, new float3(0, 0, 1));
                var centre = float3.zero; var maxH = 10f; float minX = float.MaxValue, maxX = float.MinValue;
                var right = math.rotate(rot, new float3(1, 0, 0));
                foreach (var it in street)
                {
                    centre += it.Site.m_Position;
                    maxH = math.max(maxH, Height(it.Building));
                    var x = math.dot(it.Site.m_Position - street[0].Site.m_Position, right);
                    minX = math.min(minX, x - it.W * 4f); maxX = math.max(maxX, x + it.W * 4f);
                }
                centre /= street.Count;
                var len = maxX - minX;
                var yaw = math.degrees(math.atan2(-fwd.x, -fwd.z)); // looking at the fronts
                foreach (var (tag, hour) in new (string, float?)[] { ("day", m_Options.TimeOfDay), ("dusk", m_Options.ShowcaseDuskHour), ("night", m_Options.NightHour) })
                {
                    if (tag != "day" && !hour.HasValue) continue;
                    var n = m_Shots.Count;
                    StillShot($"show_street_{tag}", centre, maxH * 0.35f, yaw - 32f, 17f, len * 0.75f + 40f);
                    foreach (var s in m_Shots.Skip(n)) s.Hour = hour;
                }
                StillShot("show_street_aerial", centre, maxH * 0.3f, yaw + 28f, 42f, len * 0.85f + 60f);
                StillShot("show_street_low", centre + fwd * 10f, maxH * 0.4f, yaw + 50f, 9f, len * 0.55f + 20f);
            }
            foreach (var it in m_Show)
            {
                var b = it.Building;
                var label = $"show_{Sanitize(it.ConfigId)}_{(string.IsNullOrEmpty(it.ZoneTag) ? "" : it.ZoneTag + "_")}L{it.Level}";
                AddStillShots(label, b);
                var t = EntityManager.GetComponentData<Transform>(b);
                var fwd = math.rotate(t.m_Rotation, new float3(0, 0, 1));
                var yaw = math.degrees(math.atan2(-fwd.x, -fwd.z));
                var h = Height(b);
                var size = math.max(h * 1.1f, math.length(new float2(it.W, it.D) * 8f) * 0.6f);
                var dist = math.clamp(size * 1.5f + 8f, 25f, 600f) * m_Options.StillsZoom;
                StillShot(label + "_side", t.m_Position, h * 0.4f, yaw + 95f, 14f, dist);        // the side wall
                StillShot(label + "_rear", t.m_Position, h * 0.4f, yaw + 160f, 22f, dist * 1.05f); // the back
                StillShot(label + "_courtyard", t.m_Position, 0f, yaw - 20f, 58f, dist * 1.05f);    // the court from above
            }
            // TickShots only changes the hour when a shot names one: the day shots after the night ones need it too.
            foreach (var shot in m_Shots) if (!shot.Hour.HasValue) shot.Hour = m_Options.TimeOfDay;
            AutoTestResult.Info($"showcase: queued {m_Shots.Count} shot(s)");
        }

        /// <summary>No street line-up: the closest group of three (or two) showcase buildings framed together.</summary>
        private void QueueClusterShots()
        {
            var n = Math.Min(3, m_Show.Count);
            List<ShowItem> bestSet = null; var bestR = float.MaxValue;
            foreach (var a in m_Show)
            {
                var set = m_Show.OrderBy(o => math.distance(o.Site.m_Position.xz, a.Site.m_Position.xz)).Take(n).ToList();
                var c = set.Aggregate(float3.zero, (acc, o) => acc + o.Site.m_Position) / set.Count;
                var r = set.Max(o => math.distance(o.Site.m_Position.xz, c.xz));
                if (r < bestR) { bestR = r; bestSet = set; }
            }
            var centre = bestSet.Aggregate(float3.zero, (acc, o) => acc + o.Site.m_Position) / bestSet.Count;
            var maxH = bestSet.Max(o => Height(o.Building));
            var fwd = math.rotate(bestSet[0].Site.m_Rotation, new float3(0, 0, 1));
            var yaw = math.degrees(math.atan2(-fwd.x, -fwd.z));
            var dist = bestR * 1.6f + 140f;
            foreach (var (tag, hour) in new (string, float?)[] { ("day", m_Options.TimeOfDay), ("dusk", m_Options.ShowcaseDuskHour), ("night", m_Options.NightHour) })
            {
                if (tag != "day" && !hour.HasValue) continue;
                var k = m_Shots.Count;
                StillShot($"show_cluster_{tag}", centre, maxH * 0.3f, yaw - 30f, 24f, dist);
                foreach (var s in m_Shots.Skip(k)) s.Hour = hour;
            }
            StillShot("show_cluster_aerial", centre, 0f, yaw + 35f, 48f, dist * 1.1f);
            StillShot("show_cluster_low", centre, maxH * 0.4f, yaw + 150f, 12f, dist * 0.8f);
            AutoTestResult.Info($"showcase: cluster of {bestSet.Count}: {string.Join(", ", bestSet.Select(o => o.Spec))}, radius {bestR:0} m");
        }

        private float Height(Entity building)
        {
            var p = EntityManager.GetComponentData<PrefabRef>(building).m_Prefab;
            return EntityManager.HasComponent<ObjectGeometryData>(p) ? math.max(4f, EntityManager.GetComponentData<ObjectGeometryData>(p).m_Size.y) : 20f;
        }
    }
}
