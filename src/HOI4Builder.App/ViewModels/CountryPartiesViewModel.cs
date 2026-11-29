using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reflection;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.ViewModels;

public sealed class CountryPartiesViewModel : CountryTabViewModel
{
    private readonly ModProject _project;

    public CountryPartiesViewModel(Country country, ModProject project) : base(country, project.History)
    {
        _project = project;
        SyncRows();
    }
    
    public ObservableCollection<PartyRowViewModel> Rows { get; } = new();

    // every stored value counts, including ones for ideologies that no longer exist.
    public int Total => Country.PartyPopularity.Values.Sum();

    public bool TotalIsValid => Total == 100;

    public string TotalText => TotalIsValid
        ? "Total: 100%"
        : $"Total: {Total}%. Popularity should add up to 100%.";

    // rows calls these so every edit shares this tab's error text and undo behavior
    internal void Edit<T>(string description, Func<T> get, Action<T> set, T value)
        => Apply(description, get, set , value);

    internal void Fail(string message) => Error = message;

    protected override void OnHistoryChanged()
    {
        SyncRows();
        foreach (var row in Rows)
            row.Refresh();
        base.OnHistoryChanged();
    }

    // one row per project ideology, then any extra ideology ids the country still stores data for.
    private void SyncRows()
    {
        var known = _project.Ideologies.Select(i => i.Id).ToList();

        var extras = Country.PartyPopularity.Keys
            .Concat(Country.PartyNames.Keys)
            .Concat(Country.IdeologyNames.Keys)
            .Where(id => !known.Contains(id))
            .Distinct()
            .OrderBy(id => id, StringComparer.Ordinal);

        var wanted = known.Select(id => (Id: id, Missing: false))
            .Concat(extras.Select(id => (Id: id, Missing: true)))
            .ToList();

        // rebuilt only when the list of ideologies chnged, so typing is never interrupted.
        if (Rows.Select(r => (Id: r.Id, Missing: r.IsMissing)).SequenceEqual(wanted))
            return;
        
        Rows.Clear();
        foreach (var (id, missing) in wanted)
            Rows.Add(new PartyRowViewModel(this, Country, id, missing));
    }
}