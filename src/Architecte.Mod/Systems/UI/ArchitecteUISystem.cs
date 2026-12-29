#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Layout;
using Architecte.Mod.Services;

namespace Architecte.Mod.Systems.UI
{
    /// <summary>Bindings for the Architecte panel (group "Architecte"; TS side: UI/src/bindings.ts).
    /// Holds the draft being edited and forwards library operations to <see cref="ArchitecteServices"/>.
    /// Register with <c>updateSystem.UpdateAt&lt;ArchitecteUISystem&gt;(SystemUpdatePhase.UIUpdate)</c>.</summary>
    public partial class ArchitecteUISystem : ExtendedUISystemBase
    {
        public const int MinWidth = LotLayout.MinSize, MaxWidth = LotLayout.MaxWidth, MinDepth = LotLayout.MinSize, MaxDepth = LotLayout.MaxDepth;

#nullable disable
        private ValueBindingHelper<bool> _ready;
        private ValueBindingHelper<bool> _panelOpen;
        private ValueBindingHelper<DraftDto> _draft;
        private ValueBindingHelper<PreviewDto> _preview;
        private ValueBindingHelper<DesignSummaryDto[]> _designs;
        private ValueBindingHelper<StyleDto[]> _styles;
        private ValueBindingHelper<string> _shareCode;
        private ValueBindingHelper<StatusDto> _status;
        private ValueBindingHelper<string> _uiTour;
        private ValueBindingHelper<int> _editRequest;
        private ValueBindingHelper<int> _newRequest;
        private ValueBindingHelper<ServiceTypeDto[]> _serviceTypes;
#nullable enable
        private bool _serviceTypesPublished;

        /// <summary>The config being edited. Carries fields the UI does not edit (StyleOptions, versions).</summary>
        private BuildingConfig _working = NewConfig();
        private int _revision = 1;
        private int _statusSeq;
        private IDesignLibrary? _subscribedLibrary;
        private bool _designsDirty = true;
        private bool _previewDirty = true;
        private Func<IEnumerable<KeyValuePair<string, string>>>? _styleProvider;
        private bool _stylesPublished;
        /// <summary>The draft was preset for a locked lot and not saved yet (cells carry over on "Change lot").</summary>
        private bool _lotDraft;

        protected override void OnCreate()
        {
            base.OnCreate();

            CreateBinding("Active", true); // the UI button only renders once this binding exists (the C# side has loaded)
            _ready = CreateBinding("Ready", false);
            _panelOpen = CreateBinding("PanelOpen", false);
            _draft = CreateBinding<DraftDto>("Draft", ToDto(_working, _revision));
            _preview = CreateBinding<PreviewDto>("Preview", null!);
            _designs = CreateBinding("Designs", new DesignSummaryDto[0]);
            _styles = CreateBinding("Styles", new StyleDto[0]);
            _shareCode = CreateBinding("ShareCode", "");
            _status = CreateBinding<StatusDto>("Status", null!);
            _uiTour = CreateBinding("UiTour", ""); // AutoTest uiTour only; "" = the UI changes nothing
            // Bumped when C# asks the panel to show the Library editor on the current draft (see OpenDesignEditor).
            _editRequest = CreateBinding("EditRequest", 0);
            // Bumped when C# asks the panel to show the New building tab (toolbar shortcut tiles).
            _newRequest = CreateBinding("NewRequest", 0);
            _serviceTypes = CreateBinding("ServiceTypes", new ServiceTypeDto[0]);

            CreateTrigger<bool>("SetPanelOpen", open => SetPanelOpen(open));
            CreateTrigger("TogglePanel", () => SetPanelOpen(!_panelOpen.Value));
            CreateTrigger<DraftDto>("SetDraft", dto => Guard(() => SetDraft(dto)));
            CreateTrigger("NewDesign", () => Guard(NewDesign));
            CreateTrigger<string>("EditDesign", id => Guard(() => EditDesign(id)));
            CreateTrigger<string>("DuplicateDesign", id => Guard(() => DuplicateDesign(id)));
            CreateTrigger<string>("DeleteDesign", id => Guard(() => DeleteDesign(id)));
            CreateTrigger<bool>("SaveDraft", asNew => Guard(() => SaveDraft(asNew)));
            CreateTrigger<string>("ExportCode", id => Guard(() => ExportCode(id)));
            CreateTrigger<string>("ImportCode", code => Guard(() => ImportCode(code)));
            CreateTrigger<string>("EditDesignFromInfo", id => Guard(() => OpenDesignEditor(id)));
        }

