using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.ViewModels;

// One row of the list: a faction, a goal, a rule group, or a rule under its group.
public sealed class FactionListRow : ObservableObject
{
    public FactionListRow(FactionPart part, ScriptItem item, FactionRuleGroup? group = null)
    {
        Part = part;
        Item = item;
        Group = group;
    }

    public FactionPart Part { get; }
    public ScriptItem Item { get; }
    public FactionRuleGroup? Group { get; }

    public Avalonia.Thickness Indent => new(Part == FactionPart.Rule ? 14 : 0, 0, 0, 0);

    public string Title => Item.Name.Length > 0 ? Item.Name : Item.Id;

    public string Subtitle => Item switch
    {
        Faction f => $"{f.Id} - " + (f.LeaderTag.Length == 0 ? "no leader" : f.LeaderTag + (f.Members.Count > 0 ? $" + {f.Members.Count}" : ""))
                     + (f.AtStart ? ", at the start" : ""),
        FactionGoal g => g.IsManifest ? $"{g.Id} - manifest" : $"{g.Id} - {ItemScript.GetField(g, "category").Replace('_', ' ')}",
        FactionRuleGroup g => $"{g.Id} - {g.Rules.Count} rules",
        _ => $"{Item.Id} - {ItemScript.GetField(Item, "type").Replace('_', ' ')}",
    };

    public void Refresh() => OnPropertyChanged(string.Empty);
}

// An id in one of a faction's lists, with what it is.
public sealed record FactionListEntry(string Id, string Info, string Note)
{
    public bool HasNote => Note.Length > 0;
}

// Politics > Factions: faction templates, the goals and manifests they work towards, and their rules.
public sealed partial class FactionsViewModel : ViewModelBase
{
    public static IReadOnlyList<string> ListNames { get; } = new[] { "Factions", "Goals and manifests", "Rules" };

    private readonly ModProject _project;
    private readonly CountrySelection _selection;

    public FactionsViewModel(ModProject project, CountrySelection selection)
    {
        _project = project;
        _selection = selection;
        Sync();
        project.History.Changed += Sync;
    }

    public ObservableCollection<FactionListRow> Rows { get; } = new();

