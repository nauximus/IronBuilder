using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Projects;
using HOI4Builder.Core.Script;

namespace HOI4Builder.App.ViewModels;

public sealed class EventRow : ObservableObject
{
    public EventRow(ModEvent e) => Event = e;

    public ModEvent Event { get; }
    public string Title => Event.Name.Length > 0 ? Event.Name : Event.IsHidden ? "(hidden)" : Event.Id;
    public string Subtitle => Event.Id + (Event.Kind == ModEvent.News ? " - news" : "") + (Event.IsHidden ? " - hidden" : "");

    public void Refresh() => OnPropertyChanged(string.Empty);
}

// Country > Events.
public sealed partial class EventsViewModel : ViewModelBase
{
    public static IReadOnlyList<string> KindNames { get; } = new[] { "Country event", "News event" };

    private readonly ModProject _project;

    public EventsViewModel(ModProject project)
    {
        _project = project;
        _newNamespace = ModIdNamespace(project);
        Sync();
        project.History.Changed += Sync;
    }

    private static string ModIdNamespace(ModProject project)
    {
        var id = new string(project.ModId.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_').ToArray());
        return id.Length == 0 || char.IsAsciiDigit(id[0]) ? "mod_" + id : id;
    }

    public ObservableCollection<EventRow> Rows { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEvent), nameof(HasNoEvent))]
    [NotifyCanExecuteChangedFor(nameof(DuplicateCommand), nameof(DeleteCommand))]
    private EventRow? _selectedRow;

    public bool HasEvent => SelectedRow != null;
    public bool HasNoEvent => !HasEvent;

    [ObservableProperty]
    private EventEditorViewModel? _editor;

    [ObservableProperty]
    private int _tab;

    [ObservableProperty]
    private string _filter = "";

    partial void OnFilterChanged(string value) => Sync();

    [ObservableProperty]
    private string _newTitle = "";

    [ObservableProperty]
    private string _newNamespace;

    [ObservableProperty]
    private int _newKind;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => Error != null;

    public string CountText => _project.Events.Count == 1 ? "1 event" : $"{_project.Events.Count} events";

    private string FreeId(string ns)
    {
        var game = GameScriptLists.For(_project.GameInstallFolder).Events;
        int n = 1;
        while (game.ContainsKey($"{ns}.{n}") || _project.Events.Any(e => e.Id == $"{ns}.{n}"))
            n++;
        return $"{ns}.{n}";
    }

    [RelayCommand]
    private void Add()
    {
        var ns = NewNamespace.Trim();
        if (!ModEvent.IsValidId(ns + ".1"))
        {
            Error = "The namespace may only use letters, digits and underscores, and can't start with a digit.";
            return;
        }
        var e = new ModEvent { Id = FreeId(ns), Name = NewTitle.Trim(), Kind = NewKind == 1 ? ModEvent.News : ModEvent.Country };
        e.Body.Add("is_triggered_only", "yes");
        if (e.Kind == ModEvent.News)
            e.Body.Add("major", "yes");
        e.Options.Add(new EventOption { Name = "OK" });
        NewTitle = "";
        Insert(e);
    }

    private void Insert(ModEvent e)
    {
        Error = null;
        Filter = "";
        _project.History.Execute(new ListContentsCommand<ModEvent>($"Add event {e.Id}", _project.Events, _project.Events.Append(e)));
        Select(e.Id);
    }

    [RelayCommand(CanExecute = nameof(HasEvent))]
    private void Duplicate()
    {
        if (SelectedRow?.Event is not { } source)
            return;
        var copy = source.Copy();
        copy.Id = FreeId(source.Namespace.Length > 0 ? source.Namespace : ModIdNamespace(_project));
        Insert(copy);
    }

    [RelayCommand(CanExecute = nameof(HasEvent))]
    private void Delete()
    {
        if (SelectedRow?.Event is not { } e)
            return;
        Error = null;
        _project.History.Execute(new ListContentsCommand<ModEvent>($"Delete event {e.Id}", _project.Events, _project.Events.Where(x => x != e)));
    }

    // used by Review validation too
    public void Select(string id)
    {
        if (_project.Events.All(e => e.Id != id))
            return;
        if (Rows.All(r => r.Event.Id != id))
            Filter = "";
        SelectedRow = Rows.FirstOrDefault(r => r.Event.Id == id);
    }

    partial void OnSelectedRowChanged(EventRow? value)
    {
        if (value != null && Editor?.Item == value.Event)
            return;
        Editor?.Dispose();
        Editor = value is null ? null : new EventEditorViewModel(_project, value.Event);
    }

    private void Sync()
    {
        var text = Filter.Trim();
        bool Shown(ModEvent e) => text.Length == 0 || e.Id.Contains(text, StringComparison.OrdinalIgnoreCase)
            || e.Name.Contains(text, StringComparison.OrdinalIgnoreCase);
        var wanted = _project.Events.Where(Shown).ToList();
        var index = SelectedRow is { } s ? Rows.IndexOf(s) : 0;
        var selected = SelectedRow?.Event;

        for (int i = Rows.Count - 1; i >= 0; i--)
            if (!wanted.Contains(Rows[i].Event))
                Rows.RemoveAt(i);
        for (int i = 0; i < wanted.Count; i++)
        {
            var existing = Rows.FirstOrDefault(r => r.Event == wanted[i]);
            if (existing is null)
                Rows.Insert(i, new EventRow(wanted[i]));
            else if (Rows.IndexOf(existing) != i)
                Rows.Move(Rows.IndexOf(existing), i);
        }
        foreach (var row in Rows)
            row.Refresh();

        if (SelectedRow is null || SelectedRow.Event != selected || !Rows.Contains(SelectedRow))
            SelectedRow = Rows.FirstOrDefault(r => r.Event == selected)
                ?? (Rows.Count == 0 ? null : Rows[Math.Clamp(index, 0, Rows.Count - 1)]);
        OnPropertyChanged(nameof(CountText));
    }
}

