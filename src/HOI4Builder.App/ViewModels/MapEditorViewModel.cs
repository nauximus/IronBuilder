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
    TerrainTexture,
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

    // shapes
    ProvinceBrush,
    ProvinceFill,
    Merge,
    MoveToState,
    DrawProvince,
    DrawState,

    // terrain
    TerrainType,
    TerrainBrush,
    TerrainFill,
}

public sealed record MapToolOption(MapTool Tool, string Title, string Hint, string Group)
{
    public bool IsOwnership => Group == "Ownership";
    public bool IsShape => Group == "Shape";
    public bool IsTerrain => Group == "Terrain";

    // each map mode offers the tools for what it shows: ownership in Political, state shapes
    // in States, province shapes in Provinces, terrain in the two terrain modes
    public bool AvailableIn(MapMode mode) => Tool switch
    {
        MapTool.Select => true,
        MapTool.Owner or MapTool.AddCore or MapTool.RemoveCore or MapTool.AddClaim or MapTool.RemoveClaim or MapTool.Controller
            => mode == MapMode.Political,
        MapTool.MoveToState or MapTool.DrawState => mode == MapMode.States,
        MapTool.ProvinceBrush or MapTool.ProvinceFill or MapTool.Merge or MapTool.DrawProvince => mode == MapMode.Provinces,
        MapTool.TerrainType => mode == MapMode.Terrain,
        MapTool.TerrainBrush or MapTool.TerrainFill => mode == MapMode.TerrainTexture,
        _ => true,
    };
}

