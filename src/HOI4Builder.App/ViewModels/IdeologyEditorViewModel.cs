using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.ViewModels;

// yes / no / not set, for rules and flags the game treats as optional
public sealed record TriStateOption(bool? Value, string Display)
{
    public static readonly IReadOnlyList<TriStateOption> All = new[]
    {
        new TriStateOption(null, "(not set)"),
        new TriStateOption(true, "yes"),
        new TriStateOption(false, "no"),
    };

    public static TriStateOption For(bool? value) => All.First(o => o.Value == value);
}

public sealed record AiBehaviourOption(string Key, string Display);

public partial class IdeologyEditorViewModel : ViewModelBase, IDisposable
{
    private static readonly Regex IdPattern = new("^[a-z][a-z0-9_]*$");

    private readonly ModProject _project;
    private readonly UndoStack _history;

    public IdeologyEditorViewModel(IdeologyGroup group, ModProject project)
    {
        Group = group;
        _project = project;
        _history = project.History;
        _history.Changed += Refresh;

        Rules = new ObservableCollection<RuleRowViewModel>(
            IdeologyMapper.OrderRules(IdeologyGroup.KnownRules.Concat(group.Rules.Keys).Distinct())
                .Select(key => new RuleRowViewModel(group, key, _history)));
        SyncSubRows();
    }

    public void Dispose()
    {
        _history.Changed -= Refresh;
        foreach (var row in SubRows)
            row.Dispose();
    }

    public IdeologyGroup Group { get; }

    public string Id => Group.Id;
    public bool IsVanilla => Group.IsVanilla;

    public string OriginText => Group.IsVanilla
        ? Group.IsBare
            ? "Base-game ideology, not loaded: export keeps the game's own definition. Use \"Load from game\" to edit it."
            : "Base-game ideology: changing it makes the mod replace the game's 00_ideologies.txt."
        : "Added by this mod: exported to its own ideologies file, next to the game's.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => Error != null;

    // ---- names ----

    public string Name
    {
        get => Group.Name;
        set => Apply($"Rename {Id}", () => Group.Name, x => Group.Name = x, value?.Trim() ?? "");
    }

    public string Noun
    {
        get => Group.Noun;
        set => Apply($"Set noun of {Id}", () => Group.Noun, x => Group.Noun = x, value?.Trim() ?? "");
    }

    public string Description
    {
        get => Group.Description;
        set => Apply($"Set description of {Id}", () => Group.Description, x => Group.Description = x, value?.Trim() ?? "");
    }

    // ---- colour ----

    public string ColorR { get => Group.Color.R.ToString(CultureInfo.InvariantCulture); set => SetChannel(value, 0); }
    public string ColorG { get => Group.Color.G.ToString(CultureInfo.InvariantCulture); set => SetChannel(value, 1); }
    public string ColorB { get => Group.Color.B.ToString(CultureInfo.InvariantCulture); set => SetChannel(value, 2); }

    // the colour picker's value; one undo step per pick
    public Color ColorValue
    {
        get => Color.FromRgb(Group.Color.R, Group.Color.G, Group.Color.B);
        set => Apply($"Set colour of {Id}", () => Group.Color, x => Group.Color = x, new Rgb(value.R, value.G, value.B));
    }

    public IBrush ColorBrush => new SolidColorBrush(Color.FromRgb(Group.Color.R, Group.Color.G, Group.Color.B));

    private void SetChannel(string? text, int channel)
    {
        if (!byte.TryParse((text ?? "").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var v))
        {
            Error = "A colour channel is a whole number from 0 to 255.";
            OnPropertyChanged(string.Empty);
            return;
        }

        var c = Group.Color;
        var next = channel switch
        {
            0 => c with { R = v },
            1 => c with { G = v },
            _ => c with { B = v },
        };
        Apply($"Set colour of {Id}", () => Group.Color, x => Group.Color = x, next);
    }

    // ---- behaviour ----

    public static IReadOnlyList<AiBehaviourOption> AiOptions { get; } = new[]
    {
        new AiBehaviourOption("", "(none)"),
        new AiBehaviourOption("ai_democratic", "Democratic AI"),
        new AiBehaviourOption("ai_communist", "Communist AI"),
        new AiBehaviourOption("ai_fascist", "Fascist AI"),
        new AiBehaviourOption("ai_neutral", "Non-aligned AI"),
    };

