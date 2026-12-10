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

// One row of the list: a law group, or a law under it. Kept by reference, refreshed after edits.
public sealed class LawRow : ObservableObject
{
    private readonly string _gameName;

    public LawRow(LawCategory category, Law? law, string gameName)
    {
        Category = category;
        Law = law;
        _gameName = gameName;
    }

    public LawCategory Category { get; }
    public Law? Law { get; }
    public ScriptItem Item => Law is null ? Category : Law;
    public Avalonia.Thickness Indent => new(Law is null ? 0 : 14, 0, 0, 0);

    public string Title => Item.Name.Length > 0 ? Item.Name : _gameName.Length > 0 ? _gameName : Item.Id;
    public string Subtitle => Law is { } law ? law.Id + (law.IsDefault ? " - default" : "")
        : Category.IsGame ? $"{Category.Id} - the game's" : Category.Id;

    public void Refresh() => OnPropertyChanged(string.Empty);
}

// Politics > Custom laws: the project's law groups, the game's it adds laws to, and their laws.
public sealed partial class LawsViewModel : ViewModelBase
{
    private readonly ModProject _project;

    public LawsViewModel(ModProject project)
    {
        _project = project;
        Sync();
        project.History.Changed += Sync;
    }

    public ObservableCollection<LawRow> Rows { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasItem), nameof(HasNoItem))]
    [NotifyCanExecuteChangedFor(nameof(AddLawCommand), nameof(DuplicateCommand), nameof(DeleteCommand), nameof(MoveUpCommand), nameof(MoveDownCommand))]
    private LawRow? _selectedRow;

    public bool HasItem => SelectedRow != null;
    public bool HasNoItem => !HasItem;

    [ObservableProperty]
    private ScriptItemViewModel? _editor;

    // the open tab, kept while moving between laws
    [ObservableProperty]
    private int _groupTab;

    [ObservableProperty]
    private int _lawTab;

    [ObservableProperty]
    private string _newName = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => Error != null;

    public string CountText
    {
        get
        {
            int laws = ProjectLaws.All(_project).Count(), groups = _project.LawCategories.Count(c => !c.IsGame);
            return $"{(laws == 1 ? "1 law" : $"{laws} laws")}, {(groups == 1 ? "1 group of its own" : $"{groups} groups of its own")}";
        }
    }

    private string GameName(string id) =>
        string.IsNullOrWhiteSpace(_project.GameInstallFolder) ? "" : GameLocalisation.English(_project.GameInstallFolder).GetValueOrDefault(id, "");

    // ---------------- Adding and removing ----------------

    private string? TakeName()
    {
        var name = NewName.Trim();
        Error = name.Length == 0 ? "Type a name first." : null;
        return name.Length == 0 ? null : name;
    }

    private static bool IsTaken(ModProject project, string id) =>
        GameSpirits.HasIdea(project.GameInstallFolder, id) || GameSpirits.IsIdeaCategory(project.GameInstallFolder, id)
        || id == LawExporter.RowId(project) || project.FindSpirit(id) != null
        || project.LawCategories.Any(c => c.Id == id || c.Laws.Any(l => l.Id == id));

    private string FreeId(string id, ICollection<string>? alsoTaken = null)
    {
        bool Taken(string x) => IsTaken(_project, x) || alsoTaken?.Contains(x) == true;
        if (!Taken(id))
            return id;
        int n = 2;
        while (Taken($"{id}_{n}"))
            n++;
        return $"{id}_{n}";
    }

    internal static string? IdProblem(ModProject project, ScriptItem item, string id) =>
        id == item.Id ? null
        : !GameLists.IsScriptId(id) ? "The id may only use letters, digits, underscores, dots and dashes."
        : GameSpirits.HasIdea(project.GameInstallFolder, id) || GameSpirits.IsIdeaCategory(project.GameInstallFolder, id) ? $"The game already uses {id}."
        : IsTaken(project, id) ? $"{id} is already used in the project." : null;

    private void SetGroups(string description, IEnumerable<LawCategory> groups) =>
        _project.History.Execute(new ListContentsCommand<LawCategory>(description, _project.LawCategories, groups));

    private static IEditCommand SetLaws(string description, LawCategory group, IEnumerable<Law> laws) =>
        new ListContentsCommand<Law>(description, group.Laws, laws);

    private void AddGroup(LawCategory group)
    {
        SetGroups($"Add law group {group.Id}", _project.LawCategories.Append(group));
        Select(group.Id, null);
    }

    [RelayCommand]
    private void AddGroup()
    {
        if (TakeName() is not { } name)
            return;
        var group = new LawCategory { Id = FreeId(NationalSpirit.SuggestId("", name)), Name = name };
        group.Body.Add("use_list_view", "yes");
        NewName = "";
        AddGroup(group);
    }

    // the box listing the game's groups: picking one adds it and empties the box again
    public string? GameGroup
    {
        get => "";
        set
        {
            var id = (value ?? "").Trim();
            if (id.Length > 0)
            {
                Error = null;
                if (_project.LawCategories.Any(c => c.Id == id))
                    Select(id, null);
                else if (!GameGroups.Any(o => o.Key == id))
                    Error = $"The game has no law group {id}.";
                else
                    AddGroup(new LawCategory { Id = id, IsGame = true });
            }
            OnPropertyChanged();
        }
    }

    private IReadOnlyList<SuggestOption>? _gameGroups;
    public IReadOnlyList<SuggestOption> GameGroups => _gameGroups ??= GameSpirits.LawCategories(_project.GameInstallFolder).Keys
        .Select(c => new SuggestOption(c, GameName(c))).ToList();

    [RelayCommand(CanExecute = nameof(HasItem))]
    private void AddLaw()
    {
        if (SelectedRow?.Category is not { } group || TakeName() is not { } name)
            return;
        var law = new Law { Id = FreeId(NationalSpirit.SuggestId("", name)), Name = name };
        law.Body.Add("cost", "150").Add("removal_cost", "-1").Add("cancel_if_invalid", "no");
        if (!group.IsGame && group.Laws.Count == 0)
            law.Body.Add("default", "yes");
        NewName = "";
        InsertLaw(group, law);
    }

    // after the selected law, or at the end
    private void InsertLaw(LawCategory group, Law law)
    {
        var laws = group.Laws.ToList();
        var at = SelectedRow?.Law is { } selected ? laws.IndexOf(selected) + 1 : 0;
        laws.Insert(at > 0 ? at : laws.Count, law);
        _project.History.Execute(SetLaws($"Add law {law.Id}", group, laws));
        Select(group.Id, law.Id);
    }

    // the box listing the game's laws: picking one adds a copy of it
    public string? GameLaw
    {
        get => "";
        set
        {
            var id = (value ?? "").Trim();
            if (id.Length > 0)
            {
                Error = null;
                var source = GameSpirits.LawCategories(_project.GameInstallFolder).Values.SelectMany(l => l).FirstOrDefault(l => l.Id == id);
                if (source is null)
                    Error = $"The game has no law {id}.";
                else if (SelectedRow?.Category is not { } group)
                    Error = "Pick or add a law group first.";
                else
                {
                    var law = new Law { Id = FreeId(id), Name = source.Name, Description = GameName(id + "_desc") };
                    if (source.Body.Find("picture") is null && source.Body.Find("name") is null)
                        law.Body.Add("picture", id);
                    law.Body.Entries.AddRange(source.Body.Entries.Where(e => e.Key != "default"));
                    if (!group.IsGame && group.Laws.Count == 0)
                        law.Body.Add("default", "yes");
                    InsertLaw(group, law);
                }
            }
            OnPropertyChanged();
        }
    }

    private IReadOnlyList<SuggestOption>? _gameLaws;
    public IReadOnlyList<SuggestOption> GameLaws => _gameLaws ??= GameSpirits.LawCategories(_project.GameInstallFolder).Values
        .SelectMany(l => l).Select(l => new SuggestOption(l.Id, l.Name)).ToList();

    [RelayCommand(CanExecute = nameof(CanDuplicate))]
    private void Duplicate()
    {
        if (SelectedRow is not { } row)
            return;
        Error = null;
        if (row.Law is { } source)
        {
            var copy = source.Copy();
            copy.Id = FreeId(source.Id);
            if (copy.IsDefault)
                copy.Body = WithoutDefault(copy);
            InsertLaw(row.Category, copy);
        }
        else
        {
            var copy = row.Category.Copy();
            var ids = new HashSet<string>();
            copy.Id = FreeId(copy.Id);
            ids.Add(copy.Id);
            foreach (var law in copy.Laws)
                ids.Add(law.Id = FreeId(law.Id, ids));
            AddGroup(copy);
        }
    }

    private static PdxBlock WithoutDefault(Law law)
    {
        var body = new PdxBlock();
        body.Entries.AddRange(law.Body.Entries.Where(e => e.Key != "default"));
        body.DanglingComments.AddRange(law.Body.DanglingComments);
        return body;
    }

    private bool CanDuplicate => SelectedRow is { } row && (row.Law != null || !row.Category.IsGame);

    [RelayCommand(CanExecute = nameof(HasItem))]
    private void Delete()
    {
        if (SelectedRow is not { } row)
            return;
        Error = null;
        if (row.Law is { } law)
            _project.History.Execute(SetLaws($"Delete law {law.Id}", row.Category, row.Category.Laws.Where(l => l != law)));
        else
            SetGroups($"Delete law group {row.Category.Id}", _project.LawCategories.Where(c => c != row.Category));
    }

    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private void MoveUp() => Move(-1);

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private void MoveDown() => Move(1);

    private bool CanMoveUp => CanMove(-1);
    private bool CanMoveDown => CanMove(1);

    private bool CanMove(int by)
    {
        if (SelectedRow is not { } row)
            return false;
        var (index, count) = row.Law is { } law ? (row.Category.Laws.IndexOf(law), row.Category.Laws.Count)
            : (_project.LawCategories.IndexOf(row.Category), _project.LawCategories.Count);
        return index >= 0 && index + by >= 0 && index + by < count;
    }

    private void Move(int by)
    {
        if (SelectedRow is not { } row || !CanMove(by))
            return;

        static List<T> Moved<T>(List<T> list, T item, int by)
        {
            var copy = list.ToList();
            var index = copy.IndexOf(item);
            copy.RemoveAt(index);
            copy.Insert(index + by, item);
            return copy;
        }

        if (row.Law is { } law)
            _project.History.Execute(SetLaws($"Move {law.Id}", row.Category, Moved(row.Category.Laws, law, by)));
        else
            SetGroups($"Move {row.Category.Id}", Moved(_project.LawCategories, row.Category, by));
        SelectedRow = row;
    }

    // used by Review validation too
    public void Select(string? groupId, string? lawId)
    {
        var row = Rows.FirstOrDefault(r => r.Category.Id == groupId && r.Law?.Id == lawId)
            ?? Rows.FirstOrDefault(r => r.Category.Id == groupId);
        if (row != null)
            SelectedRow = row;
    }

    // ---------------- Internals ----------------

    partial void OnSelectedRowChanged(LawRow? value)
    {
        if (value != null && Editor?.Item == value.Item)
            return;
        Editor?.Dispose();
        Editor = value is null ? null
            : value.Law is { } law ? new LawEditorViewModel(_project, law)
            : new LawGroupEditorViewModel(_project, value.Category, GameName(value.Category.Id));
    }

    private void Sync()
    {
        var wanted = _project.LawCategories.SelectMany(c => c.Laws.Select(l => (c, l: (Law?)l)).Prepend((c, l: (Law?)null))).ToList();
        var old = Rows.ToList();
        var index = SelectedRow is { } s ? Rows.IndexOf(s) : 0;
        var selectedItem = SelectedRow?.Item;

        var rows = wanted.Select(w => old.FirstOrDefault(r => r.Category == w.c && r.Law == w.l)
            ?? new LawRow(w.c, w.l, w.l is null && w.c.IsGame ? GameName(w.c.Id) : "")).ToList();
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
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
    }
}

