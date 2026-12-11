using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.ViewModels;

public sealed record LawOption(string Id, string Display);

// One law group (conscription, economy, trade): the country holds one law from it.
public sealed partial class LawPickViewModel : ViewModelBase
{
    private readonly CountrySetupViewModel _owner;

    public LawPickViewModel(CountrySetupViewModel owner, LawGroup group)
    {
        _owner = owner;
        Group = group;
        Options = new[] { new LawOption("", group.DefaultLaw.Length == 0 ? "None" : GameLists.LawGroups.Any(g => g.Id == group.Id) ? $"Game default ({group.DefaultLaw})" : $"Default ({group.DefaultLaw})") }
            .Concat(group.Laws.Select(l => new LawOption(l, l)))
            .ToList();
    }

    public LawGroup Group { get; }
    public string Title => Group.Title;
    public IReadOnlyList<LawOption> Options { get; }

    public LawOption? Selected
    {
        get
        {
            var held = _owner.HeldLaw(Group);
            return Options.FirstOrDefault(o => o.Id == (held ?? ""));
        }
        set
        {
            if (value is not null)
                _owner.SetLaw(Group, value.Id);
        }
    }

    public void Refresh() => OnPropertyChanged(nameof(Selected));
}

// An id in a list (technology or idea) with a button to remove it.
public sealed record IdItem(string Id, IRelayCommand RemoveCommand);

public sealed partial class StockpileRowViewModel : ViewModelBase
{
    private readonly CountrySetupViewModel _owner;

    public StockpileRowViewModel(CountrySetupViewModel owner, string equipment, int amount)
    {
        _owner = owner;
        Equipment = equipment;
        _amount = amount;
    }

    public string Equipment { get; }

    private int _amount;

    public string Amount
    {
        get => _amount.ToString(CultureInfo.InvariantCulture);
        set
        {
            if (!CountrySetupViewModel.TryParseAmount(value, out var amount))
            {
                _owner.Fail("The amount must be a whole number above 0.");
                OnPropertyChanged();
                return;
            }

            _owner.SetStockpile(Equipment, amount);
        }
    }

    [RelayCommand]
    private void Remove() => _owner.SetStockpile(Equipment, null);
}

// Setup tab: starting laws and ideas, technologies and equipment stockpile.
public sealed partial class CountrySetupViewModel : CountryTabViewModel
{
    private static readonly char[] Separators = { ' ', ',', ';', '\n', '\r', '\t' };

    private readonly ModProject _project;

    public CountrySetupViewModel(Country country, ModProject project) : base(country, project.History)
    {
        _project = project;
        Sync();
    }

    public ObservableCollection<LawPickViewModel> LawPicks { get; } = new();

    // ideas other than laws
    public ObservableCollection<IdItem> Ideas { get; } = new();
    public bool HasNoIdeas => Ideas.Count == 0;

    public ObservableCollection<IdItem> Technologies { get; } = new();
    public bool HasNoTechnologies => Technologies.Count == 0;

    public ObservableCollection<StockpileRowViewModel> Stockpile { get; } = new();
    public bool HasNoStockpile => Stockpile.Count == 0;

    [ObservableProperty] private string _newIdeas = "";
    [ObservableProperty] private string _newEquipment = "";
    [ObservableProperty] private string _newAmount = "";

    internal string? HeldLaw(LawGroup group) => Country.StartingLaws.FirstOrDefault(group.Laws.Contains);

    internal void SetLaw(LawGroup group, string law)
    {
        if ((HeldLaw(group) ?? "") == law)
            return;

        // the new law takes the old one's place, so the list order stays stable
        var list = new List<string>(Country.StartingLaws);
        int index = list.FindIndex(group.Laws.Contains);
        list.RemoveAll(group.Laws.Contains);
        if (law.Length > 0)
            list.Insert(index < 0 ? list.Count : Math.Min(index, list.Count), law);

        Error = null;
        History.Execute(new ListContentsCommand<string>(
            law.Length > 0 ? $"Set {Country.Tag} {group.Title.ToLowerInvariant()} law to {law}"
                           : $"Use the default {group.Title.ToLowerInvariant()} law for {Country.Tag}",
            Country.StartingLaws, list));
    }

    [RelayCommand]
    private void AddIdeas()
    {
        if (AddIds(NewIdeas, Country.StartingLaws, "idea"))
            NewIdeas = "";
    }

