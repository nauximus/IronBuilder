using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Projects;


namespace HOI4Builder.App.ViewModels;

public sealed record TargetOption(string Tag, string Display);

public sealed partial class CountrySubjectsViewModel : CountryTabViewModel
{
    private static readonly Regex AutonomyIdPattern = new("^[A-Za-z0-9_]+$", RegexOptions.Compiled);

    private readonly ModProject _project;

    public CountrySubjectsViewModel(Country country, ModProject project) : base(country, project.History)
    {
        _project = project;
        SyncRows();
        SyncTargets();
    }

    // Existing subjects
    public ObservableCollection<SubjectRowViewModel> Rows { get; } = new();

    public bool IsEmpty => Rows.Count == 0;

    // Add form
    public ObservableCollection<TargetOption> TargetOptions { get; } = new();

    [ObservableProperty]
    private TargetOption? _selectedTarget;

    [ObservableProperty]
    private string _newAutonomy = "";

    [ObservableProperty]
    private string _newFreedom = "50";

    [RelayCommand]
    private void AddSubject()
    {
        if (SelectedTarget is not { } target)
        {
            Error = "Choose the country that becomes the subject.";
            return;
        }

        var autonomy = NewAutonomy.Trim();
        if (!IsValidAutonomyId(autonomy))
        {
            Error = "The autonomy type is required and may only contain letters, digits and underscores.";
            return;
        }

        if (!TryParsePercent(NewFreedom, out var freedom))
        {
            Error = "Freedom must be a number from 0 to 100.";
            return;
        }

        if (Country.Subjects.Any(s => s.TargetTag == target.Tag))
        {
            Error = $"{target.Tag} is already a subject of {Country.Tag}";
            return;
        }
        if (_project.FindCountry(target.Tag)?.Subjects.Any(s => s.TargetTag == Country.Tag) == true)
        {
            Error = $"{target.Tag} already has {Country.Tag} as its subject.";
            return;
        }

        Error = null;

        History.Execute(new AddSubjectCommand(Country, new SubjectRelation
        {
            TargetTag = target.Tag,
            AutonomyType = autonomy,
            FreedomPercent = freedom,
        }));

        SelectedTarget = null; // autonomy and freedom stay, which is handy when adding several alike
    }

    // Used by rows so every edit shares this tab's error text and undo behavior
    internal void Edit<T>(string description, System.Func<T> get, System.Action<T> set, T value)
        => Apply(description, get, set, value);

    internal void Fail(string message) => Error = message;

    internal void RemoveSubject(SubjectRelation relation)
    {
        if (!Country.Subjects.Contains(relation))
            return;
        
        Error = null;
        History.Execute(new RemoveSubjectCommand(Country, relation));
    }

    internal Country? FindCountry(string tag) => _project.FindCountry(tag);

    internal static bool IsValidAutonomyId(string text) => AutonomyIdPattern.IsMatch(text);

    internal static bool TryParsePercent(string? text, out double value)
    {
        var s = (text ?? "").Trim().Replace(',', '.');

        // written so that NaN is rejected too.
        return double.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value)
            && value >= 0 && value <= 100;
    }

    internal static string FormatPercent(double value)
        => value.ToString("0.##", CultureInfo.InvariantCulture);

    // keeping lists in sync after undo, redo and edits elsewhere
    protected override void OnHistoryChanged()
    {
        SyncRows();
        SyncTargets();

        foreach (var row in Rows)
            row.Refresh();

        base.OnHistoryChanged();
    }

    // rows are rebuilt only when the list itself changed, so typing is never interrupted
    private void SyncRows()
    {
        if (Rows.Select(r => r.Relation).SequenceEqual(Country.Subjects))
            return;
        
        Rows.Clear();
        foreach (var relation in Country.Subjects)
            Rows.Add(new SubjectRowViewModel(this, relation));
    }

    // offers every other country that is not already a subject of this one
    private void SyncTargets()
    {
        var used = Country.Subjects.Select(s => s.TargetTag).ToHashSet();

        var wanted = _project.Countries
            .Where(c => c.Tag != Country.Tag && !used.Contains(c.Tag))
            .Select(c => new TargetOption(c.Tag, c.ToString()))
            .ToList();

        if (TargetOptions.SequenceEqual(wanted))
            return;

        TargetOptions.Clear();
        foreach (var option in wanted)
            TargetOptions.Add(option);
    }
}