    // which list is shown: factions, goals or rules
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFactionList), nameof(IsGoalList), nameof(IsRuleList), nameof(NamePrompt), nameof(EmptyText))]
    private int _list;

    partial void OnListChanged(int value)
    {
        Error = null;
        Sync();
    }

    public bool IsFactionList => List == 0;
    public bool IsGoalList => List == 1;
    public bool IsRuleList => List == 2;

    public string NamePrompt => List switch
    {
        0 => "Name, e.g. Pact of Steel",
        1 => "Name, e.g. Secure the straits",
        _ => "Name, e.g. Neighbours only",
    };

    public string EmptyText => List switch
    {
        0 => "A faction is a template the game makes alliances from. Its leader can start the game with it, and focuses, decisions and events can make it later. Type a name on the left and add one.",
        1 => "Goals are what a faction works towards; a manifest is its main goal, with progress instead of a completion. Type a name on the left and add one.",
        _ => "Rules say who may join, declare war or lead. The faction leader picks one rule of each group. Add a group, then rules in it.",
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasItem), nameof(HasNoItem))]
    [NotifyCanExecuteChangedFor(nameof(DuplicateCommand), nameof(DeleteCommand), nameof(AddRuleCommand))]
    private FactionListRow? _selectedRow;

    public bool HasItem => SelectedRow != null;
    public bool HasNoItem => !HasItem;

    [ObservableProperty]
    private ScriptItemViewModel? _editor;

    // the open tab, kept while moving between items
    [ObservableProperty]
    private int _factionTab;

    [ObservableProperty]
    private int _goalTab;

    [ObservableProperty]
    private int _ruleTab;

    [ObservableProperty]
    private string _newName = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => Error != null;

    public string CountText => List switch
    {
        0 => Count(_project.Factions.Count, "faction"),
        1 => Count(_project.FactionGoals.Count(g => !g.IsManifest), "goal") + ", " + Count(_project.FactionGoals.Count(g => g.IsManifest), "manifest"),
        _ => Count(_project.FactionRuleGroups.Count, "rule group") + ", " + Count(ProjectFactions.Rules(_project).Count(), "rule"),
    };

    private static string Count(int n, string what) => n == 1 ? $"1 {what}" : $"{n} {what}s";

    // ---------------- Adding and removing ----------------

    private string? TakeName()
    {
        var name = NewName.Trim();
        Error = name.Length == 0 ? "Type a name first." : null;
        if (name.Length > 0)
            NewName = "";
        return name.Length == 0 ? null : name;
    }

    private void SelectItem(ScriptItem item)
    {
        if (Rows.FirstOrDefault(r => r.Item == item) is { } row)
            SelectedRow = row;
    }

    [RelayCommand]
    private void AddFaction()
    {
        if (TakeName() is not { } name)
            return;
        // the selected country leads it, when it leads no other faction from the start
        var tag = _selection.Selected?.Tag ?? "";
        var faction = ProjectFactions.Create(_project, tag, name);
        if (_project.Factions.Any(f => f.AtStart && f.LeaderTag == tag))
            faction.AtStart = false;
        _project.History.Execute(new ListContentsCommand<Faction>($"Add faction {faction.Id}", _project.Factions, _project.Factions.Append(faction)));
        SelectItem(faction);
    }

    [RelayCommand]
    private void AddGoal() => AddGoalOf(false);

    [RelayCommand]
    private void AddManifest() => AddGoalOf(true);

    private void AddGoalOf(bool manifest)
    {
        if (TakeName() is not { } name)
            return;
        var goal = ProjectFactions.CreateGoal(_project, name, manifest);
        _project.History.Execute(new ListContentsCommand<FactionGoal>($"Add faction goal {goal.Id}", _project.FactionGoals, _project.FactionGoals.Append(goal)));
        SelectItem(goal);
    }

    [RelayCommand]
    private void AddRuleGroup()
    {
        if (TakeName() is not { } name)
            return;
        var group = new FactionRuleGroup { Id = ProjectFactions.SuggestId(_project, FactionPart.RuleGroup, "", name), Name = name };
        _project.History.Execute(new ListContentsCommand<FactionRuleGroup>($"Add rule group {group.Id}", _project.FactionRuleGroups, _project.FactionRuleGroups.Append(group)));
        SelectItem(group);
    }

    private bool HasGroup => SelectedRow is { Part: FactionPart.RuleGroup or FactionPart.Rule };

    [RelayCommand(CanExecute = nameof(HasGroup))]
    private void AddRule()
    {
        if (SelectedRow is not { } row || (row.Group ?? row.Item as FactionRuleGroup) is not { } group || TakeName() is not { } name)
            return;
        // a rule of the same type as the one selected
        var type = row.Item is FactionRule selected && ItemScript.GetField(selected, "type") is { Length: > 0 } t ? t
            : group.Rules.Select(r => ItemScript.GetField(r, "type")).FirstOrDefault(x => x.Length > 0) ?? "joining_rules";
        var rule = ProjectFactions.CreateRule(_project, name, type);
        _project.History.Execute(new ListContentsCommand<FactionRule>($"Add faction rule {rule.Id}", group.Rules, group.Rules.Append(rule)));
        SelectItem(rule);
    }

    [RelayCommand(CanExecute = nameof(HasItem))]
    private void Duplicate()
    {
        if (SelectedRow is not { } row)
            return;
        Error = null;
        switch (row.Item)
        {
            case Faction faction:
                var copy = ProjectFactions.Duplicate(_project, faction);
                _project.History.Execute(new ListContentsCommand<Faction>($"Add faction {copy.Id}", _project.Factions, _project.Factions.Append(copy)));
                SelectItem(copy);
                break;
            case FactionGoal goal:
                var goalCopy = goal.Copy();
                goalCopy.Id = ProjectFactions.FreeId(_project, FactionPart.Goal, goal.Id + "_copy");
                goalCopy.Body = WithoutKeys(goalCopy, "name", "description");
                _project.History.Execute(new ListContentsCommand<FactionGoal>($"Add faction goal {goalCopy.Id}", _project.FactionGoals, _project.FactionGoals.Append(goalCopy)));
                SelectItem(goalCopy);
                break;
            case FactionRuleGroup group:
                var groupCopy = group.Copy();
                groupCopy.Id = ProjectFactions.FreeId(_project, FactionPart.RuleGroup, group.Id + "_copy");
                var taken = new HashSet<string>();
                foreach (var r in groupCopy.Rules)
                    taken.Add(r.Id = ProjectFactions.FreeId(_project, FactionPart.Rule, r.Id + "_copy", taken));
                if (ItemScript.GetField(groupCopy, "default_rule") is { Length: > 0 } fallback && group.Rules.FindIndex(r => r.Id == fallback) is var at and >= 0)
                    ItemScript.SetField(groupCopy, "default_rule", groupCopy.Rules[at].Id, "").Do();
                _project.History.Execute(new ListContentsCommand<FactionRuleGroup>($"Add rule group {groupCopy.Id}", _project.FactionRuleGroups, _project.FactionRuleGroups.Append(groupCopy)));
                SelectItem(groupCopy);
                break;
            case FactionRule rule when row.Group is { } owner:
                var ruleCopy = rule.Copy();
                ruleCopy.Id = ProjectFactions.FreeId(_project, FactionPart.Rule, rule.Id + "_copy");
                var rules = owner.Rules.ToList();
                rules.Insert(rules.IndexOf(rule) + 1, ruleCopy);
                _project.History.Execute(new ListContentsCommand<FactionRule>($"Add faction rule {ruleCopy.Id}", owner.Rules, rules));
                SelectItem(ruleCopy);
                break;
        }
    }

    private static Core.Script.PdxBlock WithoutKeys(ScriptItem item, params string[] keys)
    {
        var body = new Core.Script.PdxBlock();
        body.Entries.AddRange(item.Body.Entries.Where(e => !(keys.Contains(e.Key) && e.Value is Core.Script.PdxScalar)));
        body.DanglingComments.AddRange(item.Body.DanglingComments);
        return body;
    }

    [RelayCommand(CanExecute = nameof(HasItem))]
    private void Delete()
    {
        if (SelectedRow is not { } row)
            return;
        Error = null;
        IEditCommand command = row.Item switch
        {
            Faction f => new ListContentsCommand<Faction>($"Delete faction {f.Id}", _project.Factions, _project.Factions.Where(x => x != f)),
            FactionGoal g => new ListContentsCommand<FactionGoal>($"Delete faction goal {g.Id}", _project.FactionGoals, _project.FactionGoals.Where(x => x != g)),
            FactionRuleGroup g => new ListContentsCommand<FactionRuleGroup>($"Delete rule group {g.Id}", _project.FactionRuleGroups, _project.FactionRuleGroups.Where(x => x != g)),
            FactionRule r => new ListContentsCommand<FactionRule>($"Delete faction rule {r.Id}", row.Group!.Rules, row.Group.Rules.Where(x => x != r)),
            _ => throw new InvalidOperationException(),
        };
        _project.History.Execute(command);
    }

    // used by Review validation too
    public void Select(FactionPart part, string id)
    {
        List = part switch { FactionPart.Faction => 0, FactionPart.Goal => 1, _ => 2 };
        if (Rows.FirstOrDefault(r => r.Part == part && r.Item.Id == id) is { } row)
            SelectedRow = row;
    }

    // ---------------- Internals ----------------

    partial void OnSelectedRowChanged(FactionListRow? value)
    {
        if (value != null && Editor?.Item == value.Item)
            return;
        Editor?.Dispose();
        Editor = value?.Item switch
        {
            Faction f => new FactionEditorViewModel(_project, f),
            FactionGoal g => new FactionGoalEditorViewModel(_project, g),
            FactionRuleGroup g => new FactionRuleGroupEditorViewModel(_project, g),
            FactionRule r => new FactionRuleEditorViewModel(_project, r),
            _ => null,
        };
    }

    private IEnumerable<FactionListRow> Wanted(Dictionary<ScriptItem, FactionListRow> old)
    {
        FactionListRow Row(FactionPart part, ScriptItem item, FactionRuleGroup? group = null) =>
            old.TryGetValue(item, out var r) && r.Group == group ? r : new FactionListRow(part, item, group);

        return List switch
        {
            0 => _project.Factions.Select(f => Row(FactionPart.Faction, f)),
            // manifests first, then goals by term
            1 => _project.FactionGoals.OrderBy(g => g.IsManifest ? -1 : Array.IndexOf(FactionGoal.Categories.ToArray(), ItemScript.GetField(g, "category")))
                .Select(g => Row(FactionPart.Goal, g)),
            _ => _project.FactionRuleGroups.SelectMany(g => g.Rules.Select(r => Row(FactionPart.Rule, r, g)).Prepend(Row(FactionPart.RuleGroup, g))),
        };
    }

    private void Sync()
    {
        var old = Rows.ToDictionary(r => r.Item);
        var rows = Wanted(old).ToList();
        var index = SelectedRow is { } s ? Rows.IndexOf(s) : 0;
        var selectedItem = SelectedRow?.Item;

        if (!rows.SequenceEqual(Rows))
        {
            for (int i = Rows.Count - 1; i >= 0; i--)
                if (!rows.Contains(Rows[i]))
                    Rows.RemoveAt(i);
            for (int i = 0; i < rows.Count; i++)
            {
                var at = Rows.IndexOf(rows[i]);
                if (at < 0)
                    Rows.Insert(i, rows[i]);
                else if (at != i)
                    Rows.Move(at, i);
            }
            SelectedRow = Rows.FirstOrDefault(r => r.Item == selectedItem)
                ?? (Rows.Count == 0 ? null : Rows[Math.Clamp(index, 0, Rows.Count - 1)]);
        }

        foreach (var row in Rows)
            row.Refresh();
        OnPropertyChanged(nameof(CountText));
    }

    internal static string? IdProblem(ModProject project, FactionPart part, ScriptItem item, string id) =>
        id == item.Id ? null
        : !GameLists.IsScriptId(id) ? "The id may only use letters, digits, underscores, dots and dashes."
        : ProjectFactions.IsTaken(project, part, id, item) ? $"{id} is already used, in the project or the game." : null;
}