public sealed partial class EventEditorViewModel : ScriptItemViewModel
{
    private readonly ModEvent _e;

    public EventEditorViewModel(ModProject project, ModEvent e)
        : base(project, e, s => s.StartsWith("GFX_report_event", StringComparison.Ordinal) || s.StartsWith("GFX_news_event", StringComparison.Ordinal))
    {
        _e = e;
        Trigger = Section("trigger", ScriptRowCatalog.Triggers, "Happens when", "All of these must hold. An event that is only fired by script checks them when fired.");
        WaitTime = Section("mean_time_to_happen", ScriptRowCatalog.WaitTimes, "Average wait", "How long it takes to happen once the conditions hold. Not used for events only fired by script.");
        Immediate = Section("immediate", ScriptRowCatalog.Effects, "Before it is shown", "Effects that happen as the event appears, before an option is picked.");
        Refresh();
    }

    protected override IReadOnlyList<string> SpritePrefixes { get; } = new[] { "" };

    public ScriptSectionViewModel Trigger { get; }
    public ScriptSectionViewModel WaitTime { get; }
    public ScriptSectionViewModel Immediate { get; }

    public override string Id
    {
        get => _e.Id;
        set
        {
            var id = value?.Trim() ?? "";
            Rename(id, !ModEvent.IsValidId(id) ? "The id must be a namespace, a dot and a number, like my_mod.1."
                : Project.Events.Any(x => x != _e && x.Id == id) ? $"{id} is already used by another event."
                : GameScriptLists.For(Project.GameInstallFolder).Events.ContainsKey(id) ? $"The game already has an event {id}."
                : null, ScriptFieldKind.Event);
        }
    }

    public IReadOnlyList<string> KindNames => EventsViewModel.KindNames;

    public int Kind
    {
        get => _e.Kind == ModEvent.News ? 1 : 0;
        set
        {
            if (value >= 0)
                Apply($"Set kind of {_e.Id}", () => _e.Kind, x => _e.Kind = x, value == 1 ? ModEvent.News : ModEvent.Country);
        }
    }

    public bool TriggeredOnly { get => GetFlag("is_triggered_only"); set => SetFlag("is_triggered_only", value); }
    public bool OnlyOnce { get => GetFlag("fire_only_once"); set => SetFlag("fire_only_once", value); }
    public bool Hidden { get => GetFlag("hidden"); set => SetFlag("hidden", value); }
    public bool Major { get => GetFlag("major"); set => SetFlag("major", value); }

    [ObservableProperty]
    private string _firedBy = "";

    public override string Preview => EventExporter.Preview(_e);

    // ---------------- Options ----------------

    public ObservableCollection<EventOptionViewModel> OptionItems { get; } = new();
    public bool HasNoOptions => OptionItems.Count == 0;

