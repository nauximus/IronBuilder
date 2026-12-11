using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.ViewModels;

// A folder of the research screen; an empty id is all of them.
public sealed record TechFolder(string Id, string Name)
{
    public override string ToString() => Name;
}

// One row of the list. Kept by reference, refreshed after edits.
public sealed class TechnologyRow : ObservableObject
{
    private readonly ModProject _project;

    public TechnologyRow(ModProject project, Technology tech)
    {
        _project = project;
        Tech = tech;
    }

    public Technology Tech { get; }
    public string Title => ProjectTechnologies.NameOf(_project, Tech);
    public string Subtitle => Tech.IsGame ? $"{Tech.Id} - the game's, changed" : Tech.Id;

    public void Refresh() => OnPropertyChanged(string.Empty);
}

// Military & Industry > Technologies: the mod's own technologies, the game's it changes, and the
// research screen they are on.
public sealed partial class TechnologiesViewModel : ViewModelBase
{
    private const int TreePage = 0, EditorPage = 1;

    private readonly ModProject _project;

    public TechnologiesViewModel(ModProject project)
    {
        _project = project;
        Folders = GameTechnologies.For(project).Tabs.Select(t => new TechFolder(t.Id, t.Name)).ToList();
        ListFolders = Folders.Prepend(new TechFolder("", "All folders")).ToList();
        _listFolder = ListFolders[0];
        _treeFolder = Folders.FirstOrDefault(f => project.Technologies.Any(t => t.Places.Any(p => p.Folder == f.Id))) ?? Folders.FirstOrDefault();
        Sync();
        project.History.Changed += Sync;
    }

    public IReadOnlyList<TechFolder> Folders { get; }
    public IReadOnlyList<TechFolder> ListFolders { get; }
    public bool HasNoGame => Folders.Count == 0;

    public ObservableCollection<TechnologyRow> Rows { get; } = new();

