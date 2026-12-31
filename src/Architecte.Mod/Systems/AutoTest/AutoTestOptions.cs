using System;
using System.Collections.Generic;
using System.IO;
using Architecte.Core.Config;
using Architecte.Mod.Assets;

namespace Architecte.Mod.Systems.AutoTest
{
    /// <summary>ModsData/Architecte/autotest.json. The whole harness is inert unless this file exists (and
    /// "enabled" isn't false). Quick disable: delete/rename the file, or set "enabled": false.</summary>
    public sealed class AutoTestOptions
    {
        public const string FileName = "autotest.json";

        public static string FilePath => Path.Combine(ArchitecteDatabase.ModsDataPath, FileName);
        public static string OutputFolder => Path.Combine(ArchitecteDatabase.ModsDataPath, "autotest");

        public bool Enabled = true;
        /// <summary>Map display name / asset name / id (case-insensitive); null = first playable vanilla map.</summary>
        public string Map;
        /// <summary>Design ids (BuildingConfig.Id or variant DesignId "{id}_{zoneSlug}"); null/empty = all.</summary>
        public List<string> Designs;
        public List<int> Levels = new List<int> { 1, 3, 5 };
        public bool QuitWhenDone;
        public bool SaveLoadTest;
        /// <summary>Hour 0..24 forced via PlanetarySystem.overrideTime; null = leave the game's clock.</summary>
        public float? TimeOfDay = 12f;
        /// <summary>Extra overview shots at this hour (only when TimeOfDay is set); null = none.</summary>
        public float? NightHour = 22f;
        /// <summary>Rename autotest.json to autotest.json.done as soon as the run starts, so the next boot is normal.</summary>
        public bool RunOnce;
        public bool VanillaComparison = true;
        public bool CloseUps = true;
        /// <summary>Turn the experimental site lanes on for this boot (read at registration, before the run).</summary>
        public bool SiteLanes;
        /// <summary>"colorTest": every design's ColorProperties hold one set, channel 0 pure red, 1 pure green, 2 pure
        /// blue, no jitter (read at registration, Assets/ColorMasks). The verify step logs each placed building's
        /// MeshColor buffer. Shows in the shots which surfaces each control-mask channel tints.</summary>
        public bool ColorTest;
        /// <summary>"colorPanel": after the shots, select the first of our buildings (UI shot of the selected-building
        /// panel: vanilla "customize colours" section, Recolor), then set its custom wall colour (channel 0) to magenta the
        /// way the vanilla section does (CustomMeshColor) and shoot it again (AutoTestSystem.Colors.cs). With
        /// saveLoadTest the custom colour must survive the reload.</summary>
        public bool ColorPanel;
        /// <summary>Minimum frames to wait after each camera move before capturing (meshes stream in async).</summary>
        public int ShotMinFrames = 150;
        public int ShotMaxFrames = 1200;
        public int FirstShotMinFrames = 300;

        // ---- roads + zoning (see AutoTestRoads / AutoTestSystem.Roads.cs)
        /// <summary>Build straight vanilla roads (one per zone needed) and zone their blocks before placing.</summary>
        public bool Roads;
        /// <summary>Road prefab name (a RoadPrefab with zoning).</summary>
        public string RoadPrefab = "Small Road";
        /// <summary>Put the design rows on the zoned road (south side, facing the road) instead of bare land. Implies roads.</summary>
        public bool PlaceOnRoad;
        /// <summary>With placeOnRoad: a short road along the back edge of the first placed lot (AutoTestSystem.RearRoad.cs).
        /// Use it with rearRoadTool: a road made from a Permanent creation definition never attaches dead ends that
        /// already exist (GenerateEdgesSystem matches them only against Temp copies, which the net tool makes).</summary>
        public bool RearRoad;
        /// <summary>With rearRoad: build that road together with the zoned road, BEFORE the rows are placed (the road
        /// sits 48 m behind the zoned road's south edge, over the first lot's width only).</summary>
        public bool RearRoadFirst;
        /// <summary>With rearRoad: draw that road with the vanilla net tool (synthetic mouse: two clicks, straight mode),
        /// the way a player does (Temp preview, then applied), instead of a Permanent creation definition.</summary>
        public bool RearRoadTool;
        /// <summary>Run the LotTestSystem checks on the zoned road (no lottest.json needed). Implies roads.</summary>
        public bool LotTest;
        /// <summary>Design for the lot test / protected test (variant DesignId or config id); null = first place-only selected design, else the first selected.</summary>
        public string LotTestDesign;
        public string BuildDesign;
        /// <summary>Let ZoneSpawnSystem run while the harness unpauses (it then fills the free zoned lots with
        /// random growables). Default false: ZoneSpawnSystem is disabled during the harness's simulation windows.</summary>
        public bool ZoneSpawns;

