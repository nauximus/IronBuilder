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

// One row of the list: a category, or a decision under it. Kept by reference, refreshed after edits.
public sealed class DecisionRow : ObservableObject
{
    private readonly string _gameName;

    public DecisionRow(DecisionCategory category, Decision? decision, string gameName)
    {
        Category = category;
        Decision = decision;
        _gameName = gameName;
    }

    public DecisionCategory Category { get; }
    public Decision? Decision { get; }
    public ScriptItem Item => Decision is null ? Category : Decision;
    public bool IsCategory => Decision is null;
    public Avalonia.Thickness Indent => new(IsCategory ? 0 : 14, 0, 0, 0);

    public string Title => Item.Name.Length > 0 ? Item.Name : _gameName.Length > 0 ? _gameName : Item.Id;
    public string Subtitle => Decision is { } d ? d.Id + (d.IsMission ? " - mission" : "")
        : Category.IsGame ? $"{Category.Id} - the game's" : Category.Id;

    public void Refresh() => OnPropertyChanged(string.Empty);
}

// Country > Decisions: the project's decision categories and the decisions in them.
public sealed partial class DecisionsViewModel : ViewModelBase
{
    private readonly ModProject _project;
    private readonly CountrySelection _selection;

    public DecisionsViewModel(ModProject project, CountrySelection selection)
    {
        _project = project;
        _selection = selection;
        Sync();
        project.History.Changed += Sync;
    }

