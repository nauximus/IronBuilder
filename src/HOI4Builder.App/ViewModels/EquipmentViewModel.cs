using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Projects;
using HOI4Builder.Core.Script;

namespace HOI4Builder.App.ViewModels;

// A category of the list; null is all of them.
public sealed record EquipmentFilter(EquipmentCategory? Category, string Name)
{
    public override string ToString() => Name;
}

// One row of the list. Kept by reference, refreshed after edits.
public sealed class EquipmentRow : ObservableObject
{
    private readonly ModProject _project;

    public EquipmentRow(ModProject project, EquipmentType item)
    {
        _project = project;
        Item = item;
    }

    public EquipmentType Item { get; }
    public string Title => ProjectEquipment.NameOf(_project, Item.Id) is { Length: > 0 } name ? name : Item.Id;
    public string Subtitle => $"{Item.Id} - {(Item.IsArchetype ? "archetype, " : "")}{ProjectEquipment.CategoryOf(_project, Item.Id).ToString().ToLowerInvariant()}" +
                              (Item.IsGame ? ", the game's, changed" : "");

    private string? _loaded;
    private Bitmap? _icon;

    // its picture, or its archetype's
    public Bitmap? Icon
    {
        get
        {
            var file = Item.Image.Length > 0 ? Item.Image
                : ProjectEquipment.Value(_project, Item.Id, Item.PictureKey) is { } p ? GameSprites.FileOf(_project.GameInstallFolder, $"GFX_{p.Value}_medium") ?? "" : "";
            if (file != _loaded)
            {
                _loaded = file;
                _icon = file.Length > 0 && System.IO.File.Exists(file) ? SpiritEditorViewModel.ReadImage(file) : null;
            }
            return _icon;
        }
    }

    public void Refresh() => OnPropertyChanged(string.Empty);
}

// Military & Industry > Equipment: the mod's own equipment types and archetypes, the game's it
// changes, and the designs countries start with.
public sealed partial class EquipmentViewModel : ViewModelBase
{
    public const int EquipmentPage = 0, DesignsPage = 1;

    private readonly ModProject _project;

    public EquipmentViewModel(ModProject project, CountrySelection selection)
    {
        _project = project;
        Designer = new VariantDesignerViewModel(project, selection);
        Filters = new[] { new EquipmentFilter(null, "All categories") }
            .Concat(ProjectEquipment.Categories.Select(c => new EquipmentFilter(c, c.ToString()))).ToList();
        _filter = Filters[0];
        Sync();
        project.History.Changed += Sync;
    }