public sealed class LawGroupEditorViewModel : ScriptItemViewModel
{
    private readonly LawCategory _c;
    private readonly string _gameName;

    public LawGroupEditorViewModel(ModProject project, LawCategory category, string gameName) : base(project, category, _ => false)
    {
        _c = category;
        _gameName = gameName;
    }

    protected override IReadOnlyList<string> SpritePrefixes { get; } = Array.Empty<string>();

    public bool IsGame => _c.IsGame;
    public bool IsOwn => !_c.IsGame;
    public string GameNote => $"{(_gameName.Length > 0 ? _gameName : _c.Id)} is one of the game's law groups. Laws added here join the game's own; the group itself stays as it is.";

    public override string Id
    {
        get => _c.Id;
        set
        {
            var id = value?.Trim() ?? "";
            if (LawsViewModel.IdProblem(Project, _c, id) is { } problem)
                Refuse(problem);
            else
                Apply($"Rename {_c.Id} to {id}", () => _c.Id, x => _c.Id = x, id);
        }
    }

    public bool OnePerRow { get => GetFlag("use_list_view"); set => SetFlag("use_list_view", value); }

    // ---------------- Where the game shows the project's own groups ----------------

    public bool InOwnRow
    {
        get => !Project.LawsInGovernmentRow;
        set => Apply("Set the row of the law groups", () => Project.LawsInGovernmentRow, x => Project.LawsInGovernmentRow = x, !value);
    }