    public ObservableCollection<DecisionRow> Rows { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasItem), nameof(HasNoItem))]
    [NotifyCanExecuteChangedFor(nameof(AddDecisionCommand), nameof(AddMissionCommand), nameof(DuplicateCommand), nameof(DeleteCommand))]
    private DecisionRow? _selectedRow;

    public bool HasItem => SelectedRow != null;
    public bool HasNoItem => !HasItem;

    [ObservableProperty]
    private ScriptItemViewModel? _editor;

    // the open tab, kept while moving between decisions
    [ObservableProperty]
    private int _categoryTab;

    [ObservableProperty]
    private int _decisionTab;

    [ObservableProperty]
    private string _newName = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => Error != null;

    public string CountText => _project.DecisionCategories.Sum(c => c.Decisions.Count) is var n && n == 1 ? "1 decision" : $"{n} decisions";

    private string GameName(string id) =>
        string.IsNullOrWhiteSpace(_project.GameInstallFolder) ? "" : GameLocalisation.English(_project.GameInstallFolder).GetValueOrDefault(id, "");

    // ---------------- Adding and removing ----------------

    private string? TakeName()
    {
        var name = NewName.Trim();
        Error = name.Length == 0 ? "Type a name first." : null;
        return name.Length == 0 ? null : name;
    }

    private string FreeId(string id)
    {
        var game = GameScriptLists.For(_project.GameInstallFolder);
        bool Taken(string x) => game.Decisions.ContainsKey(x) || game.DecisionCategories.Contains(x)
            || _project.DecisionCategories.Any(c => c.Id == x || c.Decisions.Any(d => d.Id == x));
        if (!Taken(id))
            return id;
        int n = 2;
        while (Taken($"{id}_{n}"))
            n++;
        return $"{id}_{n}";
    }

    private void AddCategory(DecisionCategory category)
    {
        _project.History.Execute(new ListContentsCommand<DecisionCategory>($"Add decision category {category.Id}",
            _project.DecisionCategories, _project.DecisionCategories.Append(category)));
        Select(category.Id, null);
    }

    [RelayCommand]
    private void AddCategory()
    {
        if (TakeName() is not { } name)
            return;
        var tag = _selection.Selected?.Tag ?? "";
        var category = new DecisionCategory { Id = FreeId(NationalSpirit.SuggestId(tag, name) + "_category"), Name = name };
        if (tag.Length > 0)
            category.Body.AddBlock("allowed").Add("original_tag", tag);
        NewName = "";
        AddCategory(category);
    }

    // the box listing the game's categories: picking one adds it and empties the box again
    public string? GameCategory
    {
        get => "";
        set
        {
            var id = (value ?? "").Trim();
            if (id.Length > 0)
            {
                Error = null;
                if (_project.DecisionCategories.Any(c => c.Id == id))
                    Select(id, null);
                else if (!GameCategories.Any(o => o.Key == id))
                    Error = $"The game has no decision category {id}.";
                else
                    AddCategory(new DecisionCategory { Id = id, IsGame = true });
            }
            OnPropertyChanged();
        }
    }

    private IReadOnlyList<SuggestOption>? _gameCategories;
    public IReadOnlyList<SuggestOption> GameCategories => _gameCategories ??= GameScriptLists.For(_project.GameInstallFolder)
        .DecisionCategories.Select(c => new SuggestOption(c, GameName(c))).ToList();

    [RelayCommand(CanExecute = nameof(HasItem))]
    private void AddDecision() => AddDecision(mission: false);

    [RelayCommand(CanExecute = nameof(HasItem))]
    private void AddMission() => AddDecision(mission: true);

    private void AddDecision(bool mission)
    {
        if (SelectedRow?.Category is not { } category || TakeName() is not { } name)
            return;
        var decision = new Decision { Id = FreeId(NationalSpirit.SuggestId(_selection.Selected?.Tag ?? "", name)), Name = name };
        decision.Body.Add("icon", "generic_political_discourse");
        if (mission)
            decision.Body.Add("days_mission_timeout", "90");
        else
            decision.Body.Add("cost", "50");
        NewName = "";
        InsertDecision(category, decision, mission ? "mission" : "decision");
    }

    private void InsertDecision(DecisionCategory category, Decision decision, string kind)
    {
        _project.History.Execute(new ListContentsCommand<Decision>($"Add {kind} {decision.Id}", category.Decisions, category.Decisions.Append(decision)));
        Select(category.Id, decision.Id);
    }

    [RelayCommand(CanExecute = nameof(CanDuplicate))]
    private void Duplicate()
    {
        if (SelectedRow is not { Decision: { } source } row)
            return;
        var copy = source.Copy();
        copy.Id = FreeId(source.Id);
        InsertDecision(row.Category, copy, "decision");
    }

    private bool CanDuplicate => SelectedRow?.Decision != null;

    [RelayCommand(CanExecute = nameof(HasItem))]
    private void Delete()
    {
        if (SelectedRow is not { } row)
            return;
        Error = null;
        if (row.Decision is { } decision)
            _project.History.Execute(new ListContentsCommand<Decision>($"Delete {decision.Id}", row.Category.Decisions,
                row.Category.Decisions.Where(d => d != decision)));
        else
            _project.History.Execute(new ListContentsCommand<DecisionCategory>($"Delete decision category {row.Category.Id}",
                _project.DecisionCategories, _project.DecisionCategories.Where(c => c != row.Category)));
    }

    // used by Review validation too
    public void Select(string? categoryId, string? decisionId)
    {
        var row = Rows.FirstOrDefault(r => r.Category.Id == categoryId && r.Decision?.Id == decisionId)
            ?? Rows.FirstOrDefault(r => r.Category.Id == categoryId);
        if (row != null)
            SelectedRow = row;
    }

    // ---------------- Internals ----------------

    partial void OnSelectedRowChanged(DecisionRow? value)
    {
        if (value != null && Editor?.Item == value.Item)
            return;
        Editor?.Dispose();
        Editor = value is null ? null
            : value.Decision is { } decision ? new DecisionEditorViewModel(_project, decision)
            : new CategoryEditorViewModel(_project, value.Category, GameName(value.Category.Id));
        DuplicateCommand.NotifyCanExecuteChanged();
    }

    private void Sync()
    {
        var wanted = _project.DecisionCategories
            .SelectMany(c => c.Decisions.Select(d => (c, d: (Decision?)d)).Prepend((c, d: (Decision?)null)))
            .ToList();
        var old = Rows.ToList();
        var index = SelectedRow is { } s ? Rows.IndexOf(s) : 0;
        var selectedItem = SelectedRow?.Item;

        var rows = wanted.Select(w => old.FirstOrDefault(r => r.Category == w.c && r.Decision == w.d)
            ?? new DecisionRow(w.c, w.d, w.d is null && w.c.IsGame ? GameName(w.c.Id) : "")).ToList();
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
}

