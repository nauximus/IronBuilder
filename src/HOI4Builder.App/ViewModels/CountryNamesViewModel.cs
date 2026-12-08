using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.ViewModels;

// The country's name, definite name and adjective while one ideology rules.
public sealed class IdeologyNameRowViewModel : ViewModelBase
{
    private readonly CountryNamesViewModel _owner;
    private readonly Country _country;

    public IdeologyNameRowViewModel(CountryNamesViewModel owner, Country country, string id, bool isMissing)
    {
        _owner = owner;
        _country = country;
        Id = id;
        IsMissing = isMissing;
    }

    public string Id { get; }
    public bool IsMissing { get; }
    public string Display => IsMissing ? $"{Id} (missing)" : Id;
    public string KeyHint => $"{_country.Tag}_{Id}";

    public string Name
    {
        get => _country.IdeologyNames.GetValueOrDefault(Id, "");
        set => _owner.SetEntry(_country.IdeologyNames, Id, value, $"Set {_country.Tag}'s {Id} name");
    }

    public string DefiniteName
    {
        get => _country.IdeologyDefiniteNames.GetValueOrDefault(Id, "");
        set => _owner.SetEntry(_country.IdeologyDefiniteNames, Id, value, $"Set {_country.Tag}'s {Id} definite name");
    }

    public string Adjective
    {
        get => _country.IdeologyAdjectives.GetValueOrDefault(Id, "");
        set => _owner.SetEntry(_country.IdeologyAdjectives, Id, value, $"Set {_country.Tag}'s {Id} adjective");
    }

    public void Refresh() => OnPropertyChanged(string.Empty);
}

public sealed partial class IdentityRowViewModel : ViewModelBase
{
    private readonly CountryNamesViewModel _owner;

    public IdentityRowViewModel(CountryNamesViewModel owner, CosmeticIdentity identity)
    {
        _owner = owner;
        Identity = identity;
    }

    public CosmeticIdentity Identity { get; }
    public string Id => Identity.Id;

    public string DisplayName
    {
        get => Identity.DisplayName;
        set => _owner.Edit($"Set the name of identity {Id}", () => Identity.DisplayName, x => Identity.DisplayName = x, value?.Trim() ?? "");
    }

    public string DefiniteName
    {
        get => Identity.DefiniteName;
        set => _owner.Edit($"Set the definite name of identity {Id}", () => Identity.DefiniteName, x => Identity.DefiniteName = x, value?.Trim() ?? "");
    }

    public string Adjective
    {
        get => Identity.Adjective;
        set => _owner.Edit($"Set the adjective of identity {Id}", () => Identity.Adjective, x => Identity.Adjective = x, value?.Trim() ?? "");
    }

    [RelayCommand]
    private void Remove() => _owner.RemoveIdentity(Identity);

    public void Refresh() => OnPropertyChanged(string.Empty);
}

public sealed record IdentityOption(string Id, string Display);

// Names & identities tab: names per ideology, cosmetic identities and the starting identity.
public sealed partial class CountryNamesViewModel : CountryTabViewModel
{
    private static readonly IdentityOption NoIdentity = new("", "(none)");

    private readonly ModProject _project;

    public CountryNamesViewModel(Country country, ModProject project) : base(country, project.History)
    {
        _project = project;
        _newIdentityId = country.Tag + "_";
        Sync();
    }

    public ObservableCollection<IdeologyNameRowViewModel> IdeologyRows { get; } = new();

    public ObservableCollection<IdentityRowViewModel> Identities { get; } = new();
    public bool HasNoIdentities => Identities.Count == 0;

    public ObservableCollection<IdentityOption> StartingOptions { get; } = new();

    public IdentityOption? StartingIdentity
    {
        get => StartingOptions.FirstOrDefault(o => o.Id == Country.StartingCosmeticTag)
               ?? StartingOptions.FirstOrDefault();
        set
        {
            if (value is not null)
                Apply($"Set {Country.Tag}'s starting identity", () => Country.StartingCosmeticTag,
                    x => Country.StartingCosmeticTag = x, value.Id);
        }
    }

