using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HOI4Builder.Core.Map;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.ViewModels;

public sealed record CountryOption(string Tag, string Display)
{
    public override string ToString() => Display;

    // every country a state can name: the game's tags plus the project's own, sorted by tag
    public static List<CountryOption> Build(IEnumerable<string> gameTags, ModProject project, Func<string, string> name) =>
        gameTags
            .Concat(project.Countries.Select(c => c.Tag))
            .Distinct()
            .OrderBy(t => t, StringComparer.Ordinal)
            .Select(t => new CountryOption(t, $"{t} - {name(t)}"))
            .ToList();
}

// a core or claim row in the state panel
public sealed record TagRow(string Tag, string Display, bool IsCore);

// An editable number in the state's history: a resource amount, a victory point, a building level.
public partial class AmountRow : ObservableObject
{
    private readonly Action<AmountRow> _changed;
    private bool _syncing;

    public AmountRow(string key, string label, decimal value, bool removable, Action<AmountRow> changed)
    {
        Key = key;
        Label = label;
        Removable = removable;
        _changed = changed;
        _value = value;
    }

    public string Key { get; }
    public string Label { get; }
    public bool Removable { get; }

    [ObservableProperty] private decimal? _value;

    // sets the value shown without making an edit
    internal void Show(decimal value)
    {
        _syncing = true;
        Value = value;
        _syncing = false;
    }

    partial void OnValueChanged(decimal? value)
    {
        if (!_syncing && value is not null)
            _changed(this);
    }
}

// The editor for one state's start ownership, shared by the Map Editor and the Map & states
// page. Every change goes through the project's undo history.
public partial class StateEditorViewModel : ViewModelBase
{
    private readonly ModProject _project;
    private readonly Func<string, string> _countryName;
    private bool _syncing;

    public StateEditorViewModel(ModProject project, ObservableCollection<CountryOption> countries, Func<string, string> countryName)
    {
        _project = project;
        Countries = countries;
        _countryName = countryName;
    }

    public ObservableCollection<CountryOption> Countries { get; }

    // lists from the game, filled by the host
    public ObservableCollection<string> Categories { get; } = new();
    public ObservableCollection<string> StateBuildingTypes { get; } = new();
    public ObservableCollection<string> ProvinceBuildingTypes { get; } = new();
    private IReadOnlyList<string> _resourceTypes = Array.Empty<string>();

    public void SetGameLists(BaseGameIndex index)
    {
        Replace(Categories, index.Categories);
        Replace(StateBuildingTypes, index.StateBuildingTypes);
        Replace(ProvinceBuildingTypes, index.ProvinceBuildingTypes);
        _resourceTypes = index.Resources;
        Sync();

        static void Replace(ObservableCollection<string> target, IEnumerable<string> items)
        {
            if (items.SequenceEqual(target))
                return;
            target.Clear();
            foreach (var i in items)
                target.Add(i);
        }
    }

    // the province the host has selected; the default for new victory points and buildings
    public int SuggestedProvince
    {
        get => _suggestedProvince;
        set
        {
            _suggestedProvince = value;
            if (State is not null && value > 0 && (_provinces.Contains(value) || NewProvince is null))
                NewProvince = value;
        }
    }
    private int _suggestedProvince;