        /// <summary>Style of the designs the services run builds.</summary>
        public string BuildNewStyle = "vanilla";

        // ---- populated-city parking test (AutoTestSystem.Parking.cs)
        /// <summary>Name of an existing save to load instead of a new map (display name or asset name). It is only
        /// read: with saveLoadTest the result is saved under the new name "ArchitecteAutoTest_Parking".</summary>
        public string LoadSave;
        /// <summary>With "loadSave": when the run ends (any loadSave mode: showcase, services, plot...), save the city
        /// once more under this NEW name (save-only, no reload check). Must start with "Architecte" so a user save can
        /// never be overwritten. "" = no extra save.</summary>
        public string SaveAs = "";
        /// <summary>"quitWhenDone": seconds between the end of the run (e.g. the "saveAs" save) and Application.Quit.</summary>
        public float QuitDelay = 5f;
        /// <summary>"saveAs" + "quitWhenDone": call Application.Quit this many frames after the save starts, while it
        /// is still being written (exit hang investigation); -1 = off.</summary>
        public int QuitDuringSaveFrames = -1;
        /// <summary>With "loadSave": only check that the load-time design migration rebuilt this design's placed
        /// copies (missing-prefab placeholders) and take shots of them (AutoTestSystem.Migration.cs). Several config ids
        /// separated by commas: shots of up to 3 copies of each (and their colour buffers in the log). "" = off.</summary>
        public string MigrationDesign = "";
        /// <summary>With "migrationDesign": expect the reload safety net instead of a rebuild (a variant the design
        /// still matches but that isn't registered): exactly one reload dialog and no rebuild order, then the harness
        /// loads the save again and the design's buildings must be back (no placeholders) with their level and
        /// renters, and no second dialog (AutoTestSystem.Migration.cs).</summary>
        public bool MigrationReload;
        /// <summary>"removeAll": at the end of a loaded-save run (loadSave), press Options > "Remove all Architecte
        /// buildings" (RemoveAllSystem) and check that no Architecte building or plot is left; runs before saveAs, so
        /// the saved city is the cleaned one (for the mod removal test).</summary>
        public bool RemoveAll;
        /// <summary>Real minutes the simulation runs after placing, before the occupancy report.</summary>
        public float ParkingMinutes = 10f;
        /// <summary>Game speed button 1..3 (selectedSpeed 1, 2, 4).</summary>
        public int ParkingSpeed = 3;
        /// <summary>At most this many designs (one zone variant each) are placed.</summary>
        public int ParkingMax = 6;

        // ---- prefab dump (AutoTestPrefabDump / AutoTestSystem.Dump.cs)
        /// <summary>"dumpPrefabsByComponent": true (default list) or ["PoliceStation", ...]: index of every prefab with
        /// each ComponentBase type, written to autotest/prefab_dump.txt.</summary>
        public List<string> DumpByComponent = new List<string>();
        /// <summary>"dumpPrefabs": "auto" or ["auto", "PoliceStation01", "re:^Coal", ...]: full dumps.</summary>
        public List<string> DumpPrefabs = new List<string>();
        public int DumpAutoPerComponent = 2;
        /// <summary>Dump at the main menu (no city load). Default false: dump in a new city, where every prefab is
        /// surely initialized.</summary>
        public bool DumpAtMenu;
        /// <summary>After the dump, carry on with the normal run (default: finish right after the dump).</summary>
        public bool DumpThenContinue;
        public bool AnyDump => DumpByComponent.Count > 0 || DumpPrefabs.Count > 0;

        /// <summary>"services": build each of <see cref="ServiceTypes"/> through its toolbar shortcut tile and the New
        /// building flow on an unzoned road, check the cloned prefab, cost, toolbar entry, grid connection
        /// (Systems/AutoTest/AutoTestSystem.Services.cs).</summary>
        public bool Services;
        public List<string> ServiceTypes = new List<string> { "police", "fire", "clinic", "power-solar" };
        public int ServicesWidth = 4, ServicesDepth = 4;
        public int ServicesPowerWidth = 8, ServicesPowerDepth = 6;
        /// <summary>Simulated frames after the last service building before the electricity checks.</summary>
        public int ServicesSimFrames = 1500;
        /// <summary>Vanilla control buildings placed on the same road when a power plant is in the run (electricity
        /// diagnostics): "<see cref="ServicesControlPrefab"/>" spawned three ways (sub-nets in the same frame via
        /// OwnerDefinition = ZoneSpawnSystem; sub-nets a few frames later via m_Owner without / with an Updated nudge).</summary>
        public bool ServicesControls = true;
        /// <summary>Vanilla producer for the controls (small lot, low-voltage marker); WindTurbine03 = 3x3.</summary>
        public string ServicesControlPrefab = "WindTurbine03";

        // ---- services in a populated city ("loadSave" + "services", AutoTestSystem.ServicesCity.cs)
        /// <summary>Real minutes the simulation runs after the stations are placed (like parkingMinutes; one in-game
        /// minute is only ~182 simulation frames, well under a real second at speed 3).</summary>
        public float ServicesMinutes = 10f;
        /// <summary>Game speed button 1..3 (selectedSpeed 1, 2, 4).</summary>
        public int ServicesSpeed = 3;
        /// <summary>Real seconds between logged samples (the trackers are updated every ~2 s regardless).</summary>
        public float ServicesSampleSeconds = 60f;
        /// <summary>Place the vanilla template of each civic type (PoliceStation02, FireHouse01, MedicalClinic02) next
        /// to ours as a control.</summary>
        public bool ServicesCityControls = true;
        /// <summary>Start one building fire next to our fire station and one next to the vanilla control (the vanilla
        /// fire-event path: an event entity of a Building fire prefab with a TargetElement) at a quarter of the run.</summary>
        public bool ServicesIgnite = true;
        /// <summary>"servicesBays": vehicle services (police, fire, clinic) get a manual layout with a Road column
        /// and Service bay cells beside it, so their vehicles park visibly on the plot (count = bay slots).</summary>
        public bool ServicesBays;
        /// <summary>"servicesEdit" (default true): after each vehicle service is checked, edit its saved design the way
        /// Edit design → Save does (DesignLibrary.Save: more Service bay cells, 4 floors) and check the PLACED building:
        /// prefab replaced in place, the info panel's Architecte section still resolves (the 1.3.0 "Edit design button
        /// gone" bug), fleet = bay slots, bay parking lanes rebuilt, taller (AutoTestSystem.Services.cs).</summary>
        public bool ServicesEdit = true;
        /// <summary>servicesWidth/servicesDepth were given: in the city, use them instead of the template's lot.</summary>
        public bool ServicesLotExplicit;

        // ---- stills (presentation pictures)
        /// <summary>One placement per row (each level isolated on open land, no neighbours in the frame) and, instead of
        /// the overview/close-up/night shots, two still 3/4 shots per building (and per service building): front-left at
        /// a low angle and front-right a bit higher, framed from ~1.6x the building's size, camera held still.</summary>
        public bool Stills;
        /// <summary>Distance multiplier for the stills framing (1.0 = default ~1.6x the building's size).</summary>
        public float StillsZoom = 1f;
        /// <summary>Free unzoned cells kept on each side of a service lot (default 1; stills: room for 3/4 views).</summary>
        public int ServicesGapCells = 1;

        // ---- protected designs (AutoTestSystem.Protected.cs, docs/PLATTER_PLAN.md P0/P1)
        /// <summary>On the zoned road: place a design (plus a vanilla control growable next to it), check the
        /// plopped-growable tag and spawn groups, change and then remove the zone under both (ours must survive,
        /// the control must be condemned), level it up through the game's own level-up job
        /// (BuildingUpkeepSystem.DebugLevelUp → SelectSpawnableBuilding → remap) to <see cref="ProtectedLevel"/>,
        /// check the inspector JSON and screenshot the inspector; after saveLoadTest, re-check all of it. Implies roads.</summary>
        public bool Protected;
        /// <summary>Variant DesignId or config id; null = buildDesign, else the first place-only selected design.</summary>
        public string ProtectedDesign;
        public int ProtectedLevel = 3;
        /// <summary>Seconds the inspector stays up for an external capture (autotest/protected_ready.txt is written,
        /// autotest/protected_ack.txt ends the wait early). 0 = only the in-game capture.</summary>
        public float ProtectedHoldSeconds = 0f;

