using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.ViewModels;

public sealed record IdeologyOption(string Id, string Display);

public sealed class CountryGovernmentViewModel : CountryTabViewModel
{
    private static readonly IdeologyOption NotSet = new("", "(not set)");
    private static readonly string[] DateFormats = { "yyyy.M.d", "yyyy-M-d" };

    private readonly ModProject _project;

    public CountryGovernmentViewModel(Country country, ModProject project) : base(country, project.History)
    {
        _project = project;
        SyncOptions();
    }

    // ---- Ruling ideology ----
    public ObservableCollection<IdeologyOption> RulingOptions { get; } = new();

    public IdeologyOption? SelectedRuling
    {
        get => RulingOptions.FirstOrDefault(o => o.Id == Country.RulingIdeology);
        set
        {
            // The ComboBox sets null while its list is rebuilt, which is not a user choice.
            if (value is null || value.Id == Country.RulingIdeology)
                return;

            Error = null;

            var commands = new List<IEditCommand>
            {
                new PropertyChangeCommand<string>($"Set ruling ideology of {Country.Tag}",
                    () => Country.RulingIdeology, x => Country.RulingIdeology = x, value.Id),
            };

            // A leader sub-ideology from another group no longer fits, so it is cleared in the same step.
            var sub = Country.InitialLeaderSubIdeology;
            var group = _project.FindIdeology(value.Id);
            if (sub.Length > 0 && group is { SubIdeologies.Count: > 0 } && !group.SubIdeologyIds.Contains(sub))
            {
                commands.Add(new PropertyChangeCommand<string>($"Clear leader sub-ideology of {Country.Tag}",
                    () => Country.InitialLeaderSubIdeology, x => Country.InitialLeaderSubIdeology = x, ""));
            }

            History.Execute(new CompositeCommand($"Set ruling ideology of {Country.Tag}", commands));
        }
    }

    // ---- Leader sub-ideology ----
    public string LeaderSubIdeology
    {
        get => Country.InitialLeaderSubIdeology;
        set
        {
            value = value?.Trim() ?? "";
            var group = _project.FindIdeology(Country.RulingIdeology);

            if (value.Length > 0 && group is { SubIdeologies.Count: > 0 } && !group.SubIdeologyIds.Contains(value))
            {
                Error = $"'{value}' is not a sub-ideology of {group.Id}. Choose one of: {string.Join(", ", group.SubIdeologyIds)}.";
                OnPropertyChanged();   // puts the old value back in the box
                return;
            }

            Apply($"Set leader sub-ideology of {Country.Tag}",
                () => Country.InitialLeaderSubIdeology, x => Country.InitialLeaderSubIdeology = x, value);
        }
    }

    public string SubIdeologyHint
    {
        get
        {
            var group = _project.FindIdeology(Country.RulingIdeology);

            if (group is null)
                return "Choose a ruling ideology first.";

            return group.SubIdeologies.Count > 0
                ? $"Available for {group.Id}: {string.Join(", ", group.SubIdeologyIds)}"
                : $"No sub-ideologies are defined for {group.Id} yet, so any id is accepted.";
        }
    }

    // ---- Starting leader (from Country > Characters) ----
    public string StartingLeaderText
    {
        get
        {
            var groups = LeaderIdeologies.For(_project);
            var leaders = _project.CharactersOf(Country.Tag)
                .Where(c => c.RecruitedAtStart && c.Leader != null)
                .ToList();

            if (leaders.FirstOrDefault(c => groups.TryGetValue(c.Leader!.SubIdeology, out var g) && g == Country.RulingIdeology) is { } leader)
                return $"Starting leader: {leader} ({leader.Leader!.SubIdeology}), from Country > Characters.";

            if (leaders.Count == 0)
                return "No leader on Country > Characters, so the game makes one up with the sub-ideology above.";

            return Country.RulingIdeology.Length == 0
                ? $"Recruited leaders: {string.Join(", ", leaders)}. Choose a ruling ideology to make one of them the starting leader."
                : $"None of the recruited leaders ({string.Join(", ", leaders)}) belongs to the ruling ideology, so the game makes one up.";
        }
    }

    // ---- Elections ----
    public bool ElectionsAllowed
    {
        get => Country.ElectionsAllowed;
        set => Apply($"Set elections allowed for {Country.Tag}",
            () => Country.ElectionsAllowed, x => Country.ElectionsAllowed = x, value);
    }

    public string ElectionFrequency
    {
        get => Country.ElectionFrequency.ToString(CultureInfo.InvariantCulture);
        set
        {
            value = value?.Trim() ?? "";

            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var months) || months < 1)
            {
                Error = "The election frequency must be a whole number of months, 1 or more.";
                OnPropertyChanged();
                return;
            }

            Apply($"Set election frequency of {Country.Tag}",
                () => Country.ElectionFrequency, x => Country.ElectionFrequency = x, months);
        }
    }

    // Shown and typed in the game's own date style: year.month.day
    public string LastElection
    {
        get => Country.LastElection?.ToString("yyyy.M.d", CultureInfo.InvariantCulture) ?? "";
        set
        {
            value = value?.Trim() ?? "";
            DateOnly? parsed = null;

            if (value.Length > 0)
            {
                if (!DateOnly.TryParseExact(value, DateFormats, CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var date))
                {
                    Error = "Enter the date as year.month.day, for example 1936.11.3.";
                    OnPropertyChanged();
                    return;
                }

                parsed = date;
            }

            Apply($"Set last election of {Country.Tag}",
                () => Country.LastElection, x => Country.LastElection = x, parsed);
        }
    }

    // ---- Internals ----
    protected override void OnHistoryChanged()
    {
        SyncOptions();   // the ideology list can change while this tab is open
        base.OnHistoryChanged();
    }

    // Edited in place so the ComboBox keeps its ItemsSource and does not lose its selection.
    private void SyncOptions()
    {
        var wanted = new List<IdeologyOption> { NotSet };
        wanted.AddRange(_project.Ideologies.Select(i => new IdeologyOption(i.Id, i.Id)));

        var current = Country.RulingIdeology;
        if (current.Length > 0 && wanted.All(o => o.Id != current))
            wanted.Add(new IdeologyOption(current, $"{current} (missing)"));

        if (RulingOptions.SequenceEqual(wanted))
            return;

        RulingOptions.Clear();
        foreach (var option in wanted)
            RulingOptions.Add(option);
    }
}