    public bool InGovernmentRow
    {
        get => Project.LawsInGovernmentRow;
        set => InOwnRow = !value;
    }

    public string RowName
    {
        get => Project.LawRowName;
        set => Apply("Set the title of the law groups' row", () => Project.LawRowName, x => Project.LawRowName = x, value?.Trim() ?? "");
    }

    public override string Preview => LawExporter.Preview(_c);
}

public sealed class LawEditorViewModel : ScriptItemViewModel
{
    private const string Sprite = "GFX_idea_";
    private readonly Law _law;

    public LawEditorViewModel(ModProject project, Law law)
        : base(project, law, s => s.StartsWith(Sprite, StringComparison.Ordinal), Sprite)
    {
        _law = law;
        var triggers = ScriptRowCatalog.Triggers;
        var effects = ScriptRowCatalog.Effects;
        Modifier = Section("modifier", ScriptRowCatalog.Modifiers, "Modifiers", "Apply while the law is held. 0.1 is +10% for percentage modifiers.");
        Available = Section("available", triggers, "Available when", "All of these must hold to pick the law.");
        Allowed = Section("allowed", triggers, "Allowed", "Which countries can ever have it, e.g. original country. Checked once, when the game starts.");
        Visible = Section("visible", triggers, "Visible when", "Hidden from the list unless all of these hold.");
        AllowedToRemove = Section("allowed_to_remove", triggers, "Can be replaced when", "While it is held, no other law can be picked unless all of these hold.");
        OnAdd = Section("on_add", effects, "When picked", "What happens when a country takes the law.");
        OnRemove = Section("on_remove", effects, "When replaced", "What happens when a country leaves the law.");
        Ai = Section("ai_will_do", ScriptRowCatalog.AiWeight, "AI weight", "How likely the AI is to pick it.");
        Groups = new ObservableCollection<string>(project.LawCategories.Select(c => c.Id));
    }