    [ObservableProperty] private string _newIdentityId;
    [ObservableProperty] private string _newIdentityName = "";

    [RelayCommand]
    private void AddIdentity()
    {
        var id = NewIdentityId.Trim();
        if (!GameLists.IsScriptId(id) || id == Country.Tag + "_")
        {
            Error = $"Enter an identity id, e.g. {Country.Tag}_kingdom (letters, digits and underscores).";
            return;
        }

        if (Country.CosmeticIdentities.Any(i => i.Id == id))
        {
            Error = $"{Country.Tag} already has an identity {id}.";
            return;
        }

        var identity = new CosmeticIdentity { Id = id, DisplayName = NewIdentityName.Trim() };
        Error = null;
        History.Execute(new ListContentsCommand<CosmeticIdentity>(
            $"Add identity {id} to {Country.Tag}", Country.CosmeticIdentities,
            Country.CosmeticIdentities.Append(identity)));

        NewIdentityId = Country.Tag + "_";
        NewIdentityName = "";
    }

    internal void RemoveIdentity(CosmeticIdentity identity)
    {
        var steps = new List<IEditCommand>
        {
            new ListContentsCommand<CosmeticIdentity>("Remove identity", Country.CosmeticIdentities,
                Country.CosmeticIdentities.Where(i => i != identity)),
        };

        // don't leave the country starting with an identity that no longer exists
        if (Country.StartingCosmeticTag == identity.Id)
            steps.Add(new PropertyChangeCommand<string>("", () => Country.StartingCosmeticTag,
                x => Country.StartingCosmeticTag = x, ""));

        Error = null;
        History.Execute(new CompositeCommand($"Remove identity {identity.Id} from {Country.Tag}", steps));
    }

    internal void SetEntry(Dictionary<string, string> dictionary, string key, string? value, string description)
    {
        var text = value?.Trim() ?? "";
        if (dictionary.GetValueOrDefault(key, "") == text)
            return;

        Error = null;
        History.Execute(text.Length == 0
            ? DictionaryEntryCommand<string, string>.Remove(description, dictionary, key)
            : DictionaryEntryCommand<string, string>.Set(description, dictionary, key, text));
    }

    internal void Edit<T>(string description, Func<T> get, Action<T> set, T value) => Apply(description, get, set, value);

    // ---- names for generated characters (common/names) ----

    // the game's lists, for the hints and to check NamesFrom; empty without an install folder
    private IReadOnlyDictionary<string, NameLists> GameNames => CountryNames.LoadGame(_project.GameInstallFolder);

    public string NamesFrom
    {
        get => Country.NamesFrom;
        set
        {
            var tag = (value ?? "").Trim().ToUpperInvariant();
            Apply($"Set where {Country.Tag}'s character names come from", () => Country.NamesFrom, x => Country.NamesFrom = x, tag);
            if (tag.Length > 0 && GameNames.Count > 0 && !GameNames.ContainsKey(tag))
                Error = $"{tag} has no names in the game's common/names, so only the lists typed below are used.";
            OnPropertyChanged(string.Empty);
        }
    }

    public string NamesFromPlaceholder => CountryNames.DefaultSource(Country);

    public string NamesFromHint =>
        $"A base-game tag whose lists fill any list left empty below. Empty uses {CountryNames.DefaultSource(Country)}, which fits the graphical culture.";

    public string MaleNamesText
    {
        get => CountryNames.Format(Country.MaleNames);
        set => SetNames("male first names", () => Country.MaleNames, x => Country.MaleNames = x, value);
    }

    public string FemaleNamesText
    {
        get => CountryNames.Format(Country.FemaleNames);
        set => SetNames("female first names", () => Country.FemaleNames, x => Country.FemaleNames = x, value);
    }