    private void SetOptions(string description, IEnumerable<EventOption> options) =>
        Project.History.Execute(new ListContentsCommand<EventOption>(description, _e.Options, options));

    [RelayCommand]
    private void AddOption() => SetOptions($"Add option to {_e.Id}", _e.Options.Append(new EventOption()));

    [RelayCommand]
    private void RemoveOption(EventOptionViewModel? option)
    {
        if (option != null)
            SetOptions($"Remove option from {_e.Id}", _e.Options.Where(o => o != option.Option));
    }

    [RelayCommand]
    private void MoveOptionUp(EventOptionViewModel? option)
    {
        var i = option is null ? -1 : _e.Options.IndexOf(option.Option);
        if (i < 1)
            return;
        var options = _e.Options.ToList();
        (options[i - 1], options[i]) = (options[i], options[i - 1]);
        SetOptions($"Move option of {_e.Id}", options);
    }

    protected override void Refresh()
    {
        for (int i = OptionItems.Count - 1; i >= 0; i--)
            if (!_e.Options.Contains(OptionItems[i].Option))
            {
                Forget(OptionItems[i].Sections);
                OptionItems.RemoveAt(i);
            }
        for (int i = 0; i < _e.Options.Count; i++)
        {
            var existing = OptionItems.FirstOrDefault(o => o.Option == _e.Options[i]);
            if (existing is null)
                OptionItems.Insert(i, NewOption(_e.Options[i]));
            else if (OptionItems.IndexOf(existing) != i)
                OptionItems.Move(OptionItems.IndexOf(existing), i);
        }
        foreach (var option in OptionItems)
            option.Refresh();
        Refreshed();
    }

    private void Refreshed()
    {
        var sources = ScriptReferences.Sources(Project)
            .Where(s => s.Lines.Any(l => l.Entry.Value is PdxScalar v && v.Text == _e.Id && FocusScript.FieldOf(l.Parent, l.Entry)?.Kind == ScriptFieldKind.Event))
            .Select(s => s.Name).Distinct().ToList();
        FiredBy = sources.Count == 0 ? "No focus, decision or event fires it." : $"Fired by {string.Join(", ", sources)}.";
        OnPropertyChanged(nameof(HasNoOptions));
    }

    private EventOptionViewModel NewOption(EventOption option)
    {
        string Owner() => $"{_e.Id} option {_e.Options.IndexOf(option) + 1}";
        return new EventOptionViewModel(this, _e, option,
            Section(ItemScript.RestSection(option, ItemScript.Effects, ScriptRowCatalog.Effects, Owner), "Effects"),
            Section(ItemScript.Section(option, "trigger", ScriptRowCatalog.Triggers, Owner), "Offered when", "The option is hidden unless all of these hold."),
            Section(ItemScript.Section(option, "ai_chance", ScriptRowCatalog.AiWeight, Owner), "AI chance", "How likely the AI is to pick it."));
    }

    internal void SetOptionName(EventOption option, string name) =>
        Apply($"Set option text of {_e.Id}", () => option.Name, x => option.Name = x, name);
}

public sealed class EventOptionViewModel : ObservableObject
{
    private readonly ModEvent _event;

    public EventOptionViewModel(EventEditorViewModel owner, ModEvent e, EventOption option,
        ScriptSectionViewModel effects, ScriptSectionViewModel trigger, ScriptSectionViewModel ai)
    {
        Owner = owner;
        _event = e;
        Option = option;
        Effects = effects;
        Trigger = trigger;
        Ai = ai;
    }

    public EventEditorViewModel Owner { get; }
    public EventOption Option { get; }
    public ScriptSectionViewModel Effects { get; }
    public ScriptSectionViewModel Trigger { get; }
    public ScriptSectionViewModel Ai { get; }
    public IReadOnlyList<ScriptSectionViewModel> Sections => new[] { Effects, Trigger, Ai };

    public string Title => $"Option {_event.Options.IndexOf(Option) + 1}";
    public bool CanMoveUp => _event.Options.IndexOf(Option) > 0;

    public string MoreTitle => "Conditions and AI" + (Option.Body.Find("trigger") != null || Option.Body.Find("ai_chance") != null ? " (set)" : "");

    public string Name
    {
        get => Option.Name;
        set => Owner.SetOptionName(Option, value?.Trim() ?? "");
    }

    public void Refresh() => OnPropertyChanged(string.Empty);
}