// A faction template, and how the game starts with it.
public sealed partial class FactionEditorViewModel : ScriptItemViewModel
{
    private readonly Faction _f;

    public FactionEditorViewModel(ModProject project, Faction faction)
        : base(project, faction, GameFactions.IsLogo)
    {
        _f = faction;
        Visible = Section("visible", ScriptRowCatalog.Triggers, "Shown when", "Whether a country making a faction is offered this template. Left empty, it is only made from script.");
        Available = Section("available", ScriptRowCatalog.Triggers, "Can be chosen when", "Whether the template can be picked when it is offered.");
        Refresh();
    }

    protected override IReadOnlyList<string> SpritePrefixes { get; } = new[] { "" };

    // the game's logos are two frames side by side
    protected override int PictureFrames => 2;

    public ScriptSectionViewModel Visible { get; }
    public ScriptSectionViewModel Available { get; }

    public override string Id
    {
        get => _f.Id;
        set
        {
            var id = value?.Trim() ?? "";
            Rename(id, FactionsViewModel.IdProblem(Project, FactionPart.Faction, _f, id), ScriptFieldKind.FactionTemplate);
        }
    }

    public IReadOnlyList<SuggestOption> Countries => Options.For(ScriptFieldKind.Country);

    private string? Tag(string? value, out string? problem)
    {
        problem = null;
        if (value is null)
            return null;
        var tag = value.Trim().ToUpperInvariant();
        if (tag.Length > 0 && Project.FindCountry(tag) is null && CountryTagRules.Validate(tag) is { } bad)
        {
            problem = bad;
            return null;
        }
        return tag;
    }