    public VariantDesignerViewModel Designer { get; }
    public IReadOnlyList<EquipmentFilter> Filters { get; }
    public ObservableCollection<EquipmentRow> Rows { get; } = new();
    public bool HasNoGame => !GameForces.Base(_project).HasEquipment;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasItem), nameof(HasNoItem))]
    [NotifyCanExecuteChangedFor(nameof(DuplicateCommand), nameof(DeleteCommand))]
    private EquipmentRow? _selectedRow;

    public bool HasItem => SelectedRow != null;
    public bool HasNoItem => !HasItem;

    [ObservableProperty] private EquipmentEditorViewModel? _editor;
    [ObservableProperty] private int _pageTab;
    [ObservableProperty] private int _editorTab;
    [ObservableProperty] private string _newName = "";
    [ObservableProperty] private string? _newArchetype = "";
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private EquipmentFilter? _filter;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => Error != null;

    partial void OnSearchChanged(string value) => Sync();
    partial void OnFilterChanged(EquipmentFilter? value) => Sync();

    public string CountText
    {
        get
        {
            int own = ProjectEquipment.Own(_project).Count(), changed = _project.Equipment.Count - own;
            return $"{own} of its own{(changed > 0 ? $", {changed} of the game's changed" : "")}";
        }
    }

    // ---------------- Lists for the boxes ----------------

    // archetypes: the project's first
    public static IReadOnlyList<SuggestOption> ArchetypeOptions(ModProject project)
    {
        var game = GameForces.Base(project);
        return project.Equipment.Where(e => e.IsArchetype).Select(e => new SuggestOption(e.Id, $"{ProjectEquipment.NameOf(project, e.Id)} - this project"))
            .Concat(game.EquipmentIds.Where(id => game.Equipment(id)!.IsArchetype).OrderBy(id => id, StringComparer.Ordinal)
                .Select(id => new SuggestOption(id, game.NameOf(id))))
            .DistinctBy(o => o.Key).ToList();
    }

    // equipment types, archetypes too unless said otherwise: the project's first
    public static IReadOnlyList<SuggestOption> EquipmentOptions(ModProject project, bool withoutArchetypes)
    {
        var game = GameForces.Base(project);
        return project.Equipment.Where(e => !withoutArchetypes || !e.IsArchetype)
            .Select(e => new SuggestOption(e.Id, $"{ProjectEquipment.NameOf(project, e.Id)} - this project"))
            .Concat(game.EquipmentIds.Where(id => !withoutArchetypes || !game.Equipment(id)!.IsArchetype).OrderBy(id => id, StringComparer.Ordinal)
                .Select(id => new SuggestOption(id, game.NameOf(id))))
            .DistinctBy(o => o.Key).ToList();
    }

    private IReadOnlyList<SuggestOption>? _archetypes, _gameItems;
    public IReadOnlyList<SuggestOption> Archetypes => _archetypes ??= ArchetypeOptions(_project);

    public IReadOnlyList<SuggestOption> GameItems => _gameItems ??= GameForces.Base(_project) is var game
        ? game.EquipmentIds.Where(id => game.Equipment(id)!.File != null).OrderBy(id => id, StringComparer.Ordinal)
            .Select(id => new SuggestOption(id, game.NameOf(id))).ToList()
        : Array.Empty<SuggestOption>();

    // ---------------- Adding and removing ----------------

    internal static string? IdProblem(ModProject project, EquipmentType item, string id) =>
        id == item.Id ? null
        : !GameLists.IsScriptId(id) ? "The id may only use letters, digits, underscores, dots and dashes."
        : GameForces.Base(project).IsEquipment(id) ? $"The game already has equipment {id}."
        : project.Equipment.Any(e => e.Id == id) ? $"{id} is already used in the project." : null;

    private string FreeId(string id)
    {
        bool Taken(string x) => _project.Equipment.Any(e => e.Id == x) || GameForces.Base(_project).IsEquipment(x);
        if (!Taken(id))
            return id;
        int n = 2;
        while (Taken($"{id}_{n}"))
            n++;
        return $"{id}_{n}";
    }

    private void AddNew(EquipmentType item)
    {
        Error = null;
        _project.History.Execute(new ListContentsCommand<EquipmentType>($"Add equipment {item.Id}", _project.Equipment, _project.Equipment.Append(item)));
        _archetypes = null;
        OnPropertyChanged(nameof(Archetypes));
        Show(item);
    }

    private string? TakeName()
    {
        var name = NewName.Trim();
        Error = name.Length == 0 ? "Type a name first." : null;
        return name.Length == 0 ? null : name;
    }

    [RelayCommand]
    private void AddEquipment()
    {
        var archetype = (NewArchetype ?? "").Trim();
        if (archetype.Length == 0 || ProjectEquipment.Find(_project, archetype) is not { IsArchetype: true })
        {
            Error = archetype.Length == 0 ? "Pick its archetype first: what kind of equipment it is." : $"{archetype} is not an archetype.";
            return;
        }
        if (TakeName() is not { } name)
            return;
        var item = new EquipmentType { Id = FreeId(NationalSpirit.SuggestId("", name)), Name = name };
        item.Body = PdxParser.Parse($"year = 1936\narchetype = {archetype}\n");
        NewName = "";
        AddNew(item);
    }

    [RelayCommand]
    private void AddArchetype()
    {
        if (TakeName() is not { } name)
            return;
        var item = new EquipmentType { Id = FreeId(NationalSpirit.SuggestId("", name)), Name = name };
        item.Body = PdxParser.Parse("year = 1936\nis_archetype = yes\nis_buildable = no\ntype = infantry\ngroup_by = archetype\ninterface_category = interface_category_land\nactive = yes\n");
        NewName = "";
        AddNew(item);
    }

    // the box listing the game's equipment: picking one changes it, and empties the box again
    public string? ChangeGame
    {
        get => "";
        set
        {
            var id = (value ?? "").Trim();
            if (id.Length > 0)
            {
                if (_project.Equipment.FirstOrDefault(e => e.Id == id) is { } there)
                    Show(there);
                else if (GameForces.Base(_project).Equipment(id) is { File: not null } game)
                {
                    var item = EquipmentType.Read(id, game.Body, isGame: true);
                    _project.History.Execute(new ListContentsCommand<EquipmentType>($"Change {id}", _project.Equipment, _project.Equipment.Append(item)));
                    Show(item);
                }
                else
                    Error = $"The game has no equipment {id} of its own files.";
            }
            OnPropertyChanged();
        }
    }

    // a new type of the mod's made from one of the game's
    public string? CopyGame
    {
        get => "";
        set
        {
            var id = (value ?? "").Trim();
            if (id.Length > 0)
            {
                if (GameForces.Base(_project).Equipment(id) is { } game)
                    AddNew(new EquipmentType { Id = FreeId(id + "_" + _project.ModId), Name = GameForces.For(_project).NameOf(id), Body = game.Body });
                else
                    Error = $"The game has no equipment {id}.";
            }
            OnPropertyChanged();
        }
    }

    [RelayCommand(CanExecute = nameof(HasItem))]
    private void Duplicate()
    {
        if (SelectedRow?.Item is not { } source)
            return;
        var copy = source.Copy();
        copy.IsGame = false;
        copy.Name = ProjectEquipment.NameOf(_project, source.Id);
        copy.Id = FreeId(source.Id);
        AddNew(copy);
    }

    // the technologies that unlock it stop doing so; one of the game's goes back to how the game has it
    [RelayCommand(CanExecute = nameof(HasItem))]
    private void Delete()
    {
        if (SelectedRow?.Item is not { } item)
            return;
        Error = null;
        var description = item.IsGame ? $"Put {item.Id} back" : $"Delete equipment {item.Id}";
        var commands = new List<IEditCommand>
        {
            new ListContentsCommand<EquipmentType>(description, _project.Equipment, _project.Equipment.Where(e => e != item)),
        };
        if (!item.IsGame && _project.Equipment.Count(e => e.Id == item.Id) == 1)
            foreach (var t in _project.Technologies.Where(t => t.Equipment.Contains(item.Id)))
                commands.Add(new ListContentsCommand<string>(description, t.Equipment, t.Equipment.Where(x => x != item.Id)));
        _project.History.Execute(new CompositeCommand(description, commands));
    }

    // ---------------- Selecting ----------------

    // used by Review validation too
    public void Select(string id)
    {
        if (_project.Equipment.FirstOrDefault(e => e.Id == id) is { } item)
            Show(item);
    }

    public void SelectVariant(string? tag, int index)
    {
        PageTab = DesignsPage;
        Designer.Select(tag, index);
    }

    private void Show(EquipmentType item)
    {
        PageTab = EquipmentPage;
        if (!Rows.Any(r => r.Item == item))
        {
            Search = "";
            Filter = Filters[0];
        }
        if (Rows.FirstOrDefault(r => r.Item == item) is { } row)
            SelectedRow = row;
    }

    partial void OnSelectedRowChanged(EquipmentRow? value)
    {
        if (value != null && Editor?.Item == value.Item)
            return;
        Editor?.Dispose();
        Editor = value is null ? null : new EquipmentEditorViewModel(_project, value.Item);
    }

    private bool Matches(EquipmentType item) =>
        (Filter?.Category is not { } category || ProjectEquipment.CategoryOf(_project, item.Id) == category)
        && (Search.Trim() is not { Length: > 0 } text || item.Id.Contains(text, StringComparison.OrdinalIgnoreCase)
            || ProjectEquipment.NameOf(_project, item.Id).Contains(text, StringComparison.OrdinalIgnoreCase));

    private void Sync()
    {
        var old = Rows.ToList();
        var index = SelectedRow is { } s ? Rows.IndexOf(s) : 0;
        var selected = SelectedRow?.Item;
        var rows = _project.Equipment.Where(Matches).Select(e => old.FirstOrDefault(r => r.Item == e) ?? new EquipmentRow(_project, e)).ToList();
        if (!rows.SequenceEqual(Rows))
        {
            Rows.Clear();
            foreach (var row in rows)
                Rows.Add(row);
            SelectedRow = Rows.FirstOrDefault(r => r.Item == selected)
                ?? (Rows.Count == 0 ? null : Rows[Math.Clamp(index, 0, Rows.Count - 1)]);
        }
        foreach (var row in Rows)
            row.Refresh();
        OnPropertyChanged(nameof(CountText));
    }
}