    // the list under the box, the project's technologies first
    public IReadOnlyList<SuggestOption> TechnologyOptions => TechnologiesViewModel.Options(_project);

    // picking one from the list adds it and empties the box again
    public string? PickedTechnology
    {
        get => "";
        set
        {
            if (value?.Trim() is { Length: > 0 } ids)
                AddIds(ids, Country.StartingTechnologies, "technology");
            OnPropertyChanged();
        }
    }

    [RelayCommand]
    private void AddEquipment()
    {
        var equipment = NewEquipment.Trim();
        if (!GameLists.IsScriptId(equipment))
        {
            Error = "Enter an equipment id, e.g. infantry_equipment_1.";
            return;
        }

        if (!TryParseAmount(NewAmount, out var amount))
        {
            Error = "The amount must be a whole number above 0.";
            return;
        }

        SetStockpile(equipment, amount);
        NewEquipment = "";
        NewAmount = "";
    }

    internal void SetStockpile(string equipment, int? amount)
    {
        Error = null;
        if (amount is { } a && Country.Stockpile.TryGetValue(equipment, out var old) && old == a)
            return;

        History.Execute(amount is { } value
            ? DictionaryEntryCommand<string, int>.Set($"Set {Country.Tag}'s {equipment} stockpile", Country.Stockpile, equipment, value)
            : DictionaryEntryCommand<string, int>.Remove($"Remove {equipment} from {Country.Tag}'s stockpile", Country.Stockpile, equipment));
    }

    internal void Fail(string message) => Error = message;

    internal static bool TryParseAmount(string? text, out int amount) =>
        int.TryParse((text ?? "").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out amount) && amount > 0;

    protected override void OnHistoryChanged()
    {
        Sync();
        base.OnHistoryChanged();
    }

    // Adds every id typed in the box (separated by spaces, commas or new lines) in one step.
    private bool AddIds(string text, List<string> list, string label)
    {
        var ids = text.Split(Separators, StringSplitOptions.RemoveEmptyEntries).ToList();
        if (ids.Count == 0)
            return false;

        if (ids.FirstOrDefault(id => !GameLists.IsScriptId(id)) is { } bad)
        {
            Error = $"\"{bad}\" is not a valid {label} id: use letters, digits and underscores.";
            return false;
        }

        var added = ids.Where(id => !list.Contains(id)).Distinct().ToList();
        Error = null;
        if (added.Count == 0)
            return true;

        History.Execute(new ListContentsCommand<string>(
            added.Count == 1 ? $"Add {label} {added[0]} to {Country.Tag}" : $"Add {added.Count} {label} ids to {Country.Tag}",
            list, list.Concat(added)));
        return true;
    }

    private void Remove(List<string> list, string id, string label) =>
        History.Execute(new ListContentsCommand<string>(
            $"Remove {label} {id} from {Country.Tag}", list, list.Where(x => x != id)));

    private void Sync()
    {
        // the groups the project's laws are in, or add
        var groups = ProjectLaws.Groups(_project);
        static string Contents(LawGroup g) => $"{g.Id}|{g.Title}|{g.DefaultLaw}|{string.Join(" ", g.Laws)}";
        if (!groups.Select(Contents).SequenceEqual(LawPicks.Select(p => Contents(p.Group))))
        {
            LawPicks.Clear();
            foreach (var group in groups)
                LawPicks.Add(new LawPickViewModel(this, group));
        }
        foreach (var pick in LawPicks)
            pick.Refresh();

        var lawIds = groups.SelectMany(g => g.Laws).ToHashSet();

        Ideas.Clear();
        foreach (var id in Country.StartingLaws.Where(id => !lawIds.Contains(id)))
            Ideas.Add(new IdItem(id, new RelayCommand(() => Remove(Country.StartingLaws, id, "idea"))));

        Technologies.Clear();
        foreach (var id in Country.StartingTechnologies)
            Technologies.Add(new IdItem(id, new RelayCommand(() => Remove(Country.StartingTechnologies, id, "technology"))));

        Stockpile.Clear();
        foreach (var (equipment, amount) in Country.Stockpile)
            Stockpile.Add(new StockpileRowViewModel(this, equipment, amount));

        OnPropertyChanged(nameof(HasNoIdeas));
        OnPropertyChanged(nameof(HasNoTechnologies));
        OnPropertyChanged(nameof(HasNoStockpile));
    }
}