    public string? Leader
    {
        get => _f.LeaderTag;
        set
        {
            if (Tag(value, out var problem) is not { } tag)
            {
                if (problem != null)
                    Refuse(problem);
                return;
            }
            if (tag == _f.LeaderTag)
                return;
            var description = $"Set leader of {_f.Id}";
            Error = null;
            // a member that becomes the leader leaves the member list
            Project.History.Execute(new CompositeCommand(description, new IEditCommand[]
            {
                new PropertyChangeCommand<string>(description, () => _f.LeaderTag, x => _f.LeaderTag = x, tag),
                new ListContentsCommand<string>(description, _f.Members, _f.Members.Where(m => m != tag).ToList()),
            }));
        }
    }

    public bool AtStart
    {
        get => _f.AtStart;
        set => Apply($"Set whether {_f.Id} is there from the start", () => _f.AtStart, x => _f.AtStart = x, value);
    }

    public bool LeaderMayJoin
    {
        get => GetFlag("can_leader_join_other_factions");
        set => SetFlag("can_leader_join_other_factions", value);
    }

    // what the game does with the faction at the start, said plainly
    public string LeaderNote { get; private set; } = "";
    public bool HasLeaderNote => LeaderNote.Length > 0;

    // ---------------- Members ----------------

    public ObservableCollection<FactionListEntry> Members { get; } = new();