    // the boxes that list technologies: the project's first
    public static IReadOnlyList<SuggestOption> Options(ModProject project)
    {
        var game = GameTechnologies.For(project);
        return ProjectTechnologies.Own(project).Select(t => new SuggestOption(t.Id, $"{t.Name} - this project"))
            .Concat(game.All.Values.Select(t => new SuggestOption(t.Id, game.NameOf(t))))
            .DistinctBy(o => o.Key).ToList();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasItem), nameof(HasNoItem))]
    [NotifyCanExecuteChangedFor(nameof(DuplicateCommand), nameof(DeleteCommand))]
    private TechnologyRow? _selectedRow;

    public bool HasItem => SelectedRow != null;
    public bool HasNoItem => !HasItem;

    [ObservableProperty] private ScriptItemViewModel? _editor;
    [ObservableProperty] private int _pageTab;
    [ObservableProperty] private int _editorTab;
    [ObservableProperty] private string _newName = "";
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private TechFolder? _listFolder;
    [ObservableProperty] private TechFolder? _treeFolder;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => Error != null;

    partial void OnSearchChanged(string value) => Sync();
    partial void OnListFolderChanged(TechFolder? value) => Sync();

    public string CountText
    {
        get
        {
            int own = ProjectTechnologies.Own(_project).Count(), changed = _project.Technologies.Count - own;
            return $"{(own == 1 ? "1 technology" : $"{own} technologies")} of its own{(changed > 0 ? $", {changed} of the game's changed" : "")}";
        }
    }

    // ---------------- The tree ----------------

    [ObservableProperty] private TechLayout? _layout;

    // the technology clicked in the tree; not always one of the project's
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPicked), nameof(PickedIsGame), nameof(PickedIsProject), nameof(PickedText), nameof(AfterText))]
    private string? _pickedId;

    private TechNode? Picked => PickedId is { } id ? Layout?.Find(id) : null;
    public bool HasPicked => Picked != null;
    public bool PickedIsGame => Picked is { IsProject: false };
    public bool PickedIsProject => Picked is { IsProject: true };
    public string PickedText => Picked is not { } node ? "Click a technology. Drag the project's own to move them. Ctrl+wheel zooms."
        : $"{ProjectTechnologies.NameOf(_project, node.Tech)} ({node.Tech.Id}) at {node.Place.X}, {node.Place.Y}{(node.IsProject ? "" : " - the game's")}";
    public string AfterText => Picked is null ? "" : $"Added after {PickedId}";

    partial void OnTreeFolderChanged(TechFolder? value)
    {
        PickedId = null;
        RefreshTree();
    }

    partial void OnPageTabChanged(int value) => RefreshTree();

    private void RefreshTree()
    {
        if (PageTab != TreePage)
            return;
        Layout = TreeFolder is { } folder ? TechLayout.For(_project, folder.Id) : null;
        foreach (var name in new[] { nameof(HasPicked), nameof(PickedIsGame), nameof(PickedIsProject), nameof(PickedText), nameof(AfterText) })
            OnPropertyChanged(name);
    }

    [RelayCommand]
    private void Pick(string? id)
    {
        PickedId = id;
        if (id != null && _project.Technologies.FirstOrDefault(t => t.Id == id) is { } tech)
            SelectTech(tech);
    }

    internal string NameOf(Technology tech) => ProjectTechnologies.NameOf(_project, tech);

    // the page's code drags a technology to a point of the tree
    public void MoveTo(string id, double x, double y)
    {
        if (Layout?.Find(id) is not { IsProject: true } node)
            return;
        var (px, py) = (node.Tree ?? new TechTree("", "", 0, 0, 70, 70, false)).PlaceAt(x, y);
        var place = node.Place with { X = px, Y = py };
        if (place != node.Place)
            _project.History.Execute(new ListContentsCommand<TechPlace>($"Move {id}", node.Tech.Places,
                node.Tech.Places.Select(p => p == node.Place ? place : p)));
    }

    [RelayCommand]
    private void OpenPicked()
    {
        if (Picked is { IsProject: true } node)
        {
            SelectTech(node.Tech);
            PageTab = EditorPage;
        }
    }

    [RelayCommand]
    private void ChangePicked()
    {
        if (Picked is not { IsProject: false } node)
            return;
        Run($"Change {node.Tech.Id}", commands => ProjectTechnologies.ForChange(_project, node.Tech.Id, commands));
        Select(node.Tech.Id);
        PageTab = EditorPage;
    }

    private void Run(string description, Action<List<IEditCommand>> make)
    {
        Error = null;
        var commands = new List<IEditCommand>();
        make(commands);
        if (commands.Count > 0)
            _project.History.Execute(new CompositeCommand(description, commands));
    }

    // ---------------- Adding and removing ----------------

    internal static string? IdProblem(ModProject project, Technology tech, string id) =>
        id == tech.Id ? null
        : !GameLists.IsScriptId(id) ? "The id may only use letters, digits, underscores, dots and dashes."
        : GameTechnologies.For(project).All.ContainsKey(id) ? $"The game already has a technology {id}."
        : project.Technologies.Any(t => t.Id == id) ? $"{id} is already used in the project." : null;

    private string FreeId(string id)
    {
        bool Taken(string x) => _project.Technologies.Any(t => t.Id == x) || GameTechnologies.For(_project).All.ContainsKey(x);
        if (!Taken(id))
            return id;
        int n = 2;
        while (Taken($"{id}_{n}"))
            n++;
        return $"{id}_{n}";
    }

    private Technology? MakeNew()
    {
        var name = NewName.Trim();
        Error = name.Length == 0 ? "Type a name first." : null;
        if (name.Length == 0)
            return null;
        var tech = new Technology { Id = FreeId(NationalSpirit.SuggestId("", name)), Name = name };
        tech.Body.Add("start_year", "1936").Add("research_cost", "1");
        tech.Body.AddBlock("ai_will_do").Add("factor", "1");
        NewName = "";
        return tech;
    }

    // a place whose box touches no other, from the given one on
    private TechPlace FreePlace(TechLayout layout, TechTree tree, int x, int y)
    {
        for (int i = 0; i < 40; i++)
        {
            var place = new TechPlace(layout.Folder, x + i * 2, y);
            var (px, py) = tree.At(place);
            if (layout.Nodes.All(n => Math.Abs(n.X - px) >= 70 || Math.Abs(n.Y - py) >= 70))
                return place;
        }
        return new TechPlace(layout.Folder, x, y);
    }

    private void AddNew(Technology tech, IEnumerable<IEditCommand>? more = null)
    {
        _project.History.Execute(new CompositeCommand($"Add technology {tech.Id}",
            new IEditCommand[] { new ListContentsCommand<Technology>($"Add technology {tech.Id}", _project.Technologies, _project.Technologies.Append(tech)) }
                .Concat(more ?? Array.Empty<IEditCommand>())));
        if (!Rows.Any(r => r.Tech == tech))
        {
            Search = "";
            ListFolder = ListFolders[0];
        }
        SelectTech(tech);
    }

    // on its own, in the folder the tree shows
    [RelayCommand]
    private void Add()
    {
        if (MakeNew() is not { } tech)
            return;
        if (TreeFolder is { } folder)
        {
            var layout = TechLayout.For(_project, folder.Id);
            if (GameTechnologies.For(_project).Trees.FirstOrDefault(t => t.Folder == folder.Id) is { } tree)
                tech.Places.Add(FreePlace(layout, tree, 0, 0));
        }
        AddNew(tech);
        PickedId = tech.Id;
    }

    // researched after the one picked in the tree
    [RelayCommand]
    private void AddAfter()
    {
        if (Picked is not { } parent || Layout is not { } layout)
            return;
        if (MakeNew() is not { } tech)
            return;
        tech.Places.Add(FreePlace(layout, parent.Tree ?? new TechTree("", "", 0, 0, 70, 70, false), parent.Place.X, parent.Place.Y + 2));
        tech.Categories.AddRange(parent.Tech.Categories);
        var year = ItemScript.GetField(parent.Tech, "start_year");
        if (int.TryParse(year, out var y))
            ItemScript.SetField(tech, "start_year", (y + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), "").Do();

        if (parent.IsProject)
            AddNew(tech, new[] { ProjectTechnologies.AddPath(parent.Tech, tech.Id) });
        else
        {
            // one edit: the new technology and the game's one that now leads to it
            var changed = parent.Tech.Copy();
            changed.Paths.Add(new TechEntry(tech.Id, "1"));
            _project.History.Execute(new ListContentsCommand<Technology>($"Add technology {tech.Id}", _project.Technologies,
                _project.Technologies.Append(tech).Append(changed)));
            SelectTech(tech);
        }
        PickedId = tech.Id;
    }

    // the box listing the game's technologies: picking one changes it, and empties the box again
    public string? GameTech
    {
        get => "";
        set
        {
            var id = (value ?? "").Trim();
            if (id.Length > 0)
            {
                Error = null;
                if (GameTechnologies.For(_project).All.ContainsKey(id))
                {
                    Run($"Change {id}", commands => ProjectTechnologies.ForChange(_project, id, commands));
                    Select(id);
                }
                else
                    Error = $"The game has no technology {id}.";
            }
            OnPropertyChanged();
        }
    }

    private IReadOnlyList<SuggestOption>? _gameTechs;
    public IReadOnlyList<SuggestOption> GameTechs => _gameTechs ??= GameTechnologies.For(_project) is var game
        ? game.All.Values.Select(t => new SuggestOption(t.Id, game.NameOf(t))).ToList() : Array.Empty<SuggestOption>();

    // a copy of one of the game's is a new technology of the mod's
    [RelayCommand(CanExecute = nameof(HasItem))]
    private void Duplicate()
    {
        if (SelectedRow?.Tech is not { } source)
            return;
        Error = null;
        var copy = source.Copy();
        copy.Name = ProjectTechnologies.NameOf(_project, source);
        copy.IsGame = false;
        copy.Id = FreeId(source.Id);
        copy.Paths.Clear();
        for (int i = 0; i < copy.Places.Count; i++)
        {
            var layout = TechLayout.For(_project, copy.Places[i].Folder);
            if (layout.Find(source.Id)?.Tree is { } tree)
                copy.Places[i] = FreePlace(layout, tree, copy.Places[i].X, copy.Places[i].Y);
        }
        AddNew(copy);
    }

    // what leads to or names it goes too; one of the game's goes back to how the game has it
    [RelayCommand(CanExecute = nameof(HasItem))]
    private void Delete()
    {
        if (SelectedRow?.Tech is not { } tech)
            return;
        var description = tech.IsGame ? $"Put {tech.Id} back" : $"Delete technology {tech.Id}";
        Run(description, commands =>
        {
            commands.Add(new ListContentsCommand<Technology>(description, _project.Technologies, _project.Technologies.Where(t => t != tech)));
            if (tech.IsGame || _project.Technologies.Any(t => t != tech && t.Id == tech.Id))
                return;
            foreach (var t in _project.Technologies.Where(t => t != tech))
            {
                if (t.Paths.Any(p => p.Id == tech.Id))
                    commands.Add(new ListContentsCommand<TechEntry>(description, t.Paths, t.Paths.Where(p => p.Id != tech.Id)));
                foreach (var list in new[] { t.Exclusives, t.Requires })
                    if (list.Contains(tech.Id))
                        commands.Add(new ListContentsCommand<string>(description, list, list.Where(x => x != tech.Id)));
            }
            foreach (var c in _project.Countries.Where(c => c.StartingTechnologies.Contains(tech.Id)))
                commands.Add(new ListContentsCommand<string>(description, c.StartingTechnologies, c.StartingTechnologies.Where(x => x != tech.Id)));
        });
    }

    // used by Review validation too
    public void Select(string id)
    {
        if (_project.Technologies.FirstOrDefault(t => t.Id == id) is not { } tech)
            return;
        PageTab = EditorPage;
        if (!Rows.Any(r => r.Tech == tech))
        {
            Search = "";
            ListFolder = ListFolders[0];
        }
        SelectTech(tech);
    }

    private void SelectTech(Technology tech)
    {
        if (Rows.FirstOrDefault(r => r.Tech == tech) is { } row)
            SelectedRow = row;
    }

    // ---------------- Internals ----------------

    partial void OnSelectedRowChanged(TechnologyRow? value)
    {
        if (value != null)
        {
            if (value.Tech.Places.Count > 0 && value.Tech.Places.All(p => p.Folder != TreeFolder?.Id)
                && Folders.FirstOrDefault(f => f.Id == value.Tech.Places[0].Folder) is { } folder)
                TreeFolder = folder;
            PickedId = value.Tech.Id;
            if (Editor?.Item == value.Tech)
                return;
        }
        Editor?.Dispose();
        Editor = value is null ? null : new TechnologyEditorViewModel(_project, value.Tech);
    }

    private bool Matches(Technology tech) =>
        (ListFolder is not { Id.Length: > 0 } folder || tech.Places.Any(p => p.Folder == folder.Id))
        && (Search.Trim() is not { Length: > 0 } text || tech.Id.Contains(text, StringComparison.OrdinalIgnoreCase)
            || ProjectTechnologies.NameOf(_project, tech).Contains(text, StringComparison.OrdinalIgnoreCase));

    private void Sync()
    {
        var old = Rows.ToList();
        var index = SelectedRow is { } s ? Rows.IndexOf(s) : 0;
        var selected = SelectedRow?.Tech;
        var rows = _project.Technologies.Where(Matches).Select(t => old.FirstOrDefault(r => r.Tech == t) ?? new TechnologyRow(_project, t)).ToList();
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
            SelectedRow = Rows.FirstOrDefault(r => r.Tech == selected)
                ?? (Rows.Count == 0 ? null : Rows[Math.Clamp(index, 0, Rows.Count - 1)]);
        }
        foreach (var row in Rows)
            row.Refresh();
        OnPropertyChanged(nameof(CountText));
        RefreshTree();
    }
}
