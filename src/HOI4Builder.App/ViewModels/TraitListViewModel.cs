using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.ViewModels;

// One trait the character has, shown as a chip with its game name when known.
public sealed class TraitChip
{
    public TraitChip(string id, TraitInfo? info)
    {
        Id = id;
        Info = info;
    }

    public string Id { get; }
    public TraitInfo? Info { get; }
    public string Label => Info?.Name ?? Id;
    public string Tip => Info is null ? $"{Id}: not a game trait; fine if the mod defines it." : Info.Display;
    public bool IsKnown => Info != null;
}

// The traits of one role: chips for the current list and a box to add a game trait by name
// or any id the mod defines. Changes go through the setter the editor gives, so each is one
// undoable step.
public sealed partial class TraitListViewModel : ObservableObject
{
    private readonly Func<List<string>?> _get;
    private readonly Action<List<string>> _set;
    private readonly Func<string?> _installFolder;
    private readonly TraitRole _role;

    public TraitListViewModel(TraitRole role, Func<string?> installFolder, Func<List<string>?> get, Action<List<string>> set)
    {
        _role = role;
        _installFolder = installFolder;
        _get = get;
        _set = set;
        Refresh();
    }

    public ObservableCollection<TraitChip> Chips { get; } = new();

    public ObservableCollection<TraitInfo> Options { get; } = new();

    [ObservableProperty]
    private string? _error;

    public bool HasOptions => Options.Count > 0;

    public bool HasChips => Chips.Count > 0;

    public string Placeholder => HasOptions ? "Add a trait: type a name or id" : "Add a trait id";

    // the AutoCompleteBox matches the typed text anywhere in the name or the id
    public static AutoCompleteFilterPredicate<object?> Filter { get; } = (search, item) =>
        item is TraitInfo t && (search is null
            || t.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
            || t.Id.Contains(search, StringComparison.OrdinalIgnoreCase));

    // adds a picked trait, or the typed text as an id; returns true when the box can be cleared
    public bool Add(object? picked, string? typed)
    {
        var id = picked is TraitInfo info ? info.Id : Resolve(typed);
        if (id is null)
            return false;

        if (!GameLists.IsScriptId(id))
        {
            Error = $"Not a valid trait id: {id}.";
            return false;
        }

        Error = null;
        var current = _get() ?? new List<string>();
        if (current.Contains(id))
            return true;
        _set(current.Append(id).ToList());
        return true;
    }

    [RelayCommand]
    private void Remove(TraitChip chip)
    {
        Error = null;
        var current = _get() ?? new List<string>();
        if (current.Contains(chip.Id))
            _set(current.Where(t => t != chip.Id).ToList());
    }

    public void Refresh()
    {
        var all = GameTraits.For(_installFolder(), _role);
        if (!Options.SequenceEqual(all))
        {
            Options.Clear();
            foreach (var t in all)
                Options.Add(t);
            OnPropertyChanged(nameof(HasOptions));
            OnPropertyChanged(nameof(Placeholder));
        }

        var ids = _get() ?? new List<string>();
        if (!Chips.Select(c => c.Id).SequenceEqual(ids))
        {
            Chips.Clear();
            foreach (var id in ids)
                Chips.Add(new TraitChip(id, all.FirstOrDefault(t => t.Id == id)));
            OnPropertyChanged(nameof(HasChips));
        }
    }

    // typed text: an exact id, else an exact name match, else the text itself as an id
    private string? Resolve(string? typed)
    {
        var text = (typed ?? "").Trim();
        if (text.Length == 0)
            return null;
        var byName = Options.Where(t => t.Id == text).Concat(Options.Where(t =>
            string.Equals(t.Name, text, StringComparison.OrdinalIgnoreCase) || string.Equals(t.Display, text, StringComparison.Ordinal)));
        return byName.FirstOrDefault()?.Id ?? text;
    }
}