    [ObservableProperty]
    private string _newMember = "";

    [RelayCommand]
    private void AddMember()
    {
        if (Tag(NewMember, out var problem) is not { Length: > 0 } tag)
        {
            Refuse(problem ?? "Choose a country first.");
            return;
        }
        if (tag == _f.LeaderTag || _f.Members.Contains(tag))
        {
            Refuse($"{tag} is already in {_f.Id}.");
            return;
        }
        NewMember = "";
        Error = null;
        Project.History.Execute(ProjectFactions.SetList(_f, _f.Members, _f.Members.Append(tag), "members"));
    }

    [RelayCommand]
    private void RemoveMember(FactionListEntry entry) =>
        Project.History.Execute(ProjectFactions.SetList(_f, _f.Members, _f.Members.Where(m => m != entry.Id), "members"));

    [RelayCommand]
    private void MemberUp(FactionListEntry entry) => Move(_f.Members, entry.Id, -1, "members");

    [RelayCommand]
    private void MakeLeader(FactionListEntry entry) => Leader = entry.Id;

    private void Move(List<string> list, string id, int by, string what)
    {
        var at = list.IndexOf(id);
        if (at < 0 || at + by < 0 || at + by >= list.Count)
            return;
        var moved = list.ToList();
        (moved[at], moved[at + by]) = (moved[at + by], moved[at]);
        Project.History.Execute(ProjectFactions.SetList(_f, list, moved, what));
    }

    // ---------------- Manifest, goals and rules ----------------

    public IReadOnlyList<SuggestOption> Manifests => Options.For(ScriptFieldKind.FactionGoal).Where(o => o.Info.Contains("manifest", StringComparison.Ordinal)).ToList();
    public IReadOnlyList<SuggestOption> GoalOptions => Options.For(ScriptFieldKind.FactionGoal).Where(o => !o.Info.Contains("manifest", StringComparison.Ordinal)).ToList();
    public IReadOnlyList<SuggestOption> RuleOptions => Options.For(ScriptFieldKind.FactionRule);

    public string? Manifest { get => Get("manifest"); set => Set("manifest", value); }

    public ObservableCollection<FactionListEntry> Goals { get; } = new();
    public ObservableCollection<FactionListEntry> Rules { get; } = new();

    [ObservableProperty]
    private string _newGoal = "";

    [ObservableProperty]
    private string _newRule = "";

    [RelayCommand]
    private void AddGoal()
    {
        var id = NewGoal.Trim();
        if (AddTo(_f.Goals, id, "goals"))
            NewGoal = "";
    }

    [RelayCommand]
    private void AddRule()
    {
        var id = NewRule.Trim();
        if (AddTo(_f.Rules, id, "rules"))
            NewRule = "";
    }

    private bool AddTo(List<string> list, string id, string what)
    {
        if (!GameLists.IsScriptId(id))
        {
            Refuse(id.Length == 0 ? "Choose one from the list first." : $"'{id}' is not an id.");
            return false;
        }
        if (list.Contains(id))
        {
            Refuse($"{_f.Id} already has {id}.");
            return false;
        }
        Error = null;
        Project.History.Execute(ProjectFactions.SetList(_f, list, list.Append(id), what));
        return true;
    }

    [RelayCommand]
    private void RemoveGoal(FactionListEntry entry) =>
        Project.History.Execute(ProjectFactions.SetList(_f, _f.Goals, _f.Goals.Where(g => g != entry.Id), "goals"));