        protected override void OnDestroy()
        {
            if (_subscribedLibrary != null)
            {
                _subscribedLibrary.Changed -= OnLibraryChanged;
            }

            base.OnDestroy();
        }

        private int _thumbGeneration = -1;

        protected override void OnUpdate()
        {
            // Services may be registered (or replaced) after this system is created.
            var library = ArchitecteServices.Library;
            if (!ReferenceEquals(library, _subscribedLibrary))
            {
                if (_subscribedLibrary != null)
                {
                    _subscribedLibrary.Changed -= OnLibraryChanged;
                }

                _subscribedLibrary = library;
                if (library != null)
                {
                    library.Changed += OnLibraryChanged;
                }

                _designsDirty = true;
                _previewDirty = true;
            }

            var ready = ArchitecteServices.IsReady;
            if (_ready.Value != ready)
            {
                _ready.Value = ready;
                _previewDirty = true;
            }

            if (!_stylesPublished || !ReferenceEquals(_styleProvider, ArchitecteServices.StyleProvider))
            {
                PublishStyles();
            }

            if (_thumbGeneration != Assets.DesignThumbnails.Generation)
            {
                _thumbGeneration = Assets.DesignThumbnails.Generation;
                _designsDirty = true; // new card images after (re)registration
            }

            if (!_serviceTypesPublished && ArchitectePrefabSystem.Done)
            {
                _serviceTypesPublished = true;
                PublishServiceTypes();
            }

            if (_designsDirty)
            {
                _designsDirty = false;
                PublishDesigns();
            }

            if (_previewDirty)
            {
                _previewDirty = false;
                RecomputePreview();
            }

            base.OnUpdate();
        }

        private void OnLibraryChanged() => _designsDirty = true;

        // ---- triggers

        private void SetDraft(DraftDto dto)
        {
            _working = Apply(_working, dto);
            // Same revision: the UI keeps its local copy; the stored value only matters when the panel reopens.
            _draft.Value = ToDto(_working, _revision);
            _previewDirty = true;
            DraftChoices.Record(_working);
            try { DraftEdited?.Invoke(Copy(_working)); }
            catch (Exception e) { Mod.Log.Warn($"[Architecte] DraftEdited handler failed: {e}"); }
        }

        /// <summary>The player edited the draft in the panel (after the UI's debounce); the argument is a copy.
        /// Plots write it back to the plot being designed (Plots/PlotUISystem).</summary>
        public event Action<BuildingConfig>? DraftEdited;

        /// <summary>C# replaced the draft with another one (new design, library edit, lot preset, plot opened...).</summary>
        public event Action? DraftReplaced;

        /// <summary>The panel was closed (by the player or by code).</summary>
        public event Action? PanelClosed;

        public bool IsPanelOpen => _panelOpen.Value;

        /// <summary>Opens / closes the panel (the X, the toolbar button, code).</summary>
        public void SetPanelOpen(bool open)
        {
            var was = _panelOpen.Value;
            _panelOpen.Value = open;
            if (was && !open)
            {
                try { PanelClosed?.Invoke(); }
                catch (Exception e) { Mod.Log.Warn($"[Architecte] PanelClosed handler failed: {e}"); }
            }
        }

        /// <summary>AutoTest: open/close the panel as the player would (the build tool ends while it's closed).</summary>
        public void SetPanelOpenForTest(bool open) => SetPanelOpen(open);