    public AiBehaviourOption SelectedAi
    {
        get => AiOptions.FirstOrDefault(o => o.Key == Group.AiBehaviour) ?? AiOptions[0];
        set
        {
            if (value is not null)
                Apply($"Set AI behaviour of {Id}", () => Group.AiBehaviour, x => Group.AiBehaviour = x, value.Key);
        }
    }

    public IReadOnlyList<TriStateOption> TriStates => TriStateOption.All;

    public TriStateOption HostGovernmentInExile
    {
        get => TriStateOption.For(Group.CanHostGovernmentInExile);
        set
        {
            if (value is not null)
                Apply($"Set government in exile of {Id}", () => Group.CanHostGovernmentInExile, x => Group.CanHostGovernmentInExile = x, value.Value);
        }
    }

    public TriStateOption CanCollaborate
    {
        get => TriStateOption.For(Group.CanCollaborate);
        set
        {
            if (value is not null)
                Apply($"Set collaboration of {Id}", () => Group.CanCollaborate, x => Group.CanCollaborate = x, value.Value);
        }
    }

    public string WarImpact
    {
        get => Format(Group.WarImpactOnWorldTension);
        set => SetNumber(value, "war impact on world tension",
            () => Group.WarImpactOnWorldTension, x => Group.WarImpactOnWorldTension = x);
    }

    public string FactionImpact
    {
        get => Format(Group.FactionImpactOnWorldTension);
        set => SetNumber(value, "faction impact on world tension",
            () => Group.FactionImpactOnWorldTension, x => Group.FactionImpactOnWorldTension = x);
    }

    private void SetNumber(string? text, string label, Func<double?> get, Action<double?> set)
    {
        var s = (text ?? "").Trim().Replace(',', '.');
        double? value = null;

        if (s.Length > 0)
        {
            if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || !double.IsFinite(v))
            {
                Error = $"The {label} is a number such as 0.25, or empty for the game's default.";
                OnPropertyChanged(string.Empty);
                return;
            }
            value = v;
        }

        Apply($"Set {label} of {Id}", get, set, value);
    }

    private static string Format(double? value) =>
        value?.ToString("0.###", CultureInfo.InvariantCulture) ?? "";

    // ---- rules ----

    public ObservableCollection<RuleRowViewModel> Rules { get; }

    // ---- sub-ideologies ----

    public ObservableCollection<SubIdeologyRowViewModel> SubRows { get; } = new();

    public bool HasNoSubs => SubRows.Count == 0;

    [ObservableProperty]
    private string _newSubId = "";

    [RelayCommand]
    private void AddSub()
    {
        var id = NewSubId.Trim().ToLowerInvariant();

        Error = !IdPattern.IsMatch(id) ? "A sub-ideology id uses lowercase letters, digits and underscores, and starts with a letter."
              : _project.AllSubIdeologies().Contains(id) ? $"The sub-ideology {id} already exists."
              : _project.FindIdeology(id) != null ? $"{id} is already an ideology id."
              // a first sub-ideology would make this the whole definition, dropping the game's others
              : Group.IsBare && Group.IsVanilla
                ? $"{Group.Id} still uses the game's own definition. Use Load from game first, so the game's sub-ideologies are kept when you add {id}."
              : null;
        if (Error != null)
            return;

        _history.Execute(new AddSubIdeologyCommand(Group, new SubIdeology(id)));
        NewSubId = "";
    }

    public void RemoveSub(SubIdeology sub)
    {
        var users = _project.Countries.Where(c => c.InitialLeaderSubIdeology == sub.Id).Select(c => c.Tag)
            .Concat(_project.Characters.Where(c => c.Leader?.SubIdeology == sub.Id).Select(c => c.Id))
            .ToList();
        if (users.Count > 0)
        {
            Error = $"{string.Join(", ", users)} {(users.Count == 1 ? "has" : "have")} a leader of {sub.Id}. Change that first.";
            return;
        }

        Error = null;
        _history.Execute(new RemoveSubIdeologyCommand(Group, sub));
    }

    private void SyncSubRows()
    {
        if (SubRows.Select(r => r.Sub).SequenceEqual(Group.SubIdeologies))
            return;

        foreach (var row in SubRows)
            row.Dispose();
        SubRows.Clear();
        foreach (var sub in Group.SubIdeologies)
            SubRows.Add(new SubIdeologyRowViewModel(this, sub, _history));

        OnPropertyChanged(nameof(HasNoSubs));
    }

    // ---- advanced script ----

    public string ExtraScript
    {
        get => Group.ExtraScript;
        set
        {
            var text = (value ?? "").Replace("\r\n", "\n").TrimEnd();
            if (!IdeologyMapper.TryParseScript(text, out var parseError))
            {
                Error = $"The advanced script does not parse, so it was not applied: {parseError}";
                return;   // the text stays in the box for fixing
            }

            Apply($"Edit advanced script of {Id}", () => Group.ExtraScript, x => Group.ExtraScript = x, text);
        }
    }

    // ---- shared ----

    private void Apply<T>(string description, Func<T> get, Action<T> set, T value)
    {
        Error = null;
        if (EqualityComparer<T>.Default.Equals(get(), value))
            return;

        _history.Execute(new PropertyChangeCommand<T>(description, get, set, value));
    }

    private void Refresh()
    {
        SyncSubRows();
        foreach (var rule in Rules)
            rule.Refresh();
        OnPropertyChanged(string.Empty);
    }
}