        // ---- plot (lot-first Platter route, needs "loadSave": a populated city for renters)
        /// <summary>Place an Architecte plot with the vanilla object tool (synthetic cursor + click), check snapping /
        /// validity / road edge, bulldoze-guard a second plot, save + reload, build a design onto the plot, then
        /// check transform, road edge, not condemned and renters after "plotMinutes" of simulation.</summary>
        public bool Plot;
        public int PlotWidth = 4, PlotDepth = 4;
        public float PlotMinutes = 3f;
        public int PlotSpeed = 3;
        /// <summary>With "loadSave" = the plot run's save after a game restart: only check that the saved plot comes
        /// back with its real prefab (boot list) and its draft. No placement, no build.</summary>
        public bool PlotCheckOnly;
        /// <summary>The second plot size picked through the picker (a small one; the main size is plotWidth x plotDepth).</summary>
        public int PlotSmallWidth = 3, PlotSmallDepth = 2;
        /// <summary>Seconds each UI state (Zones tab + picker, placing overlay, plot editor) is held for an external
        /// capture: autotest/plot_ui_ready.txt "&lt;index&gt; &lt;name&gt;" is written, autotest/plot_ui_ack.txt with the
        /// index ends the wait early. 0 = no UI states.</summary>
        public float PlotUiHoldSeconds = 40f;

        // ---- showcase (presentation pictures in a populated city, AutoTestSystem.Showcase.cs; needs "loadSave")
        public bool Showcase;
        /// <summary>"configId|zoneTag|level" per building, in street order. Level "plot" = only the design's plot,
        /// left unbuilt (with "saveAs": a city that holds an empty plot).</summary>
        public List<string> ShowcaseItems = new List<string>();
        public float ShowcaseMinutes = 1f;
        public float? ShowcaseDuskHour = 19.2f;
        /// <summary>Metres between neighbouring showcase lots.</summary>
        public float ShowcaseGap = 8f;
        /// <summary>Showcase: the UI flow as one story on one plot (AutoTestSystem.Story.cs), for this design id.</summary>
        public string ShowcaseStory = "";
        public int StoryMinFloors, StoryMaxFloors;
        /// <summary>Story: overrides of the design's style id / name ("" = the design's own) and extra style options
        /// ("key=value;key=value", e.g. "color.variety=subtle").</summary>
        public string StoryStyle = "", StoryName = "", StoryOptions = "";
        /// <summary>Story: cell string override (serializer format, front row first, rows split by '/'); "" = the design's.</summary>
        public string StoryCells = "";
        /// <summary>Story: the shots of the player guide (docs/GUIDE.md) on top of the story: the Style dropdown and
        /// More options (growth, colours) in the plot editor, the colour tab of the info panel, the Place existing and
        /// Library tabs and a design being placed; the library zone/dropdown/small-editor shots are skipped.</summary>
        public bool StoryGuide;
        public float StoryPitch = 42f;
        /// <summary>Story camera: pivot moved toward the road by this fraction of the lot size (the lot higher on screen).</summary>
        public float StoryLift = 0.35f;
        /// <summary>Plot run: the big plot's draft edit (stage 14) also sets these (screenshots of the editor; the
        /// build after the reload then exercises them). Empty / 0 = unchanged.</summary>
        public string PlotEditStyle = "", PlotEditZone = "";
        public int PlotEditMinFloors, PlotEditMaxFloors;

        public bool AnyRoads => Roads || PlaceOnRoad || LotTest || Services || Protected;

        /// <summary>True if an enabled autotest.json asks for site lanes.</summary>
        public static bool WantsSiteLanes()
        {
            if (!Exists()) return false;
            var o = Load(out _);
            return o.Enabled && o.SiteLanes;
        }

        /// <summary>True if an enabled autotest.json asks for the red/green/blue colour test.</summary>
        public static bool WantsColorTest()
        {
            if (!Exists()) return false;
            var o = Load(out _);
            return o.Enabled && o.ColorTest;
        }