    public string SurnamesText
    {
        get => CountryNames.Format(Country.Surnames);
        set => SetNames("surnames", () => Country.Surnames, x => Country.Surnames = x, value);
    }

    // what an empty list falls back to, e.g. "Empty: ENG's 52 names from the game"
    public string MaleNamesHint => FallbackHint(Country.MaleNames, l => l.Male);
    public string FemaleNamesHint => FallbackHint(Country.FemaleNames, l => l.Female);
    public string SurnamesHint => FallbackHint(Country.Surnames, l => l.Surnames);

    private string FallbackHint(List<string> own, Func<NameLists, IReadOnlyList<string>> pick)
    {
        if (own.Count > 0)
            return $"{own.Count} of its own";

        var source = CountryNames.SourceFor(Country);
        if (GameNames.Count == 0)
            return $"Empty: {source}'s from the game, once the HOI4 install folder is set";
        return GameNames.TryGetValue(source, out var lists) && pick(lists).Count > 0
            ? $"Empty: {source}'s {pick(lists).Count} from the game"
            : $"Empty, and {source} has none in the game";
    }

    private void SetNames(string what, Func<List<string>> get, Action<List<string>> set, string? text)
    {
        var names = CountryNames.Parse(text);
        Error = null;
        if (!get().SequenceEqual(names))
            History.Execute(new PropertyChangeCommand<List<string>>($"Set {Country.Tag}'s {what}", get, set, names));
        OnPropertyChanged(string.Empty);
    }

    protected override void OnHistoryChanged()
    {
        Sync();
        base.OnHistoryChanged();
    }

    private void Sync()
    {
        // ideology rows: project ideologies, then ids the country still stores names for
        var known = _project.Ideologies.Select(i => i.Id).ToList();
        var extras = Country.IdeologyNames.Keys
            .Concat(Country.IdeologyDefiniteNames.Keys)
            .Concat(Country.IdeologyAdjectives.Keys)
            .Where(id => !known.Contains(id))
            .Distinct()
            .OrderBy(id => id, StringComparer.Ordinal);
        var wanted = known.Select(id => (id, false)).Concat(extras.Select(id => (id, true))).ToList();

        if (!IdeologyRows.Select(r => (r.Id, r.IsMissing)).SequenceEqual(wanted))
        {
            IdeologyRows.Clear();
            foreach (var (id, missing) in wanted)
                IdeologyRows.Add(new IdeologyNameRowViewModel(this, Country, id, missing));
        }
        else
        {
            foreach (var row in IdeologyRows)
                row.Refresh();
        }

        // identities: rebuilt only when the list itself changed, so typing isn't interrupted
        if (!Identities.Select(r => r.Identity).SequenceEqual(Country.CosmeticIdentities))
        {
            Identities.Clear();
            foreach (var identity in Country.CosmeticIdentities)
                Identities.Add(new IdentityRowViewModel(this, identity));
        }
        else
        {
            foreach (var row in Identities)
                row.Refresh();
        }

        var options = new[] { NoIdentity }
            .Concat(Country.CosmeticIdentities.Select(i => new IdentityOption(i.Id,
                string.IsNullOrWhiteSpace(i.DisplayName) ? i.Id : $"{i.Id} - {i.DisplayName}")))
            .ToList();

        // a starting id that is no longer in the list is still shown, so it can be seen and changed
        if (Country.StartingCosmeticTag.Length > 0 && options.All(o => o.Id != Country.StartingCosmeticTag))
            options.Add(new IdentityOption(Country.StartingCosmeticTag, $"{Country.StartingCosmeticTag} (missing)"));

        if (!StartingOptions.SequenceEqual(options))
        {
            StartingOptions.Clear();
            foreach (var option in options)
                StartingOptions.Add(option);
        }

        OnPropertyChanged(nameof(HasNoIdentities));
        OnPropertyChanged(nameof(StartingIdentity));
    }
}