    [RelayCommand]
    private void RemoveRule(FactionListEntry entry) =>
        Project.History.Execute(ProjectFactions.SetList(_f, _f.Rules, _f.Rules.Where(r => r != entry.Id), "rules"));

    public override string Preview => FactionExporter.Preview(_f);

    protected override void Refresh()
    {
        var game = GameFactions.For(Project.GameInstallFolder);
        var index = Core.Map.BaseGameIndex.For(Project);
        string NameOf(string tag) => Project.FindCountry(tag)?.Name ?? index.CountryNames.GetValueOrDefault(tag, "");

        string Note(string tag)
        {
            if (Project.FindCountry(tag) is null && index.Tags.Count > 0 && !index.Tags.Contains(tag))
                return "neither the project's nor the game's";
            if (!_f.AtStart)
                return "";
            if (Project.Factions.FirstOrDefault(o => o != _f && o.AtStart && o.Countries.Contains(tag)) is { } other)
                return $"also starts in {other.Id}";
            if (game.StartingOf(tag) is { } inGame && CountryExporter.IsExistingTag(Project, inGame.Leader) && inGame.Leader != _f.LeaderTag)
                return $"starts in the game's {inGame.Template}";
            var overlord = Project.Countries.FirstOrDefault(c => c.Subjects.Any(s => s.TargetTag == tag));
            if (overlord != null && !_f.Countries.Contains(overlord.Tag))
                return $"subject of {overlord.Tag}, who is not a member";
            return "";
        }

        var members = _f.Members.Select(m => new FactionListEntry(m, NameOf(m), Note(m))).ToList();
        if (!members.SequenceEqual(Members))
        {
            Members.Clear();
            foreach (var m in members)
                Members.Add(m);
        }

        string GoalInfo(string id) => Project.FactionGoals.FirstOrDefault(g => g.Id == id) is { } own ? $"{own.Name} - this project"
            : game.Goals.TryGetValue(id, out var g) ? $"{g.Name} - {g.Category.Replace('_', ' ')}" : "";
        string RuleInfo(string id) => ProjectFactions.Rules(Project).FirstOrDefault(r => r.Id == id) is { } own ? $"{own.Name} - this project"
            : game.Rules.TryGetValue(id, out var r) ? $"{r.Name} - {r.Type.Replace('_', ' ')}" : "";
        Fill(Goals, _f.Goals.Select(id => new FactionListEntry(id, GoalInfo(id), GoalInfo(id).Length == 0 && game.Goals.Count > 0 ? "not found" : "")));
        Fill(Rules, _f.Rules.Select(id => new FactionListEntry(id, RuleInfo(id), RuleInfo(id).Length == 0 && game.Rules.Count > 0 ? "not found" : "")));

        var leader = _f.LeaderTag;
        LeaderNote = leader.Length == 0 ? (_f.AtStart ? "Choose a leader, or nothing makes the faction at the start." : "")
            : Note(leader) is { Length: > 0 } note && !note.StartsWith("also", StringComparison.Ordinal) ? $"{leader}: {note}."
            : _f.AtStart && CountryExporter.IsExistingTag(Project, leader)
                ? $"{leader} is a base-game country. Export doesn't replace its history file, so this faction is not made at the start; make it from a focus, decision or event instead."
            : _f.AtStart ? $"Export makes it in {leader}'s history, then adds the members in this order. Base-game members are fine there."
            : "Not made at the start: use Create a faction in a focus, decision or event.";
    }

    private static void Fill(ObservableCollection<FactionListEntry> shown, IEnumerable<FactionListEntry> wanted)
    {
        var list = wanted.ToList();
        if (list.SequenceEqual(shown))
            return;
        shown.Clear();
        foreach (var e in list)
            shown.Add(e);
    }
}

// A faction goal or manifest.
public sealed partial class FactionGoalEditorViewModel : ScriptItemViewModel
{
    private readonly FactionGoal _g;