        public static bool Exists()
        {
            try { return File.Exists(FilePath); }
            catch { return false; }
        }

        public static AutoTestOptions Load(out string error)
        {
            error = null;
            var o = new AutoTestOptions();
            string text;
            try { text = File.ReadAllText(FilePath); }
            catch (Exception e) { error = "read failed: " + e.Message; return o; }
            if (string.IsNullOrWhiteSpace(text)) return o; // empty file = all defaults
            if (!Json.TryParse(text, out var root, out var perr) || root == null || root.Kind != JsonKind.Object)
            {
                error = "parse failed (using defaults): " + (perr ?? "root is not an object");
                return o;
            }
            try
            {
                o.Enabled = Bool(root, "enabled", o.Enabled);
                o.Map = Str(root, "map");
                var d = root["designs"];
                if (d != null && d.Kind == JsonKind.Array)
                {
                    o.Designs = new List<string>();
                    foreach (var it in d.Items) if (it.Kind == JsonKind.String && !string.IsNullOrWhiteSpace(it.AsString)) o.Designs.Add(it.AsString.Trim());
                }
                var l = root["levels"];
                if (l != null && l.Kind == JsonKind.Array)
                {
                    var levels = new List<int>();
                    foreach (var it in l.Items) if (it.Kind == JsonKind.Number && it.TryGetInt64(out var v) && v >= 1 && v <= 5 && !levels.Contains((int)v)) levels.Add((int)v);
                    if (levels.Count > 0) { levels.Sort(); o.Levels = levels; }
                }
                o.QuitWhenDone = Bool(root, "quitWhenDone", o.QuitWhenDone);
                o.SaveLoadTest = Bool(root, "saveLoadTest", o.SaveLoadTest);
                o.TimeOfDay = Num(root, "timeOfDay", o.TimeOfDay);
                o.NightHour = Num(root, "nightHour", o.NightHour);
                if (root["night"] != null && root["night"].Kind == JsonKind.Bool && !root["night"].AsBool) o.NightHour = null;
                o.RunOnce = Bool(root, "runOnce", o.RunOnce);
                o.VanillaComparison = Bool(root, "vanillaComparison", o.VanillaComparison);
                o.CloseUps = Bool(root, "closeUps", o.CloseUps);
                o.SiteLanes = Bool(root, "siteLanes", o.SiteLanes);
                o.ColorTest = Bool(root, "colorTest", o.ColorTest);
                o.ColorPanel = Bool(root, "colorPanel", o.ColorPanel);
                o.ShotMinFrames = Math.Max(10, (int)(Num(root, "shotMinFrames", o.ShotMinFrames) ?? o.ShotMinFrames));
                o.ShotMaxFrames = Math.Max(o.ShotMinFrames, (int)(Num(root, "shotMaxFrames", o.ShotMaxFrames) ?? o.ShotMaxFrames));
                o.FirstShotMinFrames = Math.Max(o.ShotMinFrames, (int)(Num(root, "firstShotMinFrames", o.FirstShotMinFrames) ?? o.FirstShotMinFrames));
                o.Roads = Bool(root, "roads", o.Roads);
                o.RoadPrefab = Str(root, "roadPrefab") ?? o.RoadPrefab;
                o.PlaceOnRoad = Bool(root, "placeOnRoad", o.PlaceOnRoad);
                o.RearRoad = Bool(root, "rearRoad", o.RearRoad);
                o.RearRoadFirst = Bool(root, "rearRoadFirst", o.RearRoadFirst);
                o.RearRoadTool = Bool(root, "rearRoadTool", o.RearRoadTool);
                o.LotTest = Bool(root, "lotTest", o.LotTest);
                o.LotTestDesign = Str(root, "lotTestDesign");
                o.BuildDesign = Str(root, "buildDesign");
                o.ZoneSpawns = Bool(root, "zoneSpawns", o.ZoneSpawns);
                o.BuildNewStyle = Str(root, "buildNewStyle") ?? o.BuildNewStyle;
                o.LoadSave = Str(root, "loadSave");
                o.SaveAs = Str(root, "saveAs") ?? "";
                o.QuitDelay = Math.Max(0f, Num(root, "quitDelay", o.QuitDelay) ?? o.QuitDelay);
                o.QuitDuringSaveFrames = (int)(Num(root, "quitDuringSaveFrames", o.QuitDuringSaveFrames) ?? o.QuitDuringSaveFrames);
                o.MigrationDesign = Str(root, "migrationDesign") ?? "";
                o.MigrationReload = Bool(root, "migrationReload", o.MigrationReload);
                o.RemoveAll = Bool(root, "removeAll", o.RemoveAll);
                o.Services = Bool(root, "services", o.Services);
                var st = StrList(root["serviceTypes"]);
                if (st.Count > 0) o.ServiceTypes = st;
                o.ServicesWidth = Math.Max(1, Math.Min(8, (int)(Num(root, "servicesWidth", o.ServicesWidth) ?? o.ServicesWidth)));
                o.ServicesDepth = Math.Max(1, Math.Min(6, (int)(Num(root, "servicesDepth", o.ServicesDepth) ?? o.ServicesDepth)));
                o.ServicesPowerWidth = Math.Max(1, Math.Min(8, (int)(Num(root, "servicesPowerWidth", o.ServicesPowerWidth) ?? o.ServicesPowerWidth)));
                o.ServicesPowerDepth = Math.Max(1, Math.Min(6, (int)(Num(root, "servicesPowerDepth", o.ServicesPowerDepth) ?? o.ServicesPowerDepth)));
                o.ServicesSimFrames = Math.Max(60, (int)(Num(root, "servicesSimFrames", o.ServicesSimFrames) ?? o.ServicesSimFrames));
                o.ServicesControls = Bool(root, "servicesControls", o.ServicesControls);
                o.ServicesControlPrefab = Str(root, "servicesControlPrefab") ?? o.ServicesControlPrefab;
                o.ServicesLotExplicit = root["servicesWidth"] != null || root["servicesDepth"] != null;
                o.ServicesMinutes = Math.Max(0f, Num(root, "servicesMinutes", o.ServicesMinutes) ?? o.ServicesMinutes);
                o.ServicesSpeed = Math.Max(1, Math.Min(3, (int)(Num(root, "servicesSpeed", o.ServicesSpeed) ?? o.ServicesSpeed)));
                o.ServicesSampleSeconds = Math.Max(5f, Num(root, "servicesSampleSeconds", o.ServicesSampleSeconds) ?? o.ServicesSampleSeconds);
                o.ServicesCityControls = Bool(root, "servicesCityControls", o.ServicesCityControls);
                o.ServicesIgnite = Bool(root, "servicesIgnite", o.ServicesIgnite);
                o.ServicesBays = Bool(root, "servicesBays", o.ServicesBays);
                o.ServicesEdit = Bool(root, "servicesEdit", o.ServicesEdit);
                o.Plot = Bool(root, "plot", o.Plot);
                o.PlotWidth = Math.Max(1, Math.Min(16, (int)(Num(root, "plotWidth", o.PlotWidth) ?? o.PlotWidth)));
                o.PlotDepth = Math.Max(1, Math.Min(12, (int)(Num(root, "plotDepth", o.PlotDepth) ?? o.PlotDepth)));
                o.PlotMinutes = Math.Max(0f, Num(root, "plotMinutes", o.PlotMinutes) ?? o.PlotMinutes);
                o.PlotCheckOnly = Bool(root, "plotCheckOnly", o.PlotCheckOnly);
                o.PlotSpeed = Math.Max(1, Math.Min(3, (int)(Num(root, "plotSpeed", o.PlotSpeed) ?? o.PlotSpeed)));
                o.PlotSmallWidth = Math.Max(1, Math.Min(16, (int)(Num(root, "plotSmallWidth", o.PlotSmallWidth) ?? o.PlotSmallWidth)));
                o.PlotSmallDepth = Math.Max(1, Math.Min(6, (int)(Num(root, "plotSmallDepth", o.PlotSmallDepth) ?? o.PlotSmallDepth)));
                o.PlotUiHoldSeconds = Math.Max(0f, Num(root, "plotUiHoldSeconds", o.PlotUiHoldSeconds) ?? o.PlotUiHoldSeconds);
                o.Showcase = Bool(root, "showcase", o.Showcase);
                o.ShowcaseItems.AddRange(StrList(root["showcaseItems"]));
                o.ShowcaseMinutes = Math.Max(0f, Num(root, "showcaseMinutes", o.ShowcaseMinutes) ?? o.ShowcaseMinutes);
                o.ShowcaseDuskHour = Num(root, "showcaseDuskHour", o.ShowcaseDuskHour);
                o.ShowcaseGap = Math.Max(0f, Num(root, "showcaseGap", o.ShowcaseGap) ?? o.ShowcaseGap);
                o.ShowcaseStory = Str(root, "showcaseStory") ?? o.ShowcaseStory;
                o.StoryStyle = Str(root, "storyStyle") ?? o.StoryStyle;
                o.StoryName = Str(root, "storyName") ?? o.StoryName;
                o.StoryCells = Str(root, "storyCells") ?? o.StoryCells;
                o.StoryOptions = Str(root, "storyOptions") ?? o.StoryOptions;
                o.StoryGuide = Bool(root, "storyGuide", o.StoryGuide);
                o.StoryMinFloors = (int)(Num(root, "storyMinFloors", o.StoryMinFloors) ?? o.StoryMinFloors);
                o.StoryMaxFloors = (int)(Num(root, "storyMaxFloors", o.StoryMaxFloors) ?? o.StoryMaxFloors);
                o.StoryPitch = Num(root, "storyPitch", o.StoryPitch) ?? o.StoryPitch;
                o.StoryLift = Num(root, "storyLift", o.StoryLift) ?? o.StoryLift;
                o.PlotEditStyle = Str(root, "plotEditStyle") ?? "";
                o.PlotEditZone = Str(root, "plotEditZone") ?? "";
                o.PlotEditMinFloors = (int)(Num(root, "plotEditMinFloors", 0) ?? 0);
                o.PlotEditMaxFloors = (int)(Num(root, "plotEditMaxFloors", 0) ?? 0);
                o.Stills = Bool(root, "stills", o.Stills);
                o.StillsZoom = Math.Max(0.3f, Math.Min(4f, Num(root, "stillsZoom", o.StillsZoom) ?? o.StillsZoom));
                o.ServicesGapCells = Math.Max(1, Math.Min(12, (int)(Num(root, "servicesGapCells", o.ServicesGapCells) ?? o.ServicesGapCells)));
                o.Protected = Bool(root, "protected", o.Protected);
                o.ProtectedDesign = Str(root, "protectedDesign");
                o.ProtectedLevel = Math.Max(1, Math.Min(5, (int)(Num(root, "protectedLevel", o.ProtectedLevel) ?? o.ProtectedLevel)));
                o.ProtectedHoldSeconds = Math.Max(0f, Num(root, "protectedHoldSeconds", o.ProtectedHoldSeconds) ?? o.ProtectedHoldSeconds);
                o.ParkingMinutes = Math.Max(0f, Num(root, "parkingMinutes", o.ParkingMinutes) ?? o.ParkingMinutes);
                o.ParkingSpeed = Math.Max(1, Math.Min(3, (int)(Num(root, "parkingSpeed", o.ParkingSpeed) ?? o.ParkingSpeed)));
                o.ParkingMax = Math.Max(1, (int)(Num(root, "parkingMax", o.ParkingMax) ?? o.ParkingMax));
                var dbc = root["dumpPrefabsByComponent"];
                if (dbc != null && dbc.Kind == JsonKind.Bool && dbc.AsBool) o.DumpByComponent.AddRange(AutoTestPrefabDump.DefaultComponents);
                else o.DumpByComponent.AddRange(StrList(dbc));
                o.DumpPrefabs.AddRange(StrList(root["dumpPrefabs"]));
                o.DumpAutoPerComponent = Math.Max(1, (int)(Num(root, "dumpAutoPerComponent", o.DumpAutoPerComponent) ?? o.DumpAutoPerComponent));
                o.DumpAtMenu = Bool(root, "dumpAtMenu", o.DumpAtMenu);
                o.DumpThenContinue = Bool(root, "dumpThenContinue", o.DumpThenContinue);
            }
            catch (Exception e) { error = "option error (partially applied): " + e.Message; }
            return o;
        }