public sealed record KindOption(ProvinceKind Kind, string Title);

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

    // the brush stroke in progress: commands (one per state or province) and pixel changes,
    // pushed to the history as one step when the stroke ends
    private readonly List<IEditCommand> _stroke = new();
    private readonly HashSet<int> _strokeStates = new();
    private PixelStroke? _pixelStroke;
    private bool _strokeStarted;
    private int _appliedRevision = -1;
    private readonly Random _random = new();

    public MapEditorViewModel(ModProject project)
    {
        _project = project;
        _selectedMode = Modes[0];
        _selectedTool = Tools[0];
        _newKind = Kinds[0];
        Panel = new StateEditorViewModel(project, Countries, CountryName);
        project.History.Changed += OnHistoryChanged;
    }

    public IReadOnlyList<MapModeOption> Modes { get; } = new[]
    {
        new MapModeOption(MapMode.Political, "Political"),
        new MapModeOption(MapMode.States, "States"),
        new MapModeOption(MapMode.Provinces, "Provinces"),
        new MapModeOption(MapMode.Terrain, "Terrain"),
        new MapModeOption(MapMode.TerrainTexture, "Terrain texture"),
    };

    public IReadOnlyList<MapToolOption> Tools { get; } = new[]
    {
        new MapToolOption(MapTool.Select, "Select", "Click a province to select it and its state.", "Select"),

        new MapToolOption(MapTool.Owner, "Owner", "Click or drag over states to give them to the country.", "Ownership"),
        new MapToolOption(MapTool.AddCore, "Core +", "Click or drag to make the states cores of the country.", "Ownership"),
        new MapToolOption(MapTool.RemoveCore, "Core −", "Click or drag to remove the country's cores.", "Ownership"),
        new MapToolOption(MapTool.AddClaim, "Claim +", "Click or drag to give the country claims on the states.", "Ownership"),
        new MapToolOption(MapTool.RemoveClaim, "Claim −", "Click or drag to remove the country's claims.", "Ownership"),
        new MapToolOption(MapTool.Controller, "Controller", "Click or drag to have the country occupy the states at the start.", "Ownership"),

        new MapToolOption(MapTool.ProvinceBrush, "Brush", "Paint pixels with the brush province, moving province borders.", "Shape"),
        new MapToolOption(MapTool.ProvinceFill, "Fill", "Click to fill a connected area with the brush province.", "Shape"),
        new MapToolOption(MapTool.Merge, "Merge", "Click provinces to merge them into the selected province; their ids become free.", "Shape"),
        new MapToolOption(MapTool.MoveToState, "Move to state", "Click provinces to move them into the selected province's state. New state makes a state from the selected province.", "Shape"),
        new MapToolOption(MapTool.DrawProvince, "Draw province", ShapeHint + " Everything inside becomes a new province.", "Shape"),
        new MapToolOption(MapTool.DrawState, "Draw state", ShapeHint + " Land provinces mostly inside become a new state.", "Shape"),

        new MapToolOption(MapTool.TerrainType, "Terrain type", "Click provinces to give them the chosen terrain type.", "Terrain"),
        new MapToolOption(MapTool.TerrainBrush, "Texture brush", "Paint terrain.bmp, the ground the game draws.", "Terrain"),
        new MapToolOption(MapTool.TerrainFill, "Texture fill", "Click to fill a connected area of terrain.bmp.", "Terrain"),
    };

    public IReadOnlyList<KindOption> Kinds { get; } = new[]
    {
        new KindOption(ProvinceKind.Land, "Land"),
        new KindOption(ProvinceKind.Sea, "Sea"),
        new KindOption(ProvinceKind.Lake, "Lake"),
    };

    // terrain categories for province types, and terrain.bmp textures, from the game's files
    public ObservableCollection<string> TerrainCategories { get; } = new();
    public ObservableCollection<TerrainTexture> TerrainTextures { get; } = new();

    [ObservableProperty] private string? _selectedCategory;
    [ObservableProperty] private TerrainTexture? _selectedTexture;
    [ObservableProperty] private KindOption _newKind = null!;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BrushProvinceText))]
    private int _brushProvince;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BrushOutline))]
    private int _brushSize = 2;

    public string BrushProvinceText =>
        Map is null || BrushProvince <= 0 ? "No province picked"
        : Map.StateOfProvince(BrushProvince) is { } s ? $"Province {BrushProvince} ({s.Name})"
        : $"Province {BrushProvince}";

    public bool ShowCountryPicker => SelectedTool?.IsOwnership == true;
    public bool ShowProvinceOptions => SelectedTool?.Tool is MapTool.ProvinceBrush or MapTool.ProvinceFill;
    public bool ShowStateOptions => SelectedTool?.Tool is MapTool.MoveToState;
    private const string ShapeHint =
        "Click corners or drag freely; click the first corner, double-click or press Enter to finish. Esc cancels, Backspace takes back a point.";

    public bool IsLassoTool => SelectedTool?.Tool is MapTool.DrawState or MapTool.DrawProvince;
    public bool ShowKindPicker => SelectedTool?.Tool is MapTool.DrawProvince;

    // the brush circle drawn at the cursor, in map pixels; -1 when the tool has no brush
    public int BrushOutline => ShowBrushSize ? BrushSize : -1;

    public bool ShowBrushSize => SelectedTool?.Tool is MapTool.ProvinceBrush or MapTool.TerrainBrush;
    public bool ShowCategoryPicker => SelectedTool?.Tool is MapTool.TerrainType;
    public bool ShowTexturePicker => SelectedTool?.Tool is MapTool.TerrainBrush or MapTool.TerrainFill;

    [ObservableProperty]
    private MapModeOption _selectedMode = null!;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPainting), nameof(ToolHint), nameof(ShowCountryPicker), nameof(ShowProvinceOptions), nameof(ShowStateOptions), nameof(IsLassoTool), nameof(ShowKindPicker), nameof(BrushOutline),
        nameof(ShowBrushSize), nameof(ShowCategoryPicker), nameof(ShowTexturePicker))]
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
    private StateInfo? _selectedState;

    public bool HasSelection => SelectedProvince > 0;

    [ObservableProperty] private string _noStateText = "";

    [ObservableProperty] private string _provinceText = "";

    // owner, controller, cores and claims of the selected state
    public StateEditorViewModel Panel { get; }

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

            map.ApplyEdits(_project.MapEdits);
            _appliedRevision = _project.MapEdits.Revision;
            Map = map;
            _pixels = new int[map.Provinces.Width * map.Provinces.Height];

            TerrainCategories.Clear();
            foreach (var c in map.TerrainTypes.Categories.Where(c => !c.IsWater && c.Name != "unknown"))
                TerrainCategories.Add(c.Name);
            SelectedCategory ??= TerrainCategories.FirstOrDefault();
            TerrainTextures.Clear();
            foreach (var t in map.TerrainTypes.Textures)
                TerrainTextures.Add(t);
            SelectedTexture ??= TerrainTextures.FirstOrDefault();
            SelectedMode ??= Modes[0];
            SelectedTool ??= Tools[0];
            SyncTools();
            SyncCountries();
            var index = await Task.Run(() => BaseGameIndex.For(_project));
            Panel.SetGameLists(index);
            SelectProvince(0);

            if (_pendingState is { } pending)
            {
                _pendingState = null;
                SelectState(pending);
            }

            Redraw();
            UpdateEditCount();
            UpdateCrossings();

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
            if (SelectedMode?.Mode != MapMode.Political)
                SelectedMode = Modes.First(m => m.Mode == MapMode.Political);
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

    // Selects a state and asks the view to bring it into sight.
    private void SelectState(int stateId)
    {
        // the provinces it has now: a new state lists none in its file, and moved ones are gone
        if (Map is not { } map || map.States.FirstOrDefault(s => s.Id == stateId) is not { } state || map.ProvincesOf(state) is not { Count: > 0 } provinces)
            return;

        SelectProvince(provinces[0]);
        FocusRequested?.Invoke(map.BoundsOf(state));
    }

    // the view zooms to this rectangle of the map
    public event Action<PixelBox>? FocusRequested;

    private void SyncCountries()
    {
        if (Map is not { } map)
            return;

        var wanted = CountryOption.Build(map.CountryNames.Keys, _project, CountryName);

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

    partial void OnSelectedModeChanged(MapModeOption value)
    {
        OnPropertyChanged(nameof(IsStateMode));
        SyncTools();
        Redraw();
    }

    // the tools the toolbar shows for the current map mode
    public ObservableCollection<MapToolOption> VisibleTools { get; } = new();

    private void SyncTools()
    {
        var mode = SelectedMode?.Mode ?? MapMode.Political;
        var wanted = Tools.Where(t => t.AvailableIn(mode)).ToList();
        var keep = SelectedTool is { } current && wanted.Contains(current) ? current : wanted[0];

        if (!wanted.SequenceEqual(VisibleTools))
        {
            VisibleTools.Clear();     // the toolbar may drop its selection here; it is set again below
            foreach (var t in wanted)
                VisibleTools.Add(t);
        }
        SelectedTool = keep;
    }

    // Political and States work with whole states; the other modes with single provinces
    public bool IsStateMode => SelectedMode?.Mode is MapMode.Political or MapMode.States;

    // province modes: the selected province's state and region
    [ObservableProperty] private string _provinceTitle = "";
    [ObservableProperty] private string _provinceMembershipText = "";

    private void OnHistoryChanged()
    {
        if (Map is not { } map)
            return;

        // map edits changed (an edit, undo or redo): bring the live map in line
        if (_appliedRevision != _project.MapEdits.Revision)
        {
            map.ApplyEdits(_project.MapEdits);
            _appliedRevision = _project.MapEdits.Revision;
            OnPropertyChanged(nameof(BrushProvinceText));
            UpdateCrossings();
        }

        SyncCountries();
        SelectProvince(SelectedProvince, redraw: false);
        UpdateEditCount();
        Redraw();
    }

    // ---- X-crossings (four provinces meeting at one point) in the edited areas ----

    private List<(int X, int Y)> _crossings = new();
    private int _crossingIndex;

    [ObservableProperty] private string _crossingText = "";
    [ObservableProperty] private bool _hasCrossings;

    private void UpdateCrossings()
    {
        if (Map is not { } map)
            return;
        _crossings = XCrossings.InEdits(map, _project.MapEdits);
        _crossingIndex = 0;
        HasCrossings = _crossings.Count > 0;
        CrossingText = _crossings.Count switch
        {
            0 => "",
            1 => "1 X-crossing",
            var n => $"{n} X-crossings",
        };
    }

    // zooms to the next crossing and selects a province there
    [RelayCommand]
    private void NextCrossing()
    {
        if (Map is null || _crossings.Count == 0)
            return;
        var (x, y) = _crossings[_crossingIndex++ % _crossings.Count];
        SelectProvince(Map.Provinces.IdAt(x, y));
        FocusRequested?.Invoke(new PixelBox(x - 6, y - 6, x + 7, y + 7));
        StatusText = $"X-crossing at ({x}, {y}): four provinces meet at one point. Fix them all, or move a pixel with the brush.";
    }

    [RelayCommand]
    private void FixCrossings()
    {
        if (Map is not { } map)
            return;
        int before = _crossings.Count;
        if (XCrossings.Fix(map, _project.MapEdits) is { } command)
        {
            _project.History.Execute(command);
            StatusText = _crossings.Count == 0
                ? $"Fixed {before} X-crossings by moving one pixel each."
                : $"Fixed some X-crossings; {_crossings.Count} need fixing by hand.";
        }
    }

    private void UpdateEditCount()
    {
        var states = _project.StateEdits.Keys.Union(_project.StateDetailEdits.Keys).Count() switch
        {
            0 => "No states changed",
            1 => "1 state changed",
            var n => $"{n} states changed",
        };
        var added = _project.MapEdits.NewStates.Count switch
        {
            0 => "",
            1 => " · 1 new state",
            var n => $" · {n} new states",
        };
        EditCountText = states + added + (_project.MapEdits.IsEmpty ? "" : " · map edited");
    }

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
        ProvinceTitle = definition is null ? "" : $"Province {definition.Id}";
        var region = definition is null ? null : map.RegionOfProvince(provinceId);
        ProvinceMembershipText = definition is null
            ? ""
            : $"{definition.Kind.ToString().ToLowerInvariant()}, {definition.Terrain}" + (definition.Coastal ? ", coastal" : "") +
              $", continent {definition.Continent}, {map.Provinces.PixelCounts.ElementAtOrDefault(provinceId):N0} pixels" +
              (SelectedState is { } st ? $"\nState: {st.Name} ({st.Id})" : definition.Kind == ProvinceKind.Land ? "\nState: none" : "") +
              (region is null ? "\nStrategic region: none" : $"\nStrategic region {region.Id}");

        Panel.State = SelectedState;
        Panel.Sync();
        Panel.SuggestedProvince = SelectedProvince;
        CanCreateState = definition is { Kind: ProvinceKind.Land };
        OnPropertyChanged(nameof(TargetStateText));
        NoStateText = definition is not null && SelectedState is null ? "No state (sea or unassigned)" : "";

        if (redraw)
            Redraw();
    }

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

    // ---- painting ----

    [RelayCommand]
    private void UseSelectedProvince()
    {
        if (SelectedProvince > 0)
            BrushProvince = SelectedProvince;
    }

    // Defines a new province in the selected province's state and region, then picks it for the brush.
    [RelayCommand]
    private void NewProvince()
    {
        if (Map is not { } map)
            return;

        int stateId = SelectedState?.Id ?? 0;
        int regionId = map.RegionOfProvince(SelectedProvince)?.Id ?? 0;
        string terrain = NewKind.Kind switch
        {
            ProvinceKind.Sea => "ocean",
            ProvinceKind.Lake => "lakes",
            _ => SelectedCategory ?? "plains",
        };

        var (id, command) = MapOperations.NewProvince(_project, map, NewKind.Kind, terrain, 1, stateId, regionId, _random);
        _project.History.Execute(command);
        BrushProvince = id;
        SelectedTool = Tools.First(t => t.Tool == MapTool.ProvinceBrush);
        StatusText = regionId == 0
            ? $"Province {id} created. Select a province first next time so it gets that province's state and region."
            : $"Province {id} created; paint it with the brush or fill.";
    }

    // the state Move to state moves provinces into
    public string TargetStateText => SelectedState is { } s ? $"Into {s.Name} ({s.Id})" : "Select a province in the target state";

    [ObservableProperty] private bool _canCreateState;

    // Makes a new state out of the selected province, owned by whoever owns it now (or the
    // picked country), then switches to Move to state so more provinces can be clicked in.
    [RelayCommand]
    private void NewState()
    {
        if (Map is not { } map || SelectedProvince <= 0 || map.DefinitionById[SelectedProvince] is not { Kind: ProvinceKind.Land })
        {
            StatusText = "Select a land province first; the new state starts with it.";
            return;
        }

        var owner = (SelectedState is { } current ? StateEditing.Effective(_project, current)?.Owner : null) ?? BrushCountry?.Tag;
        if (owner is null)
        {
            StatusText = "Pick a country in the Owner tool first; the new state needs an owner.";
            return;
        }

        int province = SelectedProvince;
        var (id, command) = StateOperations.CreateState(_project, map, province, owner);
        _project.History.Execute(command);
        if (SelectedMode.Mode != MapMode.States)
            SelectedMode = Modes.First(m => m.Mode == MapMode.States);
        SelectedTool = Tools.First(t => t.Tool == MapTool.MoveToState);
        StatusText = $"State {id} made from province {province}. Click provinces to add them; name it on the right.";
    }

    // Draw state: the land provinces mostly inside the outline become a new state, owned by
    // whoever owns most of them now (or the picked country).
    public void DrawShape(IReadOnlyList<(double X, double Y)> outline)
    {
        if (SelectedTool?.Tool == MapTool.DrawProvince)
            DrawProvince(outline);
        else
            DrawState(outline);
    }

    // Draw province: every pixel inside the outline becomes a new province of the chosen kind.
    private void DrawProvince(IReadOnlyList<(double X, double Y)> outline)
    {
        if (Map is not { } map)
            return;

        if (MapOperations.DrawProvince(_project, map, outline, NewKind.Kind, _random) is not { } drawn)
        {
            StatusText = "The shape covers no pixels; draw a bigger one.";
            return;
        }

        _project.History.Execute(drawn.Command);
        SelectProvince(drawn.Id);
        BrushProvince = drawn.Id;
        StatusText = $"Province {drawn.Id} drawn ({map.Provinces.PixelCounts[drawn.Id]} pixels)" +
                     (drawn.Covered.Count > 0
                         ? $"; it covered province {string.Join(", ", drawn.Covered)} completely, so that id is free now."
                         : ".");
    }

    public void DrawState(IReadOnlyList<(double X, double Y)> outline)
    {
        if (Map is not { } map)
            return;

        var provinces = StateOperations.LandProvincesInside(map, outline);
        if (provinces.Count == 0)
        {
            StatusText = "No land province is mostly inside that border; draw around whole provinces.";
            return;
        }

        var owner = provinces
            .Select(p => map.StateOfProvince(p) is { } st ? StateEditing.Effective(_project, st)?.Owner : null)
            .OfType<string>()
            .GroupBy(t => t).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault()
            ?? BrushCountry?.Tag;
        if (owner is null)
        {
            StatusText = "Pick a country in the Owner tool first; the new state needs an owner.";
            return;
        }

        var (id, command) = StateOperations.CreateState(_project, map, provinces, owner);
        _project.History.Execute(command);
        SelectProvince(provinces[0]);
        StatusText = $"State {id} made from {provinces.Count} provinces; name it on the right.";
    }

    // Called for every point the pointer passes over during a stroke (x, y in map pixels).
    public void Paint(int x, int y, int provinceId)
    {
        if (Map is not { } map || !IsPainting)
            return;

        bool first = !_strokeStarted;
        _strokeStarted = true;
        var tool = SelectedTool.Tool;

        switch (tool)
        {
            case MapTool.Owner or MapTool.AddCore or MapTool.RemoveCore or MapTool.AddClaim or MapTool.RemoveClaim or MapTool.Controller:
                PaintOwnership(map, provinceId, tool);
                break;

            case MapTool.ProvinceBrush when BrushProvince > 0:
                PixelDab(map, terrain: false, s => s.Brush(x, y, BrushSize, BrushProvince));
                break;

            case MapTool.ProvinceFill when first && BrushProvince > 0:
                PixelDab(map, terrain: false, s => s.Fill(x, y, BrushProvince));
                break;

            case MapTool.Merge when provinceId > 0 && SelectedProvince > 0 && provinceId != SelectedProvince && _strokeStates.Add(provinceId):
                PixelDab(map, terrain: false, s => s.Replace(provinceId, SelectedProvince));
                break;

            case MapTool.MoveToState when provinceId > 0 && SelectedState is { } target && _strokeStates.Add(provinceId):
                ApplyNow(map, MapOperations.OverrideCommands(map, _project.MapEdits, provinceId, target.Id, null), provinceId);
                break;

            case MapTool.TerrainType when provinceId > 0 && SelectedCategory is { } category && _strokeStates.Add(provinceId)
                                          && map.DefinitionById[provinceId] is { Kind: ProvinceKind.Land } d:
                if (MapOperations.SetDefinition(map, _project.MapEdits, d with { Terrain = category }, "Terrain type") is { } c)
                    ApplyNow(map, new[] { c }, provinceId);
                break;

            case MapTool.TerrainBrush when SelectedTexture is { } texture && map.Terrain != null:
                PixelDab(map, terrain: true, s => s.Brush(x, y, BrushSize, texture.Index));
                break;

            case MapTool.TerrainFill when first && SelectedTexture is { } texture && map.Terrain != null:
                PixelDab(map, terrain: true, s => s.Fill(x, y, texture.Index));
                break;
        }
    }

    private void PaintOwnership(MapData map, int provinceId, MapTool tool)
    {
        if (BrushCountry is not { } brush)
            return;
        if (map.StateOfProvince(provinceId) is not { } state || !_strokeStates.Add(state.Id))
            return;

        var tag = brush.Tag;
        Func<StateOwnership, StateOwnership> change = tool switch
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

    // pixel changes go straight to the live map; only the changed area is redrawn
    private void PixelDab(MapData map, bool terrain, Action<PixelStroke> action)
    {
        _pixelStroke ??= new PixelStroke(map, _project.MapEdits, terrain);
        var before = _pixelStroke.Changed;
        action(_pixelStroke);
        if (_pixelStroke.Changed != before)
            Redraw(_pixelStroke.Changed.Grow(2, map.Provinces.Width, map.Provinces.Height));
    }

    // province-level edits (state, terrain type) are applied at once and kept for the stroke
    private void ApplyNow(MapData map, IEnumerable<IEditCommand> commands, int provinceId)
    {
        bool any = false;
        foreach (var command in commands)
        {
            command.Do();
            _stroke.Add(command);
            any = true;
        }
        if (!any)
            return;

        map.ApplyEdits(_project.MapEdits);
        _appliedRevision = _project.MapEdits.Revision;
        Redraw();
    }

    public void EndStroke()
    {
        _strokeStates.Clear();
        _strokeStarted = false;

        var commands = new List<IEditCommand>(_stroke);
        _stroke.Clear();

        if (_pixelStroke?.Finish(SelectedTool.Title) is { } pixels)
            commands.Add(pixels);
        _pixelStroke = null;

        if (commands.Count == 0)
            return;

        var description = SelectedTool.IsOwnership
            ? $"{SelectedTool.Title} {BrushCountry?.Tag}: {commands.Count} state{(commands.Count == 1 ? "" : "s")}"
            : SelectedTool.Title;

        // doing it again is harmless: each command stores a value rather than toggling one
        _project.History.Execute(StateEditing.Combine(commands, description)!);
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

        var full = new PixelBox(0, 0, map.Provinces.Width - 1, map.Provinces.Height - 1);

        if (SelectedMode.Mode == MapMode.TerrainTexture && map.Terrain is { } terrain)
        {
            MapRenderer.RenderIndexed(map.Provinces, terrain.Indexes, TextureColors(map), _pixels, region ?? full);
        }
        else
        {
            var style = BuildStyle(map, SelectedMode.Mode);
            MapRenderer.Render(map.Provinces, style, _pixels, region ?? full);
        }

        PixelsChanged?.Invoke(_pixels, map.Provinces.Width, map.Provinces.Height, region);
    }

    private MapStyle BuildStyle(MapData map, MapMode mode)
    {
        int count = map.TableSize;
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
                    MapMode.Terrain => map.TerrainTypes.Find(d.Terrain)?.Color ?? TerrainColors.GetValueOrDefault(d.Terrain, UnownedColor),
                    _ => UnownedColor,
                },
            };
        }

        bool[]? highlight = null;
        if (IsStateMode && SelectedState is { } selected)
        {
            highlight = new bool[count];
            foreach (var p in map.ProvincesOf(selected))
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

    // each terrain.bmp index drawn in its category's colour (or the file's palette colour)
    private static int[] TextureColors(MapData map)
    {
        var colors = (int[])map.Terrain!.Palette.Clone();
        foreach (var t in map.TerrainTypes.Textures)
        {
            if (map.TerrainTypes.Find(t.Category) is { } c)
                colors[t.Index] = c.Color;
        }
        return colors;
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