public partial class RuleRowViewModel : ViewModelBase
{
    private readonly IdeologyGroup _group;
    private readonly UndoStack _history;

    public RuleRowViewModel(IdeologyGroup group, string key, UndoStack history)
    {
        _group = group;
        Key = key;
        _history = history;
    }

    public string Key { get; }

    // "can_send_volunteers" -> "Can send volunteers"
    public string Display => char.ToUpperInvariant(Key[0]) + Key[1..].Replace('_', ' ');

    public IReadOnlyList<TriStateOption> Options => TriStateOption.All;

    public TriStateOption Selected
    {
        get => TriStateOption.For(_group.Rules.TryGetValue(Key, out var v) ? v : null);
        set
        {
            if (value is null || value.Value == (_group.Rules.TryGetValue(Key, out var v) ? v : null))
                return;
            _history.Execute(new SetIdeologyRuleCommand(_group, Key, value.Value));
        }
    }

    public void Refresh() => OnPropertyChanged(nameof(Selected));
}

public partial class SubIdeologyRowViewModel : ViewModelBase, IDisposable
{
    private readonly IdeologyEditorViewModel _owner;
    private readonly UndoStack _history;

    public SubIdeologyRowViewModel(IdeologyEditorViewModel owner, SubIdeology sub, UndoStack history)
    {
        _owner = owner;
        Sub = sub;
        _history = history;
        _history.Changed += Refresh;
    }

    public void Dispose() => _history.Changed -= Refresh;

    public SubIdeology Sub { get; }

    public string Id => Sub.Id;

    public string Name
    {
        get => Sub.Name;
        set => Apply($"Rename {Sub.Id}", () => Sub.Name, x => Sub.Name = x, value?.Trim() ?? "");
    }

    public string Description
    {
        get => Sub.Description;
        set => Apply($"Set description of {Sub.Id}", () => Sub.Description, x => Sub.Description = x, value?.Trim() ?? "");
    }

    public bool CanBeRandomlySelected
    {
        get => Sub.CanBeRandomlySelected;
        set => Apply($"Set random leaders for {Sub.Id}", () => Sub.CanBeRandomlySelected, x => Sub.CanBeRandomlySelected = x, value);
    }

    [RelayCommand]
    private void Remove() => _owner.RemoveSub(Sub);

    private void Apply<T>(string description, Func<T> get, Action<T> set, T value)
    {
        if (EqualityComparer<T>.Default.Equals(get(), value))
            return;
        _history.Execute(new PropertyChangeCommand<T>(description, get, set, value));
    }

    private void Refresh() => OnPropertyChanged(string.Empty);
}