public sealed class CategoryEditorViewModel : ScriptItemViewModel
{
    private readonly DecisionCategory _c;
    private readonly string _gameName;

    public CategoryEditorViewModel(ModProject project, DecisionCategory category, string gameName)
        : base(project, category, s => s.StartsWith("GFX_decision_category_", StringComparison.Ordinal))
    {
        _c = category;
        _gameName = gameName;
        BannerOptions = GameSprites.All(project.GameInstallFolder).Keys
            .Where(s => s.StartsWith("GFX_decision_cat_", StringComparison.Ordinal))
            .OrderBy(s => s, StringComparer.Ordinal).Select(s => new SuggestOption(s, "")).ToList();
        Allowed = Section("allowed", ScriptRowCatalog.Triggers, "Allowed", "Which countries can ever have it, e.g. original country. Checked once, when the game starts.");
        Visible = Section("visible", ScriptRowCatalog.Triggers, "Visible when", "The category is hidden unless all of these hold.");
    }

    protected override IReadOnlyList<string> SpritePrefixes { get; } = new[] { "", "GFX_decision_category_" };

    public bool IsGame => _c.IsGame;
    public bool IsOwn => !_c.IsGame;
    public string GameNote => $"{(_gameName.Length > 0 ? _gameName : _c.Id)} is one of the game's categories. Decisions added here join the game's own; the category itself stays as it is.";

    public ScriptSectionViewModel Allowed { get; }
    public ScriptSectionViewModel Visible { get; }

    public IReadOnlyList<SuggestOption> BannerOptions { get; }

    public override string Id
    {
        get => _c.Id;
        set
        {
            var id = value?.Trim() ?? "";
            Rename(id, DecisionEditorViewModel.IdProblem(Project, _c, id), ScriptFieldKind.DecisionCategory);
        }
    }

    public string? Banner { get => Get("picture"); set => Set("picture", value); }
    public string? Priority { get => Get("priority"); set => Set("priority", value); }
    public bool ShowWhenEmpty { get => GetFlag("visible_when_empty"); set => SetFlag("visible_when_empty", value); }

    public override string Preview => _c.IsGame ? "" : DecisionExporter.Preview(_c);
}

public sealed class DecisionEditorViewModel : ScriptItemViewModel
{
    private readonly Decision _d;

    public DecisionEditorViewModel(ModProject project, Decision decision)
        : base(project, decision, s => s.StartsWith("GFX_decision_", StringComparison.Ordinal) && !s.StartsWith("GFX_decision_cat", StringComparison.Ordinal))
    {
        _d = decision;
        var triggers = ScriptRowCatalog.Triggers;
        var effects = ScriptRowCatalog.Effects;
        Allowed = Section("allowed", triggers, "Allowed", "Which countries can ever have it. Checked once, when the game starts.");
        Visible = Section("visible", triggers, "Visible when", "Hidden from the list unless all of these hold.");
        Available = Section("available", triggers, "Available when", "All of these must hold to take it. A mission succeeds when they all hold.");
        Activation = Section("activation", triggers, "Mission starts when", "The mission starts by itself when all of these hold.");
        Cancel = Section("cancel_trigger", triggers, "Cancelled when", "Ends early, without its effects, when all of these hold.");
        Complete = Section("complete_effect", effects, "When taken", "What happens when it is taken, or the mission succeeds.");
        Remove = Section("remove_effect", effects, "When it ends", "What happens after it has lasted its days.");
        Timeout = Section("timeout_effect", effects, "When time runs out", "What happens when the mission fails.");
        CancelEffect = Section("cancel_effect", effects, "When cancelled");
        Modifier = Section("modifier", ScriptRowCatalog.Modifiers, "Modifiers", "Apply while it lasts.");
        Ai = Section("ai_will_do", ScriptRowCatalog.AiWeight, "AI weight", "How likely the AI is to take it.");
        Categories = new ObservableCollection<string>(project.DecisionCategories.Select(c => c.Id));
    }

