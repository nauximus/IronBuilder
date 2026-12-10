using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.ViewModels;

// One row of the spirit list; refreshed after every edit, since the model has no change events.
public sealed class SpiritRow : ObservableObject
{
    public SpiritRow(NationalSpirit spirit) => Spirit = spirit;

    public NationalSpirit Spirit { get; }
    public string Title => string.IsNullOrWhiteSpace(Spirit.Name) ? Spirit.Id : Spirit.Name;
    public string Subtitle => $"{Spirit.Id} - {(Spirit.CountryTag.Length == 0 ? "any country" : Spirit.CountryTag)}"
        + (Spirit.Modifiers.Count == 1 ? " - 1 modifier" : $" - {Spirit.Modifiers.Count} modifiers");

    public void Refresh() => OnPropertyChanged(string.Empty);
}

// A spirit that can be added to a country's starting spirits: one of the project's or one of the game's.
public sealed record SpiritOption(string Id, string Display, string Source);

// A starting spirit of the selected country.
public sealed record StartingSpiritChip(string Id, string Label, bool IsKnown, string Tip);

// Country > National spirits: the project's spirits, and which ones the selected country starts with.
public partial class SpiritsViewModel : ViewModelBase
{
    private readonly ModProject _project;

    public SpiritsViewModel(ModProject project, CountrySelection selection)
    {
        _project = project;
        Selection = selection;
        Sync();

        project.History.Changed += Sync;
        selection.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(CountrySelection.Selected))
                return;
            Error = null;
            StartingError = null;
            Sync();
            OnPropertyChanged(nameof(HasCountry));
            OnPropertyChanged(nameof(StartingHeading));
        };
    }

    public CountrySelection Selection { get; }

    public bool HasCountry => Selection.Selected != null;

    // off: the selected country's spirits and the shared ones; on: every spirit in the project
    [ObservableProperty]
    private bool _showAll;

    partial void OnShowAllChanged(bool value) => Sync();

    public ObservableCollection<SpiritRow> Spirits { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSpirit), nameof(SelectedSpirit))]
    [NotifyCanExecuteChangedFor(nameof(DuplicateCommand), nameof(DeleteCommand))]
    private SpiritRow? _selectedRow;

    public NationalSpirit? SelectedSpirit
    {
        get => SelectedRow?.Spirit;
        set => SelectedRow = value is null ? null : Spirits.FirstOrDefault(r => r.Spirit == value);
    }

    public bool HasSpirit => SelectedRow != null;

    [ObservableProperty]
    private SpiritEditorViewModel? _editor;

    [ObservableProperty]
    private string _newName = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => Error != null;

    public string CountText => Spirits.Count == 1 ? "1 national spirit" : $"{Spirits.Count} national spirits";

    [RelayCommand]
    private void AddSpirit()
    {
        var name = NewName.Trim();
        if (name.Length == 0)
        {
            Error = "Type the spirit's name first.";
            return;
        }

        var tag = Selection.Selected?.Tag ?? "";
        var id = _project.MakeUniqueSpiritId(NationalSpirit.SuggestId(tag, name));
        while (GameSpirits.HasIdea(_project.GameInstallFolder, id) || ProjectLaws.Has(_project, id))
            id = _project.MakeUniqueSpiritId(id + "_mod");

        var spirit = new NationalSpirit { Id = id, Name = name, CountryTag = tag };
        _project.History.Execute(new AddSpiritCommand(_project, spirit));
        Error = null;
        NewName = "";
        SelectedSpirit = spirit;
    }

    [RelayCommand(CanExecute = nameof(HasSpirit))]
    private void Duplicate()
    {
        if (SelectedSpirit is not { } source)
            return;

        var copy = source.Copy(_project.MakeUniqueSpiritId(source.Id));
        _project.History.Execute(new AddSpiritCommand(_project, copy));
        Error = null;
        SelectedSpirit = copy;
    }

    [RelayCommand(CanExecute = nameof(HasSpirit))]
    private void Delete()
    {
        if (SelectedSpirit is not { } spirit)
            return;

        var index = Spirits.IndexOf(SelectedRow!);
        _project.History.Execute(new RemoveSpiritCommand(_project, spirit));
        Error = null;
        if (Spirits.Count > 0)
            SelectedRow = Spirits[Math.Clamp(index, 0, Spirits.Count - 1)];
    }

    // used by Review validation: shows the spirit, switching country or the filter if needed
    public void Select(string? spiritId)
    {
        if (spiritId is null || _project.FindSpirit(spiritId) is not { } spirit)
            return;

        if (_project.FindCountry(spirit.CountryTag) is { } owner && Selection.Selected != owner)
            Selection.Selected = owner;
        if (!Spirits.Any(r => r.Spirit == spirit))
            ShowAll = true;

        SelectedSpirit = spirit;
    }

    partial void OnSelectedRowChanged(SpiritRow? value)
    {
        var spirit = value?.Spirit;
        if (Editor?.Spirit == spirit)
            return;

        if (Editor != null)
        {
            Editor.OwnerChanged -= OnOwnerChanged;
            Editor.Dispose();
        }

        Editor = spirit is null ? null : new SpiritEditorViewModel(spirit, _project);
        if (Editor != null)
            Editor.OwnerChanged += OnOwnerChanged;
    }

    // a spirit moved to another country is followed there
    private void OnOwnerChanged(string tag)
    {
        var spirit = SelectedSpirit;
        if (_project.FindCountry(tag) is { } country)
            Selection.Selected = country;
        if (spirit != null)
        {
            if (!Spirits.Any(r => r.Spirit == spirit))
                ShowAll = true;
            SelectedSpirit = spirit;
        }
    }

    // ---------------- Starting spirits of the selected country ----------------

    public string StartingHeading => Selection.Selected is { } c ? $"{c.Tag} starts the game with" : "Starting spirits";

    public ObservableCollection<StartingSpiritChip> StartingChips { get; } = new();

    public bool HasStartingChips => StartingChips.Count > 0;

    public ObservableCollection<SpiritOption> StartingOptions { get; } = new();

    [ObservableProperty]
    private string? _startingError;

    public static AutoCompleteFilterPredicate<object?> Filter { get; } = (search, item) =>
        item is SpiritOption o && (string.IsNullOrEmpty(search)
            || o.Display.Contains(search, StringComparison.OrdinalIgnoreCase));

    // adds a picked option, or an id typed in the box; true when the box can be cleared
    public bool AddStarting(object? picked, string? typed)
    {
        if (Selection.Selected is not { } country)
            return false;

        var id = picked is SpiritOption o ? o.Id : (typed ?? "").Trim();
        if (id.Length == 0)
            return false;
        if (picked is null && StartingOptions.FirstOrDefault(x => x.Display.Equals(id, StringComparison.OrdinalIgnoreCase)) is { } byName)
            id = byName.Id;

        if (!GameLists.IsScriptId(id))
        {
            StartingError = $"'{id}' is not a valid spirit id.";
            return false;
        }
        if (country.StartingSpirits.Contains(id))
        {
            StartingError = $"{country.Tag} already starts with {id}.";
            return true;
        }

        StartingError = null;
        _project.History.Execute(new ListContentsCommand<string>($"Add starting spirit {id} to {country.Tag}",
            country.StartingSpirits, country.StartingSpirits.Append(id)));
        return true;
    }

    [RelayCommand]
    private void RemoveStarting(StartingSpiritChip? chip)
    {
        if (chip is null || Selection.Selected is not { } country || !country.StartingSpirits.Contains(chip.Id))
            return;
        StartingError = null;
        _project.History.Execute(new ListContentsCommand<string>($"Remove starting spirit {chip.Id} from {country.Tag}",
            country.StartingSpirits, country.StartingSpirits.Where(x => x != chip.Id)));
    }

    private void SyncStarting()
    {
        var install = _project.GameInstallFolder;
        var country = Selection.Selected;

        var chips = country?.StartingSpirits.Select(id =>
        {
            if (_project.FindSpirit(id) is { } own)
                return new StartingSpiritChip(id, string.IsNullOrWhiteSpace(own.Name) ? id : own.Name, true, $"{id} - this project");
            if (GameSpirits.Find(install, id) is { } game)
                return new StartingSpiritChip(id, game.Name.Length == 0 ? id : game.Name, true, $"{id} - the game's {game.File}");
            if (GameSpirits.HasIdea(install, id))
                return new StartingSpiritChip(id, id, true, $"{id} - a game idea");
            return new StartingSpiritChip(id, id, false, $"{id} is not defined by the project or the game, so export leaves it out.");
        }).ToList() ?? new List<StartingSpiritChip>();

        if (!StartingChips.SequenceEqual(chips))
        {
            StartingChips.Clear();
            foreach (var c in chips)
                StartingChips.Add(c);
            OnPropertyChanged(nameof(HasStartingChips));
        }

        // the project's spirits for this country and shared ones first, then the rest, then the game's
        var tag = country?.Tag ?? "";
        var options = _project.Spirits
            .Where(s => GameLists.IsScriptId(s.Id))
            .OrderBy(s => s.CountryTag == tag || s.CountryTag.Length == 0 ? 0 : 1)
            .Select(s => new SpiritOption(s.Id, string.IsNullOrWhiteSpace(s.Name) ? s.Id : $"{s.Name} ({s.Id})", "project"))
            .Concat(GameSpirits.All(install)
                .OrderBy(s => s.Id.StartsWith(tag + "_", StringComparison.Ordinal) && tag.Length > 0 ? 0 : 1)
                .Select(s => new SpiritOption(s.Id, s.Display, "game")))
            .Where(o => country is null || !country.StartingSpirits.Contains(o.Id))
            .GroupBy(o => o.Id).Select(g => g.First())
            .ToList();

        if (!StartingOptions.SequenceEqual(options))
        {
            StartingOptions.Clear();
            foreach (var o in options)
                StartingOptions.Add(o);
        }
    }

    // ---------------- Internals ----------------

    // undo, redo and selection changes can add, remove or move spirits; rows are kept by reference
    private void Sync()
    {
        var tag = Selection.Selected?.Tag;
        var wanted = _project.Spirits
            .Where(s => ShowAll || s.CountryTag.Length == 0 || s.CountryTag == tag)
            .ToList();
        var keep = SelectedSpirit;

        for (int i = Spirits.Count - 1; i >= 0; i--)
        {
            if (!wanted.Contains(Spirits[i].Spirit))
                Spirits.RemoveAt(i);
        }

        for (int i = 0; i < wanted.Count; i++)
        {
            if (i < Spirits.Count && Spirits[i].Spirit == wanted[i])
                continue;
            var existing = Spirits.FirstOrDefault(r => r.Spirit == wanted[i]);
            if (existing != null)
                Spirits.Move(Spirits.IndexOf(existing), i);
            else
                Spirits.Insert(i, new SpiritRow(wanted[i]));
        }

        foreach (var row in Spirits)
            row.Refresh();

        if (keep != null && wanted.Contains(keep))
            SelectedSpirit = keep;
        else
            SelectedRow = Spirits.FirstOrDefault();

        SyncStarting();
        OnPropertyChanged(nameof(CountText));
    }
}