        /// <summary>AutoTest uiTour: UI state that lives only in the TS side ("tab=new;open=more,share"; "" = none,
        /// the normal-play value; see UI/src/tour.ts).</summary>
        public void SetUiTourForTest(string state) => _uiTour.Value = state ?? "";

        /// <summary>AutoTest: an edit exactly as the panel sends it (the "SetDraft" trigger with the edited DTO).</summary>
        public void ApplyUiEditForTest(BuildingConfig edited) => Guard(() => SetDraft(ToDto(edited, _revision)));

        /// <summary>AutoTest uiTour: replaces the draft and bumps the revision, so an open editor shows it (a plain
        /// SetDraftConfig keeps the UI's local copy).</summary>
        public void ReplaceDraftForTest(BuildingConfig config) => ReplaceDraft(Copy(config));

        /// <summary>AutoTest uiTour: true while the preview of the current draft has not been recomputed yet.</summary>
        public bool PreviewPendingForTest => _previewDirty;

        /// <summary>AutoTest uiTour: select a design (as "Edit" does) and fill the share code field (as "Export" does).</summary>
        public void ShowShareCodeForTest(string id) => Guard(() =>
        {
            EditDesign(id);
            ExportCode(id);
        });

        /// <summary>Opens the panel on Library → Edit for a saved design (the "Edit design" button of the
        /// selected-info panel's Architecte section). Saving there regenerates the prefabs in place, so every placed
        /// copy updates. Clears the selection: the inspector would sit under the panel. False when the design is not
        /// in the library.</summary>
        public bool OpenDesignEditor(string id, bool clearSelection = true)
        {
            var library = RequireLibrary();
            if (library == null) return false;
            if (string.IsNullOrEmpty(id) || library.Get(id) == null)
            {
                Status("Status.NotFound", true, id ?? "");
                return false;
            }

            EditDesign(id);
            _editRequest.Value = _editRequest.Value + 1;
            _panelOpen.Value = true;
            if (clearSelection)
            {
                World.GetOrCreateSystemManaged<Game.Tools.ToolSystem>().selected = Unity.Entities.Entity.Null;
            }

            return true;
        }

        /// <summary>A lot was locked for a new building: the draft becomes a fresh, unsaved design of exactly that
        /// size. Zone / density / style / massing / growth carry over from the previous draft (the player's last
        /// choices) unless the lot is already zoned with a zone Architecte knows. Painted cells carry over too
        /// (resized) when the previous draft was also an unsaved lot draft, so "Change lot" doesn't lose work.</summary>
        public void PresetDraftForLot(int width, int depth, ZoneKind? zone, Density? density)
        {
            var prev = _working;
            var c = NewConfig();
            c.Width = Clamp(width, MinWidth, MaxWidth);
            c.Depth = Clamp(depth, MinDepth, MaxDepth);
            c.Zone = zone ?? prev.Zone;
            c.Density = density ?? prev.Density;
            c.StyleId = string.IsNullOrEmpty(prev.StyleId) ? c.StyleId : prev.StyleId;
            c.StyleOptions = new Dictionary<string, string>(prev.StyleOptions ?? new Dictionary<string, string>());
            c.GeometryLevels = (int[])(prev.GeometryLevels ?? c.GeometryLevels).Clone();
            if (prev.IsService)
            {
                // A service draft stays one (whatever the lot is zoned as): same type and template.
                Architecte.Core.Generation.BuildingProfile.SetServiceType(c, Architecte.Core.Generation.BuildingProfile.ServiceTypeOf(prev));
                c.Template = prev.Template ?? "";
            }
            if (string.IsNullOrEmpty(prev.Id) && _lotDraft)
            {
                c.Name = prev.Name;
                c.Seed = prev.Seed;
                if (prev.LayoutMode == LayoutMode.Manual && prev.Cells != null)
                {
                    c.Cells = Architecte.Core.Placement.BuildPlan.ResizeCells(prev.Cells, prev.Width, prev.Depth, c.Width, c.Depth);
                    c.LayoutMode = c.Cells != null && c.Cells.Any(f => f != CellFunction.Empty) ? LayoutMode.Manual : LayoutMode.Auto;
                    if (c.LayoutMode == LayoutMode.Auto) c.Cells = null;
                }
            }
            if (string.IsNullOrWhiteSpace(c.Name))
            {
                var library = ArchitecteServices.Library;
                c.Name = Architecte.Core.Placement.BuildPlan.DefaultName(library?.Designs.Select(d => d.Name) ?? Enumerable.Empty<string>());
            }
            _lotDraft = true;
            ReplaceDraft(c);
            _shareCode.Value = "";
        }