        public override string ToString() =>
            $"enabled={Enabled} map={(Map ?? "<first vanilla>")} designs={(Designs == null || Designs.Count == 0 ? "<all>" : string.Join(",", Designs))} " +
            $"levels=[{string.Join(",", Levels)}] quitWhenDone={QuitWhenDone} saveLoadTest={SaveLoadTest} timeOfDay={(TimeOfDay?.ToString() ?? "-")} " +
            $"nightHour={(NightHour?.ToString() ?? "-")} runOnce={RunOnce} siteLanes={SiteLanes} colorTest={ColorTest} colorPanel={ColorPanel} vanilla={VanillaComparison} closeUps={CloseUps} shotFrames={ShotMinFrames}..{ShotMaxFrames} " +
            $"roads={AnyRoads} roadPrefab={RoadPrefab} placeOnRoad={PlaceOnRoad} lotTest={LotTest} lotTestDesign={LotTestDesign ?? "<auto>"} " +
            $"buildDesign={BuildDesign ?? "<auto>"} zoneSpawns={ZoneSpawns} serviceStyle={BuildNewStyle} " +
            $"services={Services} ([{string.Join(",", ServiceTypes)}] {ServicesWidth}x{ServicesDepth}, power {ServicesPowerWidth}x{ServicesPowerDepth}, sim {ServicesSimFrames}f, controls={ServicesControls} '{ServicesControlPrefab}'; city: {ServicesMinutes} min at speed {ServicesSpeed}, sample {ServicesSampleSeconds}s, vanilla controls={ServicesCityControls}, ignite={ServicesIgnite}, bays={ServicesBays}, edit={ServicesEdit}) " +
            $"protected={Protected} (design {ProtectedDesign ?? "<auto>"}, to L{ProtectedLevel}, hold {ProtectedHoldSeconds}s) " +
            $"stills={Stills} (zoom x{StillsZoom}, service gap {ServicesGapCells}) " +
            $"plot={Plot} ({PlotWidth}x{PlotDepth} + {PlotSmallWidth}x{PlotSmallDepth}, ui hold {PlotUiHoldSeconds}s, {PlotMinutes} min at speed {PlotSpeed}, checkOnly={PlotCheckOnly}) " +
            $"showcase={Showcase} ([{string.Join(", ", ShowcaseItems)}], {ShowcaseMinutes} min, dusk {ShowcaseDuskHour?.ToString() ?? "-"}, gap {ShowcaseGap} m) plotEdit=({PlotEditStyle},{PlotEditZone},{PlotEditMinFloors}-{PlotEditMaxFloors}) " +
            $"loadSave={(LoadSave ?? "-")} saveAs={(string.IsNullOrEmpty(SaveAs) ? "-" : SaveAs)} migrationDesign={(string.IsNullOrEmpty(MigrationDesign) ? "-" : MigrationDesign)}{(MigrationReload ? " (reload check)" : "")}{(RemoveAll ? " removeAll" : "")} parkingMinutes={ParkingMinutes} parkingSpeed={ParkingSpeed} parkingMax={ParkingMax} " +
            $"dump={(AnyDump ? $"byComponent=[{string.Join(",", DumpByComponent)}] prefabs=[{string.Join(",", DumpPrefabs)}] perComponent={DumpAutoPerComponent} atMenu={DumpAtMenu} thenContinue={DumpThenContinue}" : "-")}";