    public FactionGoalEditorViewModel(ModProject project, FactionGoal goal)
        : base(project, goal, _ => false, otherTitle: "Other script",
            otherHint: "progress or ratio_progress (a manifest's fulfilment and its sections), and anything else, kept and exported as written.")
    {
        _g = goal;
        Visible = Section("visible", ScriptRowCatalog.Triggers, "Shown when", "Whether the goal is offered. ROOT is the faction leader, FROM the member looking.");
        Available = Section("available", ScriptRowCatalog.Triggers, "Can be chosen when");
        Completed = Section("completed", ScriptRowCatalog.Triggers, "Completed when", "Checked for the faction leader. Left empty, the goal is never completed.");
        Cancel = Section("cancel", ScriptRowCatalog.Triggers, "Cancelled when");
        CompleteEffect = Section("complete_effect", ScriptRowCatalog.Effects, "When completed", "Runs once for the faction leader.");
        CancelEffect = Section("cancel_effect", ScriptRowCatalog.Effects, "When cancelled");
        SelectEffect = Section("select_effect", ScriptRowCatalog.Effects, "When chosen", "Only when chosen after the game starts.");
        RemoveEffect = Section("remove_effect", ScriptRowCatalog.Effects, "When removed", "Only when removed after the game starts.");
        AiWillDo = Section("ai_will_do", ScriptRowCatalog.AiWeight, "AI weight", "How likely an AI leader is to pick it when a slot is free.");
        LoadGroupIcon();
    }

    protected override IReadOnlyList<string> SpritePrefixes { get; } = Array.Empty<string>();

    public ScriptSectionViewModel Visible { get; }
    public ScriptSectionViewModel Available { get; }
    public ScriptSectionViewModel Completed { get; }
    public ScriptSectionViewModel Cancel { get; }
    public ScriptSectionViewModel CompleteEffect { get; }
    public ScriptSectionViewModel CancelEffect { get; }
    public ScriptSectionViewModel SelectEffect { get; }
    public ScriptSectionViewModel RemoveEffect { get; }
    public ScriptSectionViewModel AiWillDo { get; }

    public override string Id
    {
        get => _g.Id;
        set
        {
            var id = value?.Trim() ?? "";
            Rename(id, FactionsViewModel.IdProblem(Project, FactionPart.Goal, _g, id), ScriptFieldKind.FactionGoal);
        }
    }

    public IReadOnlyList<string> Terms { get; } = FactionGoal.Categories.Prepend("").ToList();

    public string? Term { get => Get("category"); set => Set("category", value); }

    public bool IsManifest { get => GetFlag("is_manifest"); set => SetFlag("is_manifest", value); }

    public bool AutoComplete { get => GetFlag("auto_complete"); set => SetFlag("auto_complete", value); }

    public IReadOnlyList<SuggestOption> Groups => GameFactions.For(Project.GameInstallFolder).GoalGroups
        .Select(g => new SuggestOption(g, GameLocalisation.English(Project.GameInstallFolder ?? "").GetValueOrDefault(g + "_FACTION_GOAL_FILTER", ""))).ToList();

    public string? Group { get => Get("group"); set => Set("group", value); }

    [ObservableProperty]
    private Bitmap? _groupIcon;

    private string? _loadedGroup;

    private void LoadGroupIcon()
    {
        var group = Get("group");
        if (group == _loadedGroup)
            return;
        _loadedGroup = group;
        var file = group.Length == 0 ? null : GameSprites.FileOf(Project.GameInstallFolder, "GFX_" + group);
        GroupIcon = file is null ? null : SpiritEditorViewModel.ReadImage(file);
    }

    protected override void Refresh() => LoadGroupIcon();

    public override string Preview => FactionExporter.Preview(_g);
}

// A group of faction rules.
public sealed partial class FactionRuleGroupEditorViewModel : ScriptItemViewModel
{
    private readonly FactionRuleGroup _g;

    public FactionRuleGroupEditorViewModel(ModProject project, FactionRuleGroup group) : base(project, group, _ => false)
    {
        _g = group;
        Refresh();
    }

    protected override IReadOnlyList<string> SpritePrefixes { get; } = Array.Empty<string>();