    // the selected state's provinces with the project's province moves applied
    private List<int> _provinces = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasState), nameof(CanEdit))]
    private StateInfo? _state;

    public bool HasState => State != null;

    // a state without an owner in its file (rare) can't be edited
    public bool CanEdit => State is { Owner: not null };

    [ObservableProperty] private string _title = "";
    [ObservableProperty] private string _details = "";
    [ObservableProperty] private bool _isEdited;

    // a state the project adds: its name can be edited, and it can be deleted
    [ObservableProperty] private bool _isNewState;
    [ObservableProperty] private string _stateName = "";

    // ---- history: manpower, category, resources, victory points, buildings ----

    [ObservableProperty] private bool _hasDetailEdits;
    [ObservableProperty] private string? _stateCategory;
    [ObservableProperty] private decimal? _stateManpower;

    public ObservableCollection<AmountRow> Resources { get; } = new();
    public ObservableCollection<AmountRow> VictoryPoints { get; } = new();
    public ObservableCollection<AmountRow> StateBuildings { get; } = new();
    public ObservableCollection<AmountRow> ProvinceBuildings { get; } = new();

    [ObservableProperty] private string? _stateBuildingToAdd;
    [ObservableProperty] private decimal? _newProvince;          // for a new victory point or province building
    [ObservableProperty] private decimal? _newVictoryPoints = 1;
    [ObservableProperty] private string? _provinceBuildingType;

    public ObservableCollection<TagRow> Cores { get; } = new();
    public ObservableCollection<TagRow> Claims { get; } = new();

    [ObservableProperty] private CountryOption? _owner;
    [ObservableProperty] private CountryOption? _controller;   // null = the owner
    [ObservableProperty] private CountryOption? _coreToAdd;
    [ObservableProperty] private CountryOption? _claimToAdd;

    partial void OnStateChanged(StateInfo? value) => Sync();

    // Reads the state's current ownership (after an edit, undo or redo).
    public void Sync()
    {
        _syncing = true;
        try
        {
            Cores.Clear();
            Claims.Clear();

            if (State is { } state)
            {
                var o = StateEditing.Effective(_project, state);
                IsEdited = _project.StateEdits.ContainsKey(state.Id);
                HasDetailEdits = _project.StateDetailEdits.ContainsKey(state.Id);
                IsNewState = state.IsNew && _project.MapEdits.NewStates.ContainsKey(state.Id);
                Title = $"{state.Name} (state {state.Id})";
                _provinces = StateCatalog.CurrentProvinces(_project, state);
                Details = (state.IsNew ? "Added by this project, " : "") +
                          $"{_provinces.Count} provinces" +
                          (!state.IsNew && !_provinces.ToHashSet().SetEquals(state.Provinces) ? $" ({state.Provinces.Count} in the game)" : "") +
                          (state.Impassable ? ", impassable" : "") + $"\n{state.FileName}";
                StateName = state.Name;
                SyncDetails(state);

                Owner = o is null ? null : Option(o.Owner);
                Controller = o?.Controller is { } c ? Option(c) : null;

                foreach (var t in o?.Cores ?? Array.Empty<string>())
                    Cores.Add(new TagRow(t, $"{t} - {_countryName(t)}", true));
                foreach (var t in o?.Claims ?? Array.Empty<string>())
                    Claims.Add(new TagRow(t, $"{t} - {_countryName(t)}", false));
            }
            else
            {
                IsEdited = false;
                HasDetailEdits = false;
                IsNewState = false;
                StateName = "";
                StateCategory = null;
                StateManpower = null;
                Resources.Clear();
                VictoryPoints.Clear();
                StateBuildings.Clear();
                ProvinceBuildings.Clear();
                Title = "";
                Details = "";
                Owner = null;
                Controller = null;
            }

            CoreToAdd = null;
            ClaimToAdd = null;
        }
        finally
        {
            _syncing = false;
        }
    }

    private CountryOption Option(string tag) =>
        Countries.FirstOrDefault(c => c.Tag == tag) ?? new CountryOption(tag, $"{tag} - {_countryName(tag)}");

    private void Edit(Func<StateOwnership, StateOwnership> change, string description)
    {
        if (State is not { } state)
            return;
        if (StateEditing.Change(_project, state, change, description) is { } command)
            _project.History.Execute(command);
    }

    partial void OnOwnerChanged(CountryOption? value)
    {
        if (_syncing || value is null || State is not { } s)
            return;
        Edit(o => o.WithOwner(value.Tag), $"Give {s.Name} to {value.Tag}");
    }

    partial void OnControllerChanged(CountryOption? value)
    {
        if (_syncing || State is not { } s)
            return;
        Edit(o => o.WithController(value?.Tag), value is null ? $"{s.Name} controlled by its owner" : $"{value.Tag} controls {s.Name}");
    }

    [RelayCommand]
    private void ClearController() => Controller = null;

    partial void OnCoreToAddChanged(CountryOption? value)
    {
        if (_syncing || value is null || State is not { } s)
            return;
        Edit(o => o.WithCore(value.Tag, true), $"Add {value.Tag} core on {s.Name}");
    }

    partial void OnClaimToAddChanged(CountryOption? value)
    {
        if (_syncing || value is null || State is not { } s)
            return;
        Edit(o => o.WithClaim(value.Tag, true), $"Add {value.Tag} claim on {s.Name}");
    }

    [RelayCommand]
    private void RemoveTag(TagRow row)
    {
        if (State is not { } s)
            return;
        Edit(o => row.IsCore ? o.WithCore(row.Tag, false) : o.WithClaim(row.Tag, false),
            row.IsCore ? $"Remove {row.Tag} core on {s.Name}" : $"Remove {row.Tag} claim on {s.Name}");
    }

    private void EditNewState(Func<NewState, NewState> change, string description)
    {
        if (_syncing || State is not { IsNew: true } s || !_project.MapEdits.NewStates.TryGetValue(s.Id, out var current))
            return;
        if (StateOperations.Update(_project, change(current), description) is { } command)
            _project.History.Execute(command);
    }

    partial void OnStateNameChanged(string value)
    {
        var name = value.Trim();
        if (name.Length > 0)
            EditNewState(s => s with { Name = name }, $"Rename state to {name}");
    }

    private void SyncDetails(StateInfo state)
    {
        var d = StateDetailsEditing.Effective(_project, state);
        if (d.Category.Length > 0 && !Categories.Contains(d.Category))
            Categories.Add(d.Category);
        StateCategory = d.Category;
        StateManpower = d.Manpower;

        SyncRows(Resources, _resourceTypes.Union(d.Resources.Select(r => r.Key))
            .Select(t => (t, t, d.ResourceOf(t), false)));
        SyncRows(VictoryPoints, d.VictoryPoints
            .Select(v => (v.Province.ToString(), $"Province {v.Province}", v.Value, true)));
        SyncRows(StateBuildings, d.StateBuildings
            .Select(b => (b.Key, b.Key, (decimal)b.Value, true)));
        SyncRows(ProvinceBuildings, d.ProvinceBuildings
            .Select(b => ($"{b.Province}|{b.Type}", $"{b.Province} · {b.Type}", (decimal)b.Level, true)));

        if (NewProvince is null || !_provinces.Contains((int)NewProvince.Value))
            NewProvince = _provinces.Contains(SuggestedProvince) ? SuggestedProvince : _provinces.FirstOrDefault();
    }

    // updates rows in place when the same rows are shown, so an edited field keeps its focus
    private void SyncRows(ObservableCollection<AmountRow> rows, IEnumerable<(string Key, string Label, decimal Value, bool Removable)> wanted)
    {
        var list = wanted.ToList();
        if (list.Select(w => w.Key).SequenceEqual(rows.Select(r => r.Key)))
        {
            for (int i = 0; i < list.Count; i++)
                rows[i].Show(list[i].Value);
            return;
        }

        rows.Clear();
        foreach (var w in list)
            rows.Add(new AmountRow(w.Key, w.Label, w.Value, w.Removable, OnRowChanged));
    }

    private void EditDetails(Func<StateDetails, StateDetails> change, string description)
    {
        if (_syncing || State is not { } state)
            return;
        if (StateDetailsEditing.Change(_project, state, change, description) is { } command)
            _project.History.Execute(command);
    }

    partial void OnStateCategoryChanged(string? value)
    {
        if (!string.IsNullOrWhiteSpace(value) && State is { } s)
            EditDetails(d => d.WithCategory(value), $"Make {s.Name} {value}");
    }

    partial void OnStateManpowerChanged(decimal? value)
    {
        if (value is { } v && v >= 0 && State is { } s)
            EditDetails(d => d.WithManpower((long)v), $"Set {s.Name} manpower to {(long)v:N0}");
    }

    private void OnRowChanged(AmountRow row)
    {
        if (State is not { } s || row.Value is not { } v || v < 0)
            return;

        if (Resources.Contains(row))
            EditDetails(d => d.WithResource(row.Key, v), $"Set {row.Key} in {s.Name} to {v}");
        else if (VictoryPoints.Contains(row))
            EditDetails(d => d.WithVictoryPoint(int.Parse(row.Key), v), $"Set victory points in province {row.Key} to {v}");
        else if (StateBuildings.Contains(row))
            EditDetails(d => d.WithStateBuilding(row.Key, (int)v), $"Set {row.Key} in {s.Name} to {(int)v}");
        else if (ProvinceBuildings.Contains(row))
        {
            var parts = row.Key.Split('|');
            EditDetails(d => d.WithProvinceBuilding(int.Parse(parts[0]), parts[1], (int)v), $"Set {parts[1]} in province {parts[0]} to {(int)v}");
        }
    }

    [RelayCommand]
    private void RemoveRow(AmountRow row) => row.Value = 0;

    partial void OnStateBuildingToAddChanged(string? value)
    {
        if (_syncing || value is null || State is not { } s)
            return;
        var type = value;
        Avalonia.Threading.Dispatcher.UIThread.Post(() => StateBuildingToAdd = null);
        if (StateDetailsEditing.Effective(_project, s).LevelOf(type) == 0)
            EditDetails(d => d.WithStateBuilding(type, 1), $"Add {type} to {s.Name}");
    }

    [RelayCommand]
    private void AddVictoryPoint()
    {
        if (State is { } s && NewProvince is { } p && p > 0 && NewVictoryPoints is { } v && v > 0)
            EditDetails(d => d.WithVictoryPoint((int)p, v), $"Add {v} victory points in province {(int)p}");
    }

    [RelayCommand]
    private void AddProvinceBuilding()
    {
        if (State is { } s && NewProvince is { } p && p > 0 && ProvinceBuildingType is { } type)
        {
            var current = StateDetailsEditing.Effective(_project, s).ProvinceBuildings.FirstOrDefault(b => b.Province == (int)p && b.Type == type);
            EditDetails(d => d.WithProvinceBuilding((int)p, type, (current?.Level ?? 0) + 1), $"Add {type} in province {(int)p}");
        }
    }

    [RelayCommand]
    private void RevertDetails()
    {
        if (State is { } s && _project.StateDetailEdits.ContainsKey(s.Id))
            _project.History.Execute(new SetStateDetailsCommand(_project, s.Id, null, $"Revert {s.Name}'s history to the game's"));
    }

    [RelayCommand]
    private void DeleteState()
    {
        if (State is { IsNew: true } s && StateOperations.Delete(_project, s.Id) is { } command)
            _project.History.Execute(command);
    }

    [RelayCommand]
    private void Revert()
    {
        if (State is { } s && _project.StateEdits.ContainsKey(s.Id))
            _project.History.Execute(new SetStateOwnershipCommand(_project, s.Id, null, $"Revert {s.Name} to the game's ownership"));
    }
}