        private static bool Bool(JsonValue o, string key, bool def)
        {
            var v = o[key];
            return v != null && v.Kind == JsonKind.Bool ? v.AsBool : def;
        }

        /// <summary>A string or an array of strings ("auto" or ["a", "b"]); anything else = empty.</summary>
        private static List<string> StrList(JsonValue v)
        {
            var r = new List<string>();
            if (v == null) return r;
            if (v.Kind == JsonKind.String && !string.IsNullOrWhiteSpace(v.AsString)) r.Add(v.AsString.Trim());
            else if (v.Kind == JsonKind.Array)
                foreach (var it in v.Items) if (it.Kind == JsonKind.String && !string.IsNullOrWhiteSpace(it.AsString)) r.Add(it.AsString.Trim());
            return r;
        }

        private static string Str(JsonValue o, string key)
        {
            var v = o[key];
            return v != null && v.Kind == JsonKind.String && !string.IsNullOrWhiteSpace(v.AsString) ? v.AsString.Trim() : null;
        }

        /// <summary>Missing = default, explicit null = null, number = value.</summary>
        private static float? Num(JsonValue o, string key, float? def)
        {
            var v = o[key];
            if (v == null) return def;
            if (v.Kind == JsonKind.Null) return null;
            return v.Kind == JsonKind.Number ? (float)v.AsDouble : def;
        }
    }
}