    // nothing in script refers to a group, so only its id changes
    public override string Id
    {
        get => _g.Id;
        set
        {
            var id = value?.Trim() ?? "";
            if (id == _g.Id)
                return;
            if (FactionsViewModel.IdProblem(Project, FactionPart.RuleGroup, _g, id) is { } problem)
                Refuse(problem);
            else
                Apply($"Rename {_g.Id} to {id}", () => _g.Id, x => _g.Id = x, id);
        }
    }

    public ObservableCollection<string> RuleIds { get; } = new();

    public string? DefaultRule { get => Get("default_rule"); set => Set("default_rule", value); }

    protected override void Refresh()
    {
        var wanted = _g.Rules.Select(r => r.Id).Prepend("").ToList();
        if (RuleIds.SequenceEqual(wanted))
            return;
        RuleIds.Clear();
        foreach (var id in wanted)
            RuleIds.Add(id);
    }

    public override string Preview => FactionExporter.Preview(_g);
}

// A faction rule.
public sealed partial class FactionRuleEditorViewModel : ScriptItemViewModel
{
    private readonly FactionRule _r;

    public FactionRuleEditorViewModel(ModProject project, FactionRule rule)
        : base(project, rule, _ => false, otherHint: "peace_action_modifiers and anything else, kept and exported as written.")
    {
        _r = rule;
        Visible = Section("visible", ScriptRowCatalog.Triggers, "Shown when", "Checked for the faction leader.");
        Available = Section("available", ScriptRowCatalog.Triggers, "Can be chosen when", "Script can set it anyway.");
        CanRemove = Section("can_remove", ScriptRowCatalog.Triggers, "Can be removed when");
        Trigger = Section("trigger", ScriptRowCatalog.Triggers, "Rule", "What the rule checks. Who is checked depends on its type: the joining country for a joining rule, the country declaring war for a war declaration rule.");
        Modifier = Section("modifier", ScriptRowCatalog.Modifiers, "Modifiers", "Apply while the rule is set. 0.1 is +10% for percentage modifiers.");
        AiWillDo = Section("ai_will_do", ScriptRowCatalog.AiWeight, "AI weight", "0 or less: the AI never sets it.");
        Groups = new ObservableCollection<string>(project.FactionRuleGroups.Select(g => g.Id));
    }

    protected override IReadOnlyList<string> SpritePrefixes { get; } = Array.Empty<string>();

    public ScriptSectionViewModel Visible { get; }
    public ScriptSectionViewModel Available { get; }
    public ScriptSectionViewModel CanRemove { get; }
    public ScriptSectionViewModel Trigger { get; }
    public ScriptSectionViewModel Modifier { get; }
    public ScriptSectionViewModel AiWillDo { get; }

    public override string Id
    {
        get => _r.Id;
        set
        {
            var id = value?.Trim() ?? "";
            Rename(id, FactionsViewModel.IdProblem(Project, FactionPart.Rule, _r, id), ScriptFieldKind.FactionRule);
        }
    }

    public IReadOnlyList<SuggestOption> Types { get; } = FactionRule.Types.Select(t => new SuggestOption(t.Type, t.Meaning)).ToList();

    public string? Type { get => Get("type"); set => Set("type", value); }

    public ObservableCollection<string> Groups { get; }

    public string? Group
    {
        get => Project.FactionRuleGroups.FirstOrDefault(g => g.Rules.Contains(_r))?.Id;
        set
        {
            if (value is null || value == Group || Project.FactionRuleGroups.FirstOrDefault(g => g.Id == value) is not { } to
                || Project.FactionRuleGroups.FirstOrDefault(g => g.Rules.Contains(_r)) is not { } from)
                return;
            var description = $"Move {_r.Id} to {to.Id}";
            Error = null;
            Project.History.Execute(new CompositeCommand(description, new IEditCommand[]
            {
                new ListContentsCommand<FactionRule>(description, from.Rules, from.Rules.Where(r => r != _r)),
                new ListContentsCommand<FactionRule>(description, to.Rules, to.Rules.Append(_r)),
            }));
        }
    }

    protected override void Refresh()
    {
        var wanted = Project.FactionRuleGroups.Select(g => g.Id).ToList();
        if (Groups.SequenceEqual(wanted))
            return;
        Groups.Clear();
        foreach (var id in wanted)
            Groups.Add(id);
    }

    public override string Preview => FactionExporter.Preview(_r);
}
