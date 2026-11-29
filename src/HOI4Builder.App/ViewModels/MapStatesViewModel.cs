using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HOI4Builder.Core.Map;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.ViewModels;

public sealed record StateRow(
    StateInfo State,
    string Id,
    string Name,
    string Owner,
    string Controller,
    string Cores,
    string Claims,
    string Category,
    string Manpower,
    bool IsEdited)
{
    public string Badge => State.IsNew ? "NEW" : "CHANGED";
}

public sealed record SortOption(string Title, Func<IEnumerable<StateRow>, IEnumerable<StateRow>> Apply);

// World Setup > Map & states: every state of the game in a filterable list, editing the same
// start ownership as the Map Editor.
public partial class MapStatesViewModel : ViewModelBase
{
    private static readonly CountryOption AnyCountry = new("", "Any owner");

    private readonly ModProject _project;
    private BaseGameIndex? _index;
    private bool _loadStarted;

    public MapStatesViewModel(ModProject project)
    {
        _project = project;
        Panel = new StateEditorViewModel(project, Countries, CountryName);
        _selectedSort = Sorts[0];
        _ownerFilter = AnyCountry;
        OwnerFilters.Add(AnyCountry);
        project.History.Changed += OnHistoryChanged;
    }

    public StateEditorViewModel Panel { get; }

    public ObservableCollection<CountryOption> Countries { get; } = new();
    public ObservableCollection<CountryOption> OwnerFilters { get; } = new();
    public ObservableCollection<StateRow> Rows { get; } = new();

    public IReadOnlyList<SortOption> Sorts { get; } = new[]
    {
        new SortOption("Id", rows => rows.OrderBy(r => r.State.Id)),
        new SortOption("Name", rows => rows.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)),
        new SortOption("Owner", rows => rows.OrderBy(r => r.Owner, StringComparer.Ordinal).ThenBy(r => r.State.Id)),
        new SortOption("Manpower", rows => rows.OrderByDescending(r => r.State.Manpower)),
    };

    [ObservableProperty] private SortOption _selectedSort;
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private CountryOption _ownerFilter;
    [ObservableProperty] private bool _changedOnly;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    private StateRow? _selectedRow;

    public bool HasSelection => SelectedRow != null;

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _summary = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => Error != null;

    // "Show on map": MainViewModel opens the Map Editor on the state
    public event Action<int>? OpenOnMapRequested;

    [RelayCommand]
    private void ShowOnMap()
    {
        if (SelectedRow is { } row)
            OpenOnMapRequested?.Invoke(row.State.Id);
    }

    // ---- loading ----

    public void EnsureLoaded()
    {
        if (_loadStarted)
            return;
        _loadStarted = true;
        _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        IsLoading = true;
        Error = null;
        Summary = "Reading the game's states...";

        var index = await Task.Run(() => BaseGameIndex.For(_project));
        IsLoading = false;

        if (index.States.Count == 0)
        {
            Error = "No states were found. Set the HOI4 install folder on the Overview page.";
            Summary = "";
            return;
        }

        _index = index;
        Panel.SetGameLists(index);
        SyncCountries();
        Refresh();
    }

    private string CountryName(string tag)
    {
        if (_project.FindCountry(tag) is { } country && country.Name != tag)
            return country.Name;
        return _index?.CountryNames.GetValueOrDefault(tag) ?? tag;
    }

    private void SyncCountries()
    {
        if (_index is null)
            return;

        var wanted = CountryOption.Build(_index.CountryNames.Keys.Concat(_index.Tags), _project, CountryName);
        if (wanted.SequenceEqual(Countries))
            return;

        Countries.Clear();
        foreach (var c in wanted)
            Countries.Add(c);

        // "Any owner" stays first and is never removed, so a selected "Any owner" survives
        var filter = OwnerFilter?.Tag ?? "";
        while (OwnerFilters.Count > 1)
            OwnerFilters.RemoveAt(OwnerFilters.Count - 1);
        foreach (var c in wanted)
            OwnerFilters.Add(c);
        if (filter.Length > 0)
            OwnerFilter = OwnerFilters.FirstOrDefault(c => c.Tag == filter) ?? AnyCountry;
    }

    private void OnHistoryChanged()
    {
        if (_index is null)
            return;
        SyncCountries();
        Refresh();
        Panel.Sync();
    }

    partial void OnSearchTextChanged(string value) => Refresh();
    partial void OnOwnerFilterChanged(CountryOption value) => Refresh();
    partial void OnChangedOnlyChanged(bool value) => Refresh();
    partial void OnSelectedSortChanged(SortOption value) => Refresh();

    partial void OnSelectedRowChanged(StateRow? value) => Panel.State = value?.State;

    // Rebuilds the visible rows, keeping the selected state selected.
    private void Refresh()
    {
        if (_index is null)
            return;

        var search = SearchText.Trim();
        var ownerTag = OwnerFilter?.Tag ?? "";
        var selectedId = SelectedRow?.State.Id;

        var states = StateCatalog.All(_project, _index);
        var rows = new List<StateRow>();
        foreach (var state in states.Values)
        {
            var o = StateEditing.Effective(_project, state);
            bool edited = state.IsNew || _project.StateEdits.ContainsKey(state.Id) || _project.StateDetailEdits.ContainsKey(state.Id);
            var details = StateDetailsEditing.Effective(_project, state);

            if (ChangedOnly && !edited)
                continue;
            if (ownerTag.Length > 0 && o?.Owner != ownerTag)
                continue;
            if (search.Length > 0 && !Matches(state, o, search))
                continue;

            rows.Add(new StateRow(
                state,
                state.Id.ToString(),
                state.Name,
                o?.Owner ?? "",
                o?.Controller ?? "",
                o is null ? "" : string.Join(" ", o.Cores),
                o is null ? "" : string.Join(" ", o.Claims),
                details.Category,
                details.Manpower.ToString("N0"),
                edited));
        }

        Rows.Clear();
        foreach (var row in SelectedSort.Apply(rows))
            Rows.Add(row);

        SelectedRow = selectedId is { } id ? Rows.FirstOrDefault(r => r.State.Id == id) : null;
        if (SelectedRow is null)
            Panel.State = selectedId is { } keep && states.TryGetValue(keep, out var kept) ? kept : null;   // still editable even when a filter hides it

        var added = _project.MapEdits.NewStates.Count;
        var changed = _project.StateEdits.Keys.Union(_project.StateDetailEdits.Keys).Count();
        Summary = $"{Rows.Count} of {states.Count} states shown · {changed} changed" + (added > 0 ? $" · {added} new" : "");
    }

    private static bool Matches(StateInfo state, StateOwnership? o, string search) =>
        state.Id.ToString() == search
        || state.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase)
        || state.FileName.Contains(search, StringComparison.CurrentCultureIgnoreCase)
        || (o != null && o.AllTags().Any(t => t.Equals(search, StringComparison.OrdinalIgnoreCase)));
}
