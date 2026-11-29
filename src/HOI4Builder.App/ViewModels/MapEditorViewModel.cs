using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Map;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.ViewModels;

public enum MapMode
{
    Political,
    States,
    Provinces,
    Terrain,
}

public sealed record MapModeOption(MapMode Mode, string Title);

// What a left click or drag on the map does.
public enum MapTool
{
    Select,
    Owner,
    AddCore,
    RemoveCore,
    AddClaim,
    RemoveClaim,
    Controller,
}

public sealed record MapToolOption(MapTool Tool, string Title, string Hint);

public sealed record CountryOption(string Tag, string Display)
{
    public override string ToString() => Display;
}

// a core or claim row in the selection panel
public sealed record TagRow(string Tag, string Display, bool IsCore);

public partial class MapEditorViewModel : ViewModelBase
{
    private static readonly int SeaColor = MapRenderer.Argb(0x1f, 0x3b, 0x5c);
    private static readonly int LakeColor = MapRenderer.Argb(0x3f, 0x6f, 0x9a);
    private static readonly int UnownedColor = MapRenderer.Argb(0x8a, 0x8a, 0x80);
    private static readonly int ImpassableColor = MapRenderer.Argb(0x4a, 0x4a, 0x48);
    private static readonly int UnknownColor = MapRenderer.Argb(0xff, 0x00, 0xff);

    private static readonly Dictionary<string, int> TerrainColors = new(StringComparer.Ordinal)
    {
        ["plains"] = MapRenderer.Argb(0xb8, 0xc4, 0x7a),
        ["forest"] = MapRenderer.Argb(0x3f, 0x7a, 0x3a),
        ["hills"] = MapRenderer.Argb(0xa8, 0x8f, 0x5a),
        ["mountain"] = MapRenderer.Argb(0x8a, 0x7d, 0x72),
        ["jungle"] = MapRenderer.Argb(0x2a, 0x5c, 0x2a),
        ["marsh"] = MapRenderer.Argb(0x5e, 0x7a, 0x6a),
        ["desert"] = MapRenderer.Argb(0xe0, 0xc8, 0x8a),
        ["urban"] = MapRenderer.Argb(0x9a, 0x9a, 0xa8),
    };

    private readonly ModProject _project;
    private bool _loadStarted;
    private int[]? _pixels;
    private int? _pendingState;

    // the brush stroke in progress: one command per state, pushed to the history as one step
    private readonly List<IEditCommand> _stroke = new();
    private readonly HashSet<int> _strokeStates = new();

    public MapEditorViewModel(ModProject project)
    {
        _project = project;
        _selectedMode = Modes[0];
        _selectedTool = Tools[0];
        project.History.Changed += OnHistoryChanged;
    }

    public IReadOnlyList<MapModeOption> Modes { get; } = new[]
    {
        new MapModeOption(MapMode.Political, "Political"),
        new MapModeOption(MapMode.States, "States"),
        new MapModeOption(MapMode.Provinces, "Provinces"),
        new MapModeOption(MapMode.Terrain, "Terrain"),
    };

    public IReadOnlyList<MapToolOption> Tools { get; } = new[]
    {
        new MapToolOption(MapTool.Select, "Select", "Click a province to select its state."),
        new MapToolOption(MapTool.Owner, "Paint owner", "Click or drag over states to give them to the country."),
        new MapToolOption(MapTool.AddCore, "Add core", "Click or drag to make the states cores of the country."),
        new MapToolOption(MapTool.RemoveCore, "Remove core", "Click or drag to remove the country's cores."),
        new MapToolOption(MapTool.AddClaim, "Add claim", "Click or drag to give the country claims on the states."),
        new MapToolOption(MapTool.RemoveClaim, "Remove claim", "Click or drag to remove the country's claims."),
        new MapToolOption(MapTool.Controller, "Paint controller", "Click or drag to have the country occupy the states at the start."),
    };

