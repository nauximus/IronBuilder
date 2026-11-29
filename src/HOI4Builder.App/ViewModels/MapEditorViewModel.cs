using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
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

    public MapEditorViewModel(ModProject project)
    {
        _project = project;
        project.History.Changed += () =>
        {
            // country colours can change on the Countries page
            if (Map != null && SelectedMode.Mode == MapMode.Political)
                Redraw();
        };
    }

    public IReadOnlyList<MapModeOption> Modes { get; } = new[]
    {
        new MapModeOption(MapMode.Political, "Political"),
        new MapModeOption(MapMode.States, "States"),
        new MapModeOption(MapMode.Provinces, "Provinces"),
        new MapModeOption(MapMode.Terrain, "Terrain"),
    };

    [ObservableProperty]
    private MapModeOption _selectedMode = null!;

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

    // ---- selection ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    private int _selectedProvince;

    [ObservableProperty]
    private StateInfo? _selectedState;

    public bool HasSelection => SelectedProvince > 0;

    [ObservableProperty] private string _provinceText = "";
    [ObservableProperty] private string _stateTitle = "";
    [ObservableProperty] private string _stateDetails = "";
    [ObservableProperty] private string _ownershipText = "";

    // the rendered map, replaced whenever mode, selection or data changes
    public event Action<int[], int, int>? PixelsChanged;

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
            SelectProvince(0);
            Redraw();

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

    partial void OnSelectedModeChanged(MapModeOption value) => Redraw();

    // ---- interaction ----

    public void SelectProvince(int provinceId)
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

        if (SelectedState is { } state)
        {
            StateTitle = $"{state.Name} (state {state.Id})";
            StateDetails = $"{state.Category}, manpower {state.Manpower:N0}, {state.Provinces.Count} provinces" +
                           (state.Impassable ? ", impassable" : "") + $"\n{state.FileName}";
            OwnershipText =
                $"Owner: {CountryLabel(state.Owner)}\n" +
                $"Cores: {List(state.Cores)}\n" +
                $"Claims: {List(state.Claims)}\n" +
                $"Controller: {(state.Controller is null ? "same as owner" : CountryLabel(state.Controller))}";
        }
        else
        {
            StateTitle = definition is null ? "" : "No state (sea or unassigned)";
            StateDetails = "";
            OwnershipText = "";
        }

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
        HoverText = state is null
            ? $"Province {provinceId}"
            : $"Province {provinceId} · {state.Name} ({state.Id}) · {CountryLabel(state.Owner)}";
    }

    private string CountryLabel(string? tag)
    {
        if (string.IsNullOrEmpty(tag))
            return "none";
        var country = _project.FindCountry(tag);
        return country is null || country.Name == tag ? tag : $"{tag} ({country.Name})";
    }

    private static string List(IReadOnlyCollection<string> tags) => tags.Count == 0 ? "none" : string.Join(", ", tags);

    // ---- drawing ----

    // a newly created view (after switching pages) needs the last frame again
    public void RepaintIfLoaded()
    {
        if (Map is { } map && _pixels != null)
            PixelsChanged?.Invoke(_pixels, map.Provinces.Width, map.Provinces.Height);
    }

    private void Redraw()
    {
        if (Map is not { } map || _pixels is null || SelectedMode is null)
            return;

        var style = BuildStyle(map, SelectedMode.Mode);
        MapRenderer.Render(map.Provinces, style, _pixels);
        PixelsChanged?.Invoke(_pixels, map.Provinces.Width, map.Provinces.Height);
    }

    private MapStyle BuildStyle(MapData map, MapMode mode)
    {
        int count = map.Provinces.MaxId + 1;
        var colors = new int[count];
        colors[0] = UnknownColor;

        // owner index per province: -1 for sea/unowned, so country borders follow owners
        var ownerGroup = new int[count];
        var stateGroup = new int[count];
        var ownerIndex = new Dictionary<string, int>(StringComparer.Ordinal);

        for (int id = 1; id < count; id++)
        {
            var d = map.DefinitionById[id];
            var state = map.StateOfProvince(id);
            stateGroup[id] = map.StateIndexByProvince[id];
            ownerGroup[id] = -1;

            if (state?.Owner is { } owner)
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
                        : state.Owner is { } tag ? CountryColor(map, tag)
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

        return baseGame ? MapRenderer.Argb(baseColor.R, baseColor.G, baseColor.B) : MapRenderer.ColorFor(tag.Aggregate(0, (h, c) => h * 31 + c));
    }
}