        /// <summary>Toolbar shortcut tile (or the autotest): the draft becomes an unsaved service design of that type
        /// (lot, style and seed of the current draft kept), the panel opens on New building. False for an unknown type.</summary>
        public bool PrepareNewService(string serviceTypeId)
        {
            var type = Architecte.Core.Generation.ServiceTypes.ById(serviceTypeId);
            if (type == null) { Mod.Log.Warn($"[Architecte] Unknown service type '{serviceTypeId}'"); return false; }
            var prev = _working;
            var c = NewConfig();
            c.Width = prev.Width;
            c.Depth = prev.Depth;
            c.StyleId = string.IsNullOrEmpty(prev.StyleId) ? c.StyleId : prev.StyleId;
            Architecte.Core.Generation.BuildingProfile.SetServiceType(c, type);
            var library = ArchitecteServices.Library;
            c.Name = Architecte.Core.Placement.BuildPlan.DefaultName(library?.Designs.Select(d => d.Name) ?? Enumerable.Empty<string>());
            _lotDraft = false;
            ReplaceDraft(c);
            _shareCode.Value = "";
            _newRequest.Value = _newRequest.Value + 1;
            _panelOpen.Value = true;
            World.GetOrCreateSystemManaged<Game.Tools.ToolSystem>().selected = Unity.Entities.Entity.Null;
            Mod.Log.Info($"[Architecte] New building preset for service type '{type.Id}' (template '{type.DefaultTemplate}')");
            return true;
        }

        public int NewRequestSerial => _newRequest.Value;

        /// <summary>Architecte plot (lot-first Platter route): opens the panel on New building with this draft (a
        /// plot's stored draft, not a library design). Clears the selection like the info panel's Edit button.</summary>
        public void OpenDraftEditor(BuildingConfig draft)
        {
            _lotDraft = false;
            ReplaceDraft(Copy(draft));
            _shareCode.Value = "";
            _newRequest.Value = _newRequest.Value + 1;
            _panelOpen.Value = true;
            World.GetOrCreateSystemManaged<Game.Tools.ToolSystem>().selected = Unity.Entities.Entity.Null;
        }

        /// <summary>Copy of the draft being edited (AutoTest harness).</summary>
        public BuildingConfig CurrentDraft => Copy(_working);

        /// <summary>Replaces the draft content but keeps it the same draft (like the UI's SetDraft; AutoTest harness).</summary>
        public void SetDraftConfig(BuildingConfig config)
        {
            _working = Copy(config);
            _draft.Value = ToDto(_working, _revision);
            _previewDirty = true;
        }

        /// <summary>Saves the current draft as a NEW design (always a fresh id, so a unique building never changes the
        /// lot size of a registered prefab) and returns the stored copy, or null when the library isn't ready.</summary>
        public BuildingConfig? SaveDraftForBuild()
        {
            var library = RequireLibrary();
            if (library == null) return null;
            var config = Copy(_working);
            config.Id = "";
            if (string.IsNullOrWhiteSpace(config.Name))
                config.Name = Architecte.Core.Placement.BuildPlan.DefaultName(library.Designs.Select(d => d.Name));
            var stored = library.Save(config);
            _designsDirty = true;
            DraftChoices.Record(stored);
            // The next lot starts a new draft; this one is done.
            _lotDraft = false;
            return Copy(stored);
        }

        private void NewDesign()
        {
            _lotDraft = false;
            ReplaceDraft(NewConfig());
            _shareCode.Value = "";
        }