    [ObservableProperty]
    private MapModeOption _selectedMode = null!;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPainting), nameof(ToolHint))]
    private MapToolOption _selectedTool = null!;

    public bool IsPainting => SelectedTool is { Tool: not MapTool.Select };
    public string ToolHint => SelectedTool?.Hint ?? "";

    // every country the map knows: the game's tags plus the project's own
    public ObservableCollection<CountryOption> Countries { get; } = new();

    [ObservableProperty]
    private CountryOption? _brushCountry;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMap))]
    private MapData? _map;

    public bool HasMap => Map != null;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private string _statusText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => Error != null;

    [ObservableProperty]
    private string _hoverText = "";

    [ObservableProperty]
    private string _editCountText = "";

    // ---- selection ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    private int _selectedProvince;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasState))]
    private StateInfo? _selectedState;

    public bool HasSelection => SelectedProvince > 0;
    public bool HasState => SelectedState is { Owner: not null };

    [ObservableProperty] private string _provinceText = "";
    [ObservableProperty] private string _stateTitle = "";
    [ObservableProperty] private string _stateDetails = "";
    [ObservableProperty] private bool _isEdited;

    public ObservableCollection<TagRow> Cores { get; } = new();
    public ObservableCollection<TagRow> Claims { get; } = new();

    private bool _syncingPanel;

    [ObservableProperty] private CountryOption? _panelOwner;
    [ObservableProperty] private CountryOption? _panelController;   // null = the owner
    [ObservableProperty] private CountryOption? _coreToAdd;
    [ObservableProperty] private CountryOption? _claimToAdd;

    // the rendered map: full pixels, its size, and the rectangle that changed (null = all)
    public event Action<int[], int, int, PixelBox?>? PixelsChanged;

    // ---- loading ----

    // Called when the page is first shown; the map is only read from disk then.
    public void EnsureLoaded()
    {
        if (_loadStarted)
            return;
        _loadStarted = true;
        _ = LoadAsync();
    }

    [RelayCommand]
    private Task Reload()
    {
        _loadStarted = true;
        BaseGameIndex.ClearCache();
        return LoadAsync();
    }

    private async Task LoadAsync()
    {
        IsLoading = true;
        Error = null;
        StatusText = "Loading the map...";

        var folders = MapData.SourceFolders(_project);
        var warnings = new List<string>();

        try
        {
            var sw = Stopwatch.StartNew();
            var map = await Task.Run(() => MapData.Load(folders, warnings,
                text => Avalonia.Threading.Dispatcher.UIThread.Post(() => StatusText = text)));

            Map = map;
            _pixels = new int[map.Provinces.Width * map.Provinces.Height];
            SelectedMode ??= Modes[0];
            SelectedTool ??= Tools[0];
            SyncCountries();
            SelectProvince(0);

            if (_pendingState is { } pending)
            {
                _pendingState = null;
                SelectState(pending);
            }

            Redraw();
            UpdateEditCount();

            StatusText = $"{map.Definitions.Count} provinces, {map.States.Count} states, loaded in {sw.Elapsed.TotalSeconds:0.0} s" +
                         (warnings.Count > 0 ? $", {warnings.Count} warnings (first: {warnings[0]})" : "");
        }
        catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Error = ex.Message;
            StatusText = "";
        }
        finally
        {
            IsLoading = false;
        }
    }

    // A health issue's link: show a state, and/or get ready to paint for a country.
    public void ShowIssue(int? stateId, string? tag)
    {
        if (tag != null)
        {
            SelectedTool = Tools.First(t => t.Tool == MapTool.Owner);
            BrushCountry = Countries.FirstOrDefault(c => c.Tag == tag) ?? BrushCountry;
        }

        if (stateId is { } id)
        {
            if (Map is null)
                _pendingState = id;
            else
                SelectState(id);
        }
    }

    private void SelectState(int stateId)
    {
        if (Map?.States.FirstOrDefault(s => s.Id == stateId) is { Provinces.Count: > 0 } state)
            SelectProvince(state.Provinces[0]);
    }

    private void SyncCountries()
    {
        if (Map is not { } map)
            return;

        var wanted = map.CountryNames.Keys
            .Concat(_project.Countries.Select(c => c.Tag))
            .Distinct()
            .OrderBy(t => t, StringComparer.Ordinal)
            .Select(t => new CountryOption(t, $"{t} - {CountryName(t)}"))
            .ToList();

        if (wanted.SequenceEqual(Countries))
            return;

        var brush = BrushCountry?.Tag;
        Countries.Clear();
        foreach (var c in wanted)
            Countries.Add(c);

        BrushCountry = Countries.FirstOrDefault(c => c.Tag == brush)
                       ?? Countries.FirstOrDefault(c => _project.Countries.Any(p => p.Tag == c.Tag))
                       ?? Countries.FirstOrDefault();
    }

    partial void OnSelectedModeChanged(MapModeOption value) => Redraw();

    private void OnHistoryChanged()
    {
        if (Map is null)
            return;

        SyncCountries();
        SelectProvince(SelectedProvince, redraw: false);
        UpdateEditCount();
        Redraw();
    }

    private void UpdateEditCount() =>
        EditCountText = _project.StateEdits.Count == 0 ? "No states changed" : $"{_project.StateEdits.Count} states changed";

    // ---- interaction ----

    public void SelectProvince(int provinceId) => SelectProvince(provinceId, redraw: true);

    private void SelectProvince(int provinceId, bool redraw)
    {
        if (Map is not { } map)
            return;

        var definition = provinceId > 0 && provinceId < map.DefinitionById.Length ? map.DefinitionById[provinceId] : null;
        SelectedProvince = definition is null ? 0 : provinceId;
        SelectedState = definition is null ? null : map.StateOfProvince(provinceId);

        ProvinceText = definition is null
            ? ""
            : $"Province {definition.Id}: {definition.Kind.ToString().ToLowerInvariant()}, {definition.Terrain}" +
              (definition.Coastal ? ", coastal" : "") + $", continent {definition.Continent}";

        SyncPanel();

        if (redraw)
            Redraw();
    }

    // Fills the selection panel from the selected state's effective ownership.
    private void SyncPanel()
    {
        _syncingPanel = true;
        try
        {
            Cores.Clear();
            Claims.Clear();

            if (SelectedState is { } state)
            {
                var o = StateEditing.Effective(_project, state);
                IsEdited = _project.StateEdits.ContainsKey(state.Id);
                StateTitle = $"{state.Name} (state {state.Id})";
                StateDetails = $"{state.Category}, manpower {state.Manpower:N0}, {state.Provinces.Count} provinces" +
                               (state.Impassable ? ", impassable" : "") + $"\n{state.FileName}";

                PanelOwner = o is null ? null : Option(o.Owner);
                PanelController = o?.Controller is { } c ? Option(c) : null;

                foreach (var t in o?.Cores ?? Array.Empty<string>())
                    Cores.Add(new TagRow(t, $"{t} - {CountryName(t)}", true));
                foreach (var t in o?.Claims ?? Array.Empty<string>())
                    Claims.Add(new TagRow(t, $"{t} - {CountryName(t)}", false));
            }
            else
            {
                IsEdited = false;
                StateTitle = SelectedProvince > 0 ? "No state (sea or unassigned)" : "";
                StateDetails = "";
                PanelOwner = null;
                PanelController = null;
            }

            CoreToAdd = null;
            ClaimToAdd = null;
        }
        finally
        {
            _syncingPanel = false;
        }
    }

    private CountryOption Option(string tag) =>
        Countries.FirstOrDefault(c => c.Tag == tag) ?? new CountryOption(tag, $"{tag} - {CountryName(tag)}");

    public void Hover(int provinceId)
    {
        if (Map is not { } map || provinceId <= 0 || provinceId >= map.DefinitionById.Length || map.DefinitionById[provinceId] is null)
        {
            HoverText = "";
            return;
        }

        var state = map.StateOfProvince(provinceId);
        var owner = state is null ? null : StateEditing.Effective(_project, state)?.Owner;
        HoverText = state is null
            ? $"Province {provinceId}"
            : $"Province {provinceId} · {state.Name} ({state.Id}) · {(owner is null ? "no owner" : $"{owner} - {CountryName(owner)}")}";
    }

    private string CountryName(string tag)
    {
        if (_project.FindCountry(tag) is { } country && country.Name != tag)
            return country.Name;
        return Map?.CountryNames.GetValueOrDefault(tag) ?? tag;
    }

    // ---- editing from the panel ----

    private void Edit(Func<StateOwnership, StateOwnership> change, string description)
    {
        if (SelectedState is not { } state)
            return;
        if (StateEditing.Change(_project, state, change, description) is { } command)
            _project.History.Execute(command);
    }

    partial void OnPanelOwnerChanged(CountryOption? value)
    {
        if (_syncingPanel || value is null || SelectedState is not { } s)
            return;
        Edit(o => o.WithOwner(value.Tag), $"Give {s.Name} to {value.Tag}");
    }

    partial void OnPanelControllerChanged(CountryOption? value)
    {
        if (_syncingPanel || SelectedState is not { } s)
            return;
        Edit(o => o.WithController(value?.Tag), value is null ? $"{s.Name} controlled by its owner" : $"{value.Tag} controls {s.Name}");
    }

    [RelayCommand]
    private void ClearController() => PanelController = null;

    partial void OnCoreToAddChanged(CountryOption? value)
    {
        if (_syncingPanel || value is null || SelectedState is not { } s)
            return;
        Edit(o => o.WithCore(value.Tag, true), $"Add {value.Tag} core on {s.Name}");
    }

    partial void OnClaimToAddChanged(CountryOption? value)
    {
        if (_syncingPanel || value is null || SelectedState is not { } s)
            return;
        Edit(o => o.WithClaim(value.Tag, true), $"Add {value.Tag} claim on {s.Name}");
    }

    [RelayCommand]
    private void RemoveTag(TagRow row)
    {
        if (SelectedState is not { } s)
            return;
        Edit(o => row.IsCore ? o.WithCore(row.Tag, false) : o.WithClaim(row.Tag, false),
            row.IsCore ? $"Remove {row.Tag} core on {s.Name}" : $"Remove {row.Tag} claim on {s.Name}");
    }

    [RelayCommand]
    private void RevertState()
    {
        if (SelectedState is { } s && _project.StateEdits.ContainsKey(s.Id))
            _project.History.Execute(new SetStateOwnershipCommand(_project, s.Id, null, $"Revert {s.Name} to the game's ownership"));
    }

    // ---- painting ----

    // Called for every province the pointer passes over during a paint stroke.
    public void Paint(int provinceId)
    {
        if (Map is not { } map || !IsPainting || BrushCountry is not { } brush)
            return;
        if (map.StateOfProvince(provinceId) is not { } state || !_strokeStates.Add(state.Id))
            return;

        var tag = brush.Tag;
        Func<StateOwnership, StateOwnership> change = SelectedTool.Tool switch
        {
            MapTool.Owner => o => o.WithOwner(tag),
            MapTool.AddCore => o => o.WithCore(tag, true),
            MapTool.RemoveCore => o => o.WithCore(tag, false),
            MapTool.AddClaim => o => o.WithClaim(tag, true),
            MapTool.RemoveClaim => o => o.WithClaim(tag, false),
            MapTool.Controller => o => o.WithController(tag),
            _ => o => o,
        };

        if (StateEditing.Change(_project, state, change, SelectedTool.Title) is not { } command)
            return;

        // applied now for feedback; the whole stroke enters the history when it ends
        command.Do();
        _stroke.Add(command);
        Redraw(map.BoundsOf(state).Grow(1, map.Provinces.Width, map.Provinces.Height));
    }

    public void EndStroke()
    {
        _strokeStates.Clear();
        if (_stroke.Count == 0)
            return;

        var description = $"{SelectedTool.Title} {BrushCountry?.Tag}: {_stroke.Count} state{(_stroke.Count == 1 ? "" : "s")}";
        var combined = StateEditing.Combine(_stroke, description)!;
        _stroke.Clear();

        // doing it again is harmless: each command stores a value rather than toggling one
        _project.History.Execute(combined);
    }

    // ---- drawing ----

    // a newly created view (after switching pages) needs the last frame again
    public void RepaintIfLoaded()
    {
        if (Map is { } map && _pixels != null)
            PixelsChanged?.Invoke(_pixels, map.Provinces.Width, map.Provinces.Height, null);
    }

    private void Redraw(PixelBox? region = null)
    {
        if (Map is not { } map || _pixels is null || SelectedMode is null)
            return;

        var style = BuildStyle(map, SelectedMode.Mode);
        if (region is { } box)
            MapRenderer.Render(map.Provinces, style, _pixels, box);
        else
            MapRenderer.Render(map.Provinces, style, _pixels);

        PixelsChanged?.Invoke(_pixels, map.Provinces.Width, map.Provinces.Height, region);
    }

    private MapStyle BuildStyle(MapData map, MapMode mode)
    {
        int count = map.Provinces.MaxId + 1;
        var colors = new int[count];
        colors[0] = UnknownColor;

        // effective ownership per state, worked out once per frame
        var ownership = new StateOwnership?[map.States.Count];
        for (int i = 0; i < map.States.Count; i++)
            ownership[i] = StateEditing.Effective(_project, map.States[i]);

        var ownerGroup = new int[count];
        var stateGroup = new int[count];
        var ownerIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        var colorCache = new Dictionary<string, int>(StringComparer.Ordinal);

        for (int id = 1; id < count; id++)
        {
            var d = map.DefinitionById[id];
            int si = map.StateIndexByProvince[id];
            var state = si >= 0 ? map.States[si] : null;
            var owner = si >= 0 ? ownership[si]?.Owner : null;

            stateGroup[id] = si;
            ownerGroup[id] = -1;

            if (owner != null)
            {
                if (!ownerIndex.TryGetValue(owner, out var oi))
                    ownerIndex[owner] = oi = ownerIndex.Count;
                ownerGroup[id] = oi;
            }

            if (d is null)
            {
                colors[id] = UnknownColor;
                continue;
            }

            colors[id] = d.Kind switch
            {
                ProvinceKind.Sea => SeaColor,
                ProvinceKind.Lake => LakeColor,
                _ => mode switch
                {
                    MapMode.Political => state is null ? UnownedColor
                        : state.Impassable ? ImpassableColor
                        : owner is { } tag ? (colorCache.TryGetValue(tag, out var c) ? c : colorCache[tag] = CountryColor(map, tag))
                        : UnownedColor,
                    MapMode.States => state is null ? UnownedColor : MapRenderer.ColorFor(state.Id),
                    MapMode.Provinces => MapRenderer.Argb(d.R, d.G, d.B),
                    MapMode.Terrain => TerrainColors.GetValueOrDefault(d.Terrain, UnownedColor),
                    _ => UnownedColor,
                },
            };
        }

        bool[]? highlight = null;
        if (SelectedState is { } selected)
        {
            highlight = new bool[count];
            foreach (var p in selected.Provinces)
            {
                if (p > 0 && p < count)
                    highlight[p] = true;
            }
        }
        else if (SelectedProvince > 0)
        {
            highlight = new bool[count];
            highlight[SelectedProvince] = true;
        }

        return mode switch
        {
            MapMode.Political => new MapStyle(colors) { MajorGroup = ownerGroup, MinorGroup = stateGroup, Highlight = highlight },
            MapMode.States => new MapStyle(colors) { MajorGroup = stateGroup, Highlight = highlight },
            MapMode.Provinces => new MapStyle(colors) { Highlight = highlight },
            _ => new MapStyle(colors) { MajorGroup = stateGroup, DrawMinorBorders = false, Highlight = highlight },
        };
    }

    // a country the project defines (or has re-coloured) uses the project's colour
    private int CountryColor(MapData map, string tag)
    {
        var country = _project.FindCountry(tag);
        bool baseGame = map.CountryColors.TryGetValue(tag, out var baseColor);

        if (country != null && (!baseGame || country.MapColor != new Country(tag, tag).MapColor))
            return MapRenderer.Argb(country.MapColor.R, country.MapColor.G, country.MapColor.B);

        return baseGame
            ? MapRenderer.Argb(baseColor.R, baseColor.G, baseColor.B)
            : MapRenderer.ColorFor(tag.Aggregate(0, (h, ch) => h * 31 + ch));
    }
}