    protected override IReadOnlyList<string> SpritePrefixes { get; } = new[] { "", "GFX_decision_" };

    public ScriptSectionViewModel Allowed { get; }
    public ScriptSectionViewModel Visible { get; }
    public ScriptSectionViewModel Available { get; }
    public ScriptSectionViewModel Activation { get; }
    public ScriptSectionViewModel Cancel { get; }
    public ScriptSectionViewModel Complete { get; }
    public ScriptSectionViewModel Remove { get; }
    public ScriptSectionViewModel Timeout { get; }
    public ScriptSectionViewModel CancelEffect { get; }
    public ScriptSectionViewModel Modifier { get; }
    public ScriptSectionViewModel Ai { get; }

    internal static string? IdProblem(ModProject project, ScriptItem item, string id)
    {
        var game = GameScriptLists.For(project.GameInstallFolder);
        return !GameLists.IsScriptId(id) ? "The id may only use letters, digits, underscores, dots and dashes."
            : project.DecisionCategories.SelectMany(c => c.Decisions.Prepend<ScriptItem>(c)).Any(i => i != item && i.Id == id) ? $"{id} is already used in the project."
            : game.Decisions.ContainsKey(id) || game.DecisionCategories.Contains(id) ? $"The game already uses {id}."
            : null;
    }

    public override string Id
    {
        get => _d.Id;
        set
        {
            var id = value?.Trim() ?? "";
            Rename(id, IdProblem(Project, _d, id), ScriptFieldKind.Decision);
        }
    }

    // ---------------- Category ----------------

    public ObservableCollection<string> Categories { get; }

    public string? Category
    {
        get => Project.DecisionCategories.FirstOrDefault(c => c.Decisions.Contains(_d))?.Id;
        set
        {
            if (value is null || value == Category
                || Project.DecisionCategories.FirstOrDefault(c => c.Decisions.Contains(_d)) is not { } from
                || Project.DecisionCategories.FirstOrDefault(c => c.Id == value) is not { } to)
                return;
            var description = $"Move {_d.Id} to {to.Id}";
            Project.History.Execute(new CompositeCommand(description, new IEditCommand[]
            {
                new ListContentsCommand<Decision>(description, from.Decisions, from.Decisions.Where(d => d != _d)),
                new ListContentsCommand<Decision>(description, to.Decisions, to.Decisions.Append(_d)),
            }));
        }
    }

    protected override void Refresh()
    {
        var wanted = Project.DecisionCategories.Select(c => c.Id).ToList();
        if (Categories.SequenceEqual(wanted))
            return;
        Categories.Clear();
        foreach (var id in wanted)
            Categories.Add(id);
    }

    // ---------------- Numbers and switches ----------------

    public bool IsMission => _d.IsMission;
    public bool IsDecision => !_d.IsMission;
    public string KindHint => IsMission ? "A mission: it succeeds when its conditions hold in time." : "Give it a time limit to make it a mission.";

    public string? Cost { get => Get("cost"); set => Set("cost", value); }
    public string? DaysRemove { get => Get("days_remove"); set => Set("days_remove", value); }
    public string? DaysReEnable { get => Get("days_re_enable"); set => Set("days_re_enable", value); }
    public string? TimeLimit { get => Get("days_mission_timeout"); set => Set("days_mission_timeout", value); }
    public string? Priority { get => Get("priority"); set => Set("priority", value); }
    public bool OnlyOnce { get => GetFlag("fire_only_once"); set => SetFlag("fire_only_once", value); }
    public bool IsGood { get => GetFlag("is_good"); set => SetFlag("is_good", value); }
    public bool ByHand { get => GetFlag("selectable_mission"); set => SetFlag("selectable_mission", value); }
    public bool CancelWhenHidden { get => GetFlag("cancel_if_not_visible"); set => SetFlag("cancel_if_not_visible", value); }

    public override string Preview => DecisionExporter.Preview(_d);
}