        private void EditDesign(string id)
        {
            var library = RequireLibrary();
            var config = library?.Get(id);
            if (library == null)
            {
                return;
            }

            if (config == null)
            {
                Status("Status.NotFound", true, id);
                return;
            }

            _lotDraft = false;
            ReplaceDraft(Copy(config));
            _shareCode.Value = "";
        }

        private void DuplicateDesign(string id)
        {
            var library = RequireLibrary();
            if (library == null)
            {
                return;
            }

            var source = library.Get(id);
            if (source == null)
            {
                Status("Status.NotFound", true, id);
                return;
            }

            var copy = Copy(source);
            copy.Id = "";
            copy.Name = string.IsNullOrEmpty(source.Name) ? "" : source.Name + " (2)";
            var stored = library.Save(copy);
            ReplaceDraft(Copy(stored));
            _designsDirty = true;
            Status("Status.Duplicated", false, stored.Name);
        }

        private void DeleteDesign(string id)
        {
            var library = RequireLibrary();
            if (library == null || string.IsNullOrEmpty(id))
            {
                return;
            }

            library.Delete(id);
            Assets.DesignThumbnails.Delete(id);
            _designsDirty = true;
            if (_working.Id == id)
            {
                // Keep the content so the player can save it again; it is no longer in the library.
                var detached = Copy(_working);
                detached.Id = "";
                ReplaceDraft(detached);
            }

            Status("Status.Deleted");
        }

        private void SaveDraft(bool asNew)
        {
            var library = RequireLibrary();
            if (library == null)
            {
                return;
            }

            var config = Copy(_working);
            if (asNew)
            {
                config.Id = "";
            }

            if (string.IsNullOrWhiteSpace(config.Name))
            {
                config.Name = "Building " + (library.Designs.Count + 1).ToString(CultureInfo.InvariantCulture);
            }

            var stored = library.Save(config);
            ReplaceDraft(Copy(stored));
            _designsDirty = true;
            Status("Status.Saved", false, stored.Name);
        }

        private void ExportCode(string id)
        {
            var library = RequireLibrary();
            if (library == null)
            {
                return;
            }

            if (string.IsNullOrEmpty(id))
            {
                id = _working.Id;
            }

            if (string.IsNullOrEmpty(id) || library.Get(id) == null)
            {
                Status("Status.SaveFirst", true);
                return;
            }

            _shareCode.Value = library.ExportShareCode(id);
            Status("Status.Exported");
        }

        private void ImportCode(string code)
        {
            var library = RequireLibrary();
            if (library == null)
            {
                return;
            }

            try
            {
                var config = library.ImportShareCode((code ?? "").Trim());
                _lotDraft = false;
                ReplaceDraft(Copy(config));
                Status("Status.Imported", false, config.Name);
            }
            catch (FormatException e)
            {
                Status("Status.InvalidCode", true, e.Message);
            }
        }

        // ---- helpers

        private IDesignLibrary? RequireLibrary()
        {
            var library = ArchitecteServices.Library;
            if (library == null)
            {
                Status("Status.NotReady", true);
            }

            return library;
        }