    protected override IReadOnlyList<string> SpritePrefixes { get; } = new[] { Sprite };

    public ScriptSectionViewModel Modifier { get; }
    public ScriptSectionViewModel Available { get; }
    public ScriptSectionViewModel Allowed { get; }
    public ScriptSectionViewModel Visible { get; }
    public ScriptSectionViewModel AllowedToRemove { get; }
    public ScriptSectionViewModel OnAdd { get; }
    public ScriptSectionViewModel OnRemove { get; }
    public ScriptSectionViewModel Ai { get; }

    public override string Id
    {
        get => _law.Id;
        set
        {
            var id = value?.Trim() ?? "";
            Rename(id, LawsViewModel.IdProblem(Project, _law, id), ScriptFieldKind.Spirit);
        }
    }

    // ---------------- Group ----------------

    public ObservableCollection<string> Groups { get; }

    private LawCategory? Owner => Project.LawCategories.FirstOrDefault(c => c.Laws.Contains(_law));

    public string? Group
    {
        get => Owner?.Id;
        set
        {
            if (value is null || value == Group || Owner is not { } from
                || Project.LawCategories.FirstOrDefault(c => c.Id == value) is not { } to)
                return;
            var description = $"Move {_law.Id} to {to.Id}";
            Project.History.Execute(new CompositeCommand(description, new IEditCommand[]
            {
                new ListContentsCommand<Law>(description, from.Laws, from.Laws.Where(l => l != _law)),
                new ListContentsCommand<Law>(description, to.Laws, to.Laws.Append(_law)),
            }));
        }
    }

    protected override void Refresh()
    {
        var wanted = Project.LawCategories.Select(c => c.Id).ToList();
        if (Groups.SequenceEqual(wanted))
            return;
        Groups.Clear();
        foreach (var id in wanted)
            Groups.Add(id);
    }

    // ---------------- Numbers and switches ----------------

    public string? Cost { get => Get("cost"); set => Set("cost", value); }
    public string? RemovalCost { get => Get("removal_cost"); set => Set("removal_cost", value); }
    public string? Level { get => Get("level"); set => Set("level", value); }

    public bool KeepWhenInvalid
    {
        get => Get("cancel_if_invalid") == "no";
        set => Set("cancel_if_invalid", value ? "no" : "");
    }

    public bool IsDefault
    {
        get => _law.IsDefault;
        set
        {
            if (value != _law.IsDefault && Owner is { } group)
                Project.History.Execute(ProjectLaws.SetDefault(group, _law, value));
        }
    }

    public override string Preview => LawExporter.Preview(_law);
}
