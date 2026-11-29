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

    // state categories for new states; the host fills it from the game
    public ObservableCollection<string> Categories { get; } = new();

    public void SetCategories(IEnumerable<string> categories)
    {
        if (categories.SequenceEqual(Categories))
            return;
        Categories.Clear();
        foreach (var c in categories)
            Categories.Add(c);
        Sync();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasState), nameof(CanEdit))]
    private StateInfo? _state;

    public bool HasState => State != null;

    // a state without an owner in its file (rare) can't be edited
    public bool CanEdit => State is { Owner: not null };

    [ObservableProperty] private string _title = "";
    [ObservableProperty] private string _details = "";
    [ObservableProperty] private bool _isEdited;

    // a state the project adds: its name, category and manpower can be edited, and it can be deleted
    [ObservableProperty] private bool _isNewState;
    [ObservableProperty] private string _stateName = "";
    [ObservableProperty] private string? _stateCategory;
    [ObservableProperty] private decimal? _stateManpower;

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
                IsNewState = state.IsNew && _project.MapEdits.NewStates.ContainsKey(state.Id);
                Title = $"{state.Name} (state {state.Id})";
                Details = state.IsNew
                    ? $"Added by this project\n{state.FileName}"
                    : $"{state.Category}, manpower {state.Manpower:N0}, {state.Provinces.Count} provinces" +
                      (state.Impassable ? ", impassable" : "") + $"\n{state.FileName}";

                if (IsNewState && !Categories.Contains(state.Category))
                    Categories.Add(state.Category);
                StateName = state.Name;
                StateCategory = state.Category;
                StateManpower = state.Manpower;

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
                IsNewState = false;
                StateName = "";
                StateCategory = null;
                StateManpower = null;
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

    partial void OnStateCategoryChanged(string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
            EditNewState(s => s with { Category = value }, $"Make state {value}");
    }

    partial void OnStateManpowerChanged(decimal? value)
    {
        if (value is { } v && v >= 0)
            EditNewState(s => s with { Manpower = (long)v }, $"Set state manpower to {(long)v:N0}");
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