        private void Guard(Action action)
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                Mod.Log.Warn($"UI action failed: {e}");
                Status("Status.Error", true, e.Message);
            }
        }

        private void Status(string key, bool isError = false, string detail = "")
        {
            _status.Value = new StatusDto { Seq = ++_statusSeq, IsError = isError, Key = key, Detail = detail ?? "" };
        }

        /// <summary>Replaces the draft from the C# side: bumps the revision so the UI drops its local copy.</summary>
        private void ReplaceDraft(BuildingConfig config)
        {
            _working = config;
            _revision++;
            _draft.Value = ToDto(_working, _revision);
            _previewDirty = true;
            try { DraftReplaced?.Invoke(); }
            catch (Exception e) { Mod.Log.Warn($"[Architecte] DraftReplaced handler failed: {e}"); }
        }

        private void RecomputePreview()
        {
            var previewer = ArchitecteServices.Previewer;
            if (previewer == null)
            {
                _preview.Value = null!;
                return;
            }

            try
            {
                _preview.Value = ToDto(previewer.Preview(Copy(_working)));
            }
            catch (Exception e)
            {
                Mod.Log.Warn($"Preview failed: {e}");
                _preview.Value = new PreviewDto { Width = _working.Width, Depth = _working.Depth, Error = e.Message };
            }
        }

        private void PublishDesigns()
        {
            var library = ArchitecteServices.Library;
            if (library == null)
            {
                _designs.Value = new DesignSummaryDto[0];
                return;
            }

            _designs.Value = library.Designs
                .Select(d => new DesignSummaryDto
                {
                    Id = d.Id,
                    Name = d.Name,
                    Width = d.Width,
                    Depth = d.Depth,
                    Zone = (int)d.Zone,
                    Density = (int)d.Density,
                    StyleId = d.StyleId,
                    Thumb = Assets.DesignThumbnails.CardUrl(d.Id),
                    ServiceType = Architecte.Core.Generation.BuildingProfile.ServiceTypeOf(d)?.Id ?? "",
                })
                .OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(d => d.Id, StringComparer.Ordinal)
                .ToArray();
        }

        private void PublishServiceTypes()
        {
            _serviceTypes.Value = Architecte.Core.Generation.ServiceTypes.All.Select(t =>
            {
                var tpl = Prefabs.ServicePrefabBuilder.Template(t.DefaultTemplate, t);
                return new ServiceTypeDto
                {
                    Id = t.Id,
                    Template = t.DefaultTemplate,
                    Available = tpl != null,
                    Category = tpl?.Group != null ? tpl.Group.name : t.ToolbarCategory,
                };
            }).ToArray();
        }

        private void PublishStyles()
        {
            _styleProvider = ArchitecteServices.StyleProvider;
            _stylesPublished = true;
            IEnumerable<KeyValuePair<string, string>> styles = ArchitecteServices.DefaultStyles;
            try
            {
                styles = _styleProvider?.Invoke() ?? styles;
            }
            catch (Exception e)
            {
                Mod.Log.Warn($"Style provider failed: {e}");
            }

            _styles.Value = styles.Select(s => new StyleDto
            {
                Id = s.Key,
                Name = s.Value,
                MassingToggle = Architecte.Core.Styles.StyleRegistry.Default.GetOrDefault(s.Key) is Architecte.Core.Styles.StyleBase sb && sb.SupportsMassingToggle,
            }).ToArray();
        }

        private static BuildingConfig NewConfig()
        {
            var c = new BuildingConfig
            {
                Width = 2,
                Depth = 3,
                Zone = ZoneKind.Residential,
                Density = Density.Medium,
                StyleId = "vanilla",
                Seed = RandomSeed(),
                LayoutMode = LayoutMode.Auto,
            };
            // New designs always store the choice (the UI re-picks the zone's default while it's untouched).
            Architecte.Core.Layout.ParkingModes.Set(c, Architecte.Core.Layout.ParkingModes.DefaultFor(c.Zone, c.Density));
            return c;
        }

        /// <summary>UI-only randomness (choosing a seed), not part of generation.</summary>
        private static ulong RandomSeed() => BitConverter.ToUInt64(Guid.NewGuid().ToByteArray(), 0) & ((1UL << 53) - 1);

        internal static BuildingConfig Copy(BuildingConfig c) => c.Clone();

        internal static DraftDto ToDto(BuildingConfig c, int revision)
        {
            var count = c.Width * c.Depth;
            var cells = new int[count];
            var parking = Architecte.Core.Layout.ParkingModes.Resolve(c); // legacy designs: their mapped mode
            if (c.LayoutMode == LayoutMode.Manual && c.Cells != null)
            {
                for (var i = 0; i < count && i < c.Cells.Length; i++)
                {
                    cells[i] = (int)c.Cells[i];
                }
            }

            return new DraftDto
            {
                Revision = revision,
                Id = c.Id ?? "",
                Name = c.Name ?? "",
                Width = c.Width,
                Depth = c.Depth,
                Zone = (int)c.Zone,
                Density = (int)c.Density,
                StyleId = c.StyleId ?? "vanilla",
                Seed = c.Seed.ToString(CultureInfo.InvariantCulture),
                Cells = cells,
                GeometryLevels = (int[])(c.GeometryLevels ?? new[] { 1, 3, 5 }).Clone(),
                Stepped = !Architecte.Core.Styles.StyleBase.IsVertical(c),
                GrowNaturally = Architecte.Core.Placement.GrowthPolicy.IsNatural(c),
                ParkingMode = (int)parking,
                BasementParking = Architecte.Core.Layout.ParkingModes.LevelsSetting(c, parking),
                Kind = (int)c.Kind,
                ServiceType = Architecte.Core.Generation.BuildingProfile.ServiceTypeOf(c)?.Id ?? "",
                MinFloors = c.MinFloors,
                MaxFloors = c.MaxFloors,
            };
        }

        /// <summary>Applies UI-editable fields onto a copy of <paramref name="baseConfig"/> (keeps Id, StyleOptions,
        /// versions). Values are clamped; a wrong-sized cell array is resized/ignored.</summary>
        internal static BuildingConfig Apply(BuildingConfig baseConfig, DraftDto dto)
        {
            var c = Copy(baseConfig);
            c.Name = dto.Name ?? "";
            c.Width = Clamp(dto.Width, MinWidth, MaxWidth);
            c.Depth = Clamp(dto.Depth, MinDepth, MaxDepth);
            c.Zone = Enum.IsDefined(typeof(ZoneKind), (byte)Clamp(dto.Zone, 0, 255)) ? (ZoneKind)dto.Zone : c.Zone;
            c.Density = Enum.IsDefined(typeof(Density), (byte)Clamp(dto.Density, 0, 255)) ? (Density)dto.Density : c.Density;
            if (!string.IsNullOrEmpty(dto.StyleId))
            {
                c.StyleId = dto.StyleId;
            }

            if (dto.Stepped) c.StyleOptions.Remove(Architecte.Core.Styles.StyleBase.MassingOptionKey);
            else c.StyleOptions[Architecte.Core.Styles.StyleBase.MassingOptionKey] = Architecte.Core.Styles.StyleBase.MassingVertical;
            Architecte.Core.Placement.GrowthPolicy.Set(c, dto.GrowNaturally);
            if (dto.ParkingMode == (int)Architecte.Core.Layout.ParkingMode.Surface || dto.ParkingMode == (int)Architecte.Core.Layout.ParkingMode.Underground)
            {
                // Cells are not converted here: the UI converts Parking cells when switching to Underground; any left
                // (shared JSON) are built as open space with a warning (core ParkingModes / AutoLayoutGenerator).
                Architecte.Core.Layout.ParkingModes.Set(c, (Architecte.Core.Layout.ParkingMode)dto.ParkingMode,
                    Clamp(dto.BasementParking, -1, Architecte.Core.Layout.BasementParking.MaxLevels));
            }
            else
            {
                Architecte.Core.Layout.BasementParking.SetSetting(c, Clamp(dto.BasementParking, -1, Architecte.Core.Layout.BasementParking.MaxLevels));
            }

            if (ulong.TryParse(dto.Seed, NumberStyles.None, CultureInfo.InvariantCulture, out var seed))
            {
                // A new seed means a new auto layout anyway: an older design moves to the current planner with it
                // (an unchanged seed keeps its generator version, so it regenerates identically).
                if (seed != c.Seed) c.GeneratorVersion = BuildingConfig.CurrentGeneratorVersion;
                c.Seed = seed;
            }

            var count = c.Width * c.Depth;
            var cells = new CellFunction[count];
            var any = false;
            if (dto.Cells != null && dto.Cells.Length == count)
            {
                for (var i = 0; i < count; i++)
                {
                    var v = dto.Cells[i];
                    var fn = Enum.IsDefined(typeof(CellFunction), (byte)Clamp(v, 0, 255)) ? (CellFunction)v : CellFunction.Empty;
                    cells[i] = fn;
                    any |= fn != CellFunction.Empty;
                }
            }

            c.LayoutMode = any ? LayoutMode.Manual : LayoutMode.Auto;
            c.Cells = any ? cells : null;

            var levels = (dto.GeometryLevels ?? new int[0]).Where(l => l >= 1 && l <= 5).Append(1).Distinct().OrderBy(l => l).ToArray();
            c.GeometryLevels = levels;

            // Service type last: it overrides zone, density, levels and parking with the type's profile.
            var type = Architecte.Core.Generation.ServiceTypes.ById(dto.ServiceType);
            if (dto.Kind == (int)BuildingKind.Service && type != null)
            {
                var keepTemplate = baseConfig.IsService && Architecte.Core.Generation.BuildingProfile.ServiceTypeOf(baseConfig) == type ? baseConfig.Template : "";
                Architecte.Core.Generation.BuildingProfile.SetServiceType(c, type);
                c.Template = keepTemplate ?? "";
            }
            else if (dto.Kind < 0 && c.IsService)
            {
                var keep = c.Template;
                Architecte.Core.Generation.BuildingProfile.SetServiceType(c, Architecte.Core.Generation.BuildingProfile.ServiceTypeOf(c));
                c.Template = keep ?? "";
            }
            else if (dto.Kind == (int)BuildingKind.Growable && c.IsService)
            {
                Architecte.Core.Generation.BuildingProfile.SetServiceType(c, null);
                c.Zone = Enum.IsDefined(typeof(ZoneKind), (byte)Clamp(dto.Zone, 0, 255)) ? (ZoneKind)dto.Zone : ZoneKind.Residential;
            }

            // Floor range (growables; 0 / 0 = automatic), fitted to the final zone/density (a density change can lower the cap).
            c.MinFloors = c.IsService ? 0 : System.Math.Max(0, dto.MinFloors);
            c.MaxFloors = c.IsService ? 0 : System.Math.Max(0, dto.MaxFloors);
            Architecte.Core.Generation.FloorRange.Clamp(c);
            return c;
        }

        internal static PreviewDto ToDto(DesignPreview p)
        {
            return new PreviewDto
            {
                Width = p.Width,
                Depth = p.Depth,
                Cells = (p.Cells ?? new byte[0]).Select(b => (int)b).ToArray(),
                Levels = (p.Levels ?? new List<LevelPreview>())
                    .Select(l => new LevelPreviewDto
                    {
                        Level = l.Level,
                        HeightMeters = l.HeightMeters,
                        Floors = l.Floors,
                        Households = l.Households,
                        Jobs = l.Jobs,
                        Triangles = l.Triangles,
                        BasementParking = l.BasementParking,
                        Boxes = (l.Boxes ?? new List<MassBox>())
                            .Select(b => new MassBoxDto { X0 = b.X0, Z0 = b.Z0, X1 = b.X1, Z1 = b.Z1, Base = b.Base, Top = b.Top, Floors = b.Floors })
                            .ToArray(),
                    })
                    .ToArray(),
                Warnings = (p.Warnings ?? new List<string>()).ToArray(),
                Error = "",
                ParkingSpots = p.ParkingSpots,
                RearParkingSpots = p.RearParkingSpots,
                BasementLevels = p.BasementLevels,
                ServiceStats = (p.ServiceStats ?? new List<KeyValuePair<string, string>>()).Select(kv => new ServiceStatDto { Key = kv.Key, Text = kv.Value }).ToArray(),
                ServiceTemplate = p.ServiceTemplate ?? "",
                ServiceRatio = p.ServiceRatio,
                FloorsMin = p.FloorsMin,
                FloorsMax = p.FloorsMax,
                FloorsCap = p.FloorsCap,
            };
        }

        private static int Clamp(int v, int min, int max) => v < min ? min : v > max ? max : v;
    }
}
