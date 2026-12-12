using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Map;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.ViewModels;

// One line of a list of a technology's: an id, and sometimes a number with it.
public sealed class TechLineViewModel : ObservableObject
{
    private readonly TechListViewModel _list;
    private TechEntry _entry;

    public TechLineViewModel(TechListViewModel list, TechEntry entry, string info)
    {
        _list = list;
        _entry = entry;
        Info = info == entry.Id ? "" : info;
        RemoveCommand = new RelayCommand(() => _list.Remove(Id));
    }

    public string Id => _entry.Id;
    public string Info { get; }
    public bool HasValue => _list.ValueLabel.Length > 0;
    public string ValueLabel => _list.ValueLabel;
    public RelayCommand RemoveCommand { get; }

    public string? Value
    {
        get => _entry.Value;
        set
        {
            if (value != null && value.Trim() != _entry.Value)
                _list.SetValue(Id, value.Trim());
        }
    }

    public void Show(TechEntry entry)
    {
        _entry = entry;
        OnPropertyChanged(nameof(Value));
    }
}

// A list of ids with a box to add one.
public sealed class TechListViewModel : ObservableObject
{
    private readonly Func<IEnumerable<TechEntry>> _get;
    private readonly Action<string> _add, _remove;
    private readonly Action<string, string>? _setValue;
    private readonly Func<IReadOnlyList<SuggestOption>> _options;

    public TechListViewModel(string title, string hint, Func<IReadOnlyList<SuggestOption>> options,
        Func<IEnumerable<TechEntry>> get, Action<string> add, Action<string> remove, string valueLabel = "", Action<string, string>? setValue = null)
    {
        Title = title;
        Hint = hint;
        ValueLabel = valueLabel;
        (_options, _get, _add, _remove, _setValue) = (options, get, add, remove, setValue);
        Refresh();
    }

    public string Title { get; }
    public string Hint { get; }
    public string ValueLabel { get; }
    public ObservableCollection<TechLineViewModel> Lines { get; } = new();
    public bool HasLines => Lines.Count > 0;

    private IReadOnlyList<SuggestOption>? _loaded;
    public IReadOnlyList<SuggestOption> Options => _loaded ??= _options();

    // several ids can be typed at once; the box empties again
    public string? NewId
    {
        get => "";
        set
        {
            foreach (var id in (value ?? "").Split(new[] { ' ', ',', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                if (Lines.All(l => l.Id != id))
                    _add(id);
            OnPropertyChanged();
        }
    }

    internal void Remove(string id) => _remove(id);
    internal void SetValue(string id, string value) => _setValue?.Invoke(id, value);

    public void Refresh()
    {
        var entries = _get().ToList();
        if (!entries.Select(e => e.Id).SequenceEqual(Lines.Select(l => l.Id)))
        {
            Lines.Clear();
            foreach (var e in entries)
                Lines.Add(new TechLineViewModel(this, e, Options.FirstOrDefault(o => o.Key == e.Id)?.Info ?? ""));
            OnPropertyChanged(nameof(HasLines));
        }
        for (int i = 0; i < entries.Count; i++)
            Lines[i].Show(entries[i]);
    }

    // the list of the box is made again, for names that changed
    public void Forget()
    {
        _loaded = null;
        OnPropertyChanged(nameof(Options));
    }
}

// A folder the technology is in, and its place there.
public sealed class TechPlaceViewModel : ObservableObject
{
    private readonly TechnologyEditorViewModel _owner;
    private readonly int _index;

    public TechPlaceViewModel(TechnologyEditorViewModel owner, int index)
    {
        _owner = owner;
        _index = index;
        RemoveCommand = new RelayCommand(() => owner.RemovePlace(_index));
    }

    public RelayCommand RemoveCommand { get; }
    public IReadOnlyList<TechFolder> Folders => _owner.Folders;
    private TechPlace? Place => _owner.PlaceAt(_index);

    public TechFolder? Folder
    {
        get => Folders.FirstOrDefault(f => f.Id == Place?.Folder);
        set
        {
            if (value != null && Place is { } place)
                _owner.SetPlace(_index, place with { Folder = value.Id });
        }
    }

    public string? X { get => Place?.X.ToString(CultureInfo.InvariantCulture) ?? ""; set => Set(value, (p, n) => p with { X = n }); }
    public string? Y { get => Place?.Y.ToString(CultureInfo.InvariantCulture) ?? ""; set => Set(value, (p, n) => p with { Y = n }); }

    private void Set(string? text, Func<TechPlace, int, TechPlace> change)
    {
        if (Place is { } place && int.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out var n))
            _owner.SetPlace(_index, change(place, n));
        else
            Dispatcher.UIThread.Post(Refresh);
    }

    public void Refresh() => OnPropertyChanged(string.Empty);
}

public sealed partial class TechnologyEditorViewModel : ScriptItemViewModel
{
    private readonly Technology _tech;

    public TechnologyEditorViewModel(ModProject project, Technology tech)
        : base(project, tech, s => s.StartsWith("GFX_", StringComparison.Ordinal) && s.EndsWith("_medium", StringComparison.Ordinal), "",
            ScriptRowCatalog.Modifiers, "Modifiers and bonuses",
            "Apply to a country that has it. 0.1 is +10% for percentage modifiers. Bonuses of unit types go in the script, e.g. category_light_infantry = { soft_attack = 0.05 }.")
    {
        _tech = tech;
        var forces = GameForces.For(project);
        var index = BaseGameIndex.For(project);
        Folders = GameTechnologies.For(project).Tabs.Select(t => new TechFolder(t.Id, t.Name)).ToList();

        Parents = new TechListViewModel("Comes after", "Any one of these opens it. Adding one of the game's changes that technology in the game's file.",
            Technologies, GetParents, AddParent, RemoveParent, "cost x", SetParentCost);
        Children = Entries("Leads to", "What it opens, besides the technologies added above.", Technologies, tech.Paths, "cost x", "1");
        Requires = Words("Also needs", "All of these as well.", Technologies, tech.Requires);
        Exclusives = new TechListViewModel("Excludes", "Only one of them can be researched. Both get a line.",
            Technologies, () => tech.Exclusives.Select(x => new TechEntry(x)), AddExclusive, RemoveExclusive);
        Categories = Words("Categories", "What research bonuses it counts for.", () => Plain(GameScriptLists.For(project.GameInstallFolder).TechCategories), tech.Categories);
        Equipment = Words("Equipment", "With equipment, the game shows the equipment's name and picture. The mod's own is first.",
            () => ProjectEquipment.Own(project).Select(e => new SuggestOption(e.Id, $"{ProjectEquipment.NameOf(project, e.Id)} - this project"))
                .Concat(forces.EquipmentIds.OrderBy(x => x, StringComparer.Ordinal).Select(x => new SuggestOption(x, forces.NameOf(x))))
                .DistinctBy(o => o.Key).ToList(), tech.Equipment);
        Modules = Words("Modules", "Parts for the tank, ship and plane designers.",
            () => forces.ModuleIds.OrderBy(x => x, StringComparer.Ordinal).Select(x => new SuggestOption(x, forces.NameOf(x))).ToList(), tech.Modules);
        Units = Words("Units", "Battalions, companies, ships and planes.",
            () => forces.Units.Values.OrderBy(u => u.Id, StringComparer.Ordinal).Select(u => new SuggestOption(u.Id, u.Name)).ToList(), tech.Units);
        Buildings = Entries("Buildings", "", () => Plain(index.StateBuildingTypes.Concat(index.ProvinceBuildingTypes)), tech.Buildings, "up to level", "1");

        Allow = Section("allow", ScriptRowCatalog.Triggers, "Can be researched when", "All of these must hold.");
        AllowBranch = Section("allow_branch", ScriptRowCatalog.Triggers, "Shown when", "Hidden, with all that comes after it, unless all of these hold.");
        OnComplete = Section("on_research_complete", ScriptRowCatalog.Effects, "When researched", "What happens when a country finishes it.");
        Ai = Section("ai_will_do", ScriptRowCatalog.AiWeight, "AI weight", "How likely the AI is to research it.");
        Refresh();
    }

    protected override IReadOnlyList<string> SpritePrefixes { get; } = new[] { "" };

    public bool IsGame => _tech.IsGame;
    public bool IsOwn => !_tech.IsGame;
    public string GameNote => $"{ProjectTechnologies.NameOf(Project, _tech)} is one of the game's technologies. Export writes the game's whole {GameTechnologies.For(Project).FileOf(_tech.Id) ?? "file"} with it changed, " +
                              "so it clashes with other mods that change that file. Delete puts it back.";

    public override string Id
    {
        get => _tech.Id;
        set
        {
            var id = value?.Trim() ?? "";
            if (IsOwn)
                Rename(id, TechnologiesViewModel.IdProblem(Project, _tech, id), ScriptFieldKind.Technology);
        }
    }

    public string NamePlaceholder => _tech.UnlocksEquipment ? GameTechnologies.For(Project).NameOf(_tech) : "";

    public string? Year { get => Get("start_year"); set => Set("start_year", value); }
    public string? Cost { get => Get("research_cost"); set => Set("research_cost", value); }
    public string? SubIndex { get => Get("sub_tech_index"); set => Set("sub_tech_index", value); }
    public bool ShowsEquipmentIcon { get => GetFlag("show_equipment_icon"); set => SetFlag("show_equipment_icon", value); }
    public bool SmallBox { get => GetFlag("force_use_small_tech_layout"); set => SetFlag("force_use_small_tech_layout", value); }

    public ScriptSectionViewModel Allow { get; }
    public ScriptSectionViewModel AllowBranch { get; }
    public ScriptSectionViewModel OnComplete { get; }
    public ScriptSectionViewModel Ai { get; }

    public override string Preview => TechnologyExporter.Preview(_tech);

    // ---------------- Folders ----------------

    public IReadOnlyList<TechFolder> Folders { get; }
    public ObservableCollection<TechPlaceViewModel> Places { get; } = new();

    internal TechPlace? PlaceAt(int index) => index < _tech.Places.Count ? _tech.Places[index] : null;

    internal void SetPlace(int index, TechPlace place)
    {
        if (PlaceAt(index) != place)
            SetPlaces($"Move {_tech.Id}", _tech.Places.Select((p, i) => i == index ? place : p));
    }

    internal void RemovePlace(int index) => SetPlaces($"Take {_tech.Id} out of a folder", _tech.Places.Where((_, i) => i != index));

    private void SetPlaces(string description, IEnumerable<TechPlace> places) =>
        Project.History.Execute(new ListContentsCommand<TechPlace>(description, _tech.Places, places));

    [RelayCommand]
    private void AddPlace()
    {
        if (Folders.FirstOrDefault(f => _tech.Places.All(p => p.Folder != f.Id)) is { } folder)
            SetPlaces($"Put {_tech.Id} in a folder", _tech.Places.Append(new TechPlace(folder.Id, 0, 0)));
    }

    [ObservableProperty] private string _placeHint = "";

    private string MakePlaceHint()
    {
        if (_tech.Places.Count == 0)
            return "In no folder: it is not on the research screen.";
        var roots = _tech.Places.Where(p => TechLayout.For(Project, p.Folder).NewRoots.Contains(_tech)).ToList();
        return roots.Count == 0 ? ""
            : $"Nothing in {string.Join(" or ", roots.Select(r => Folders.FirstOrDefault(f => f.Id == r.Folder)?.Name ?? r.Folder))} leads to it, so export adds a place for it to a copy of the game's {GameTechnologies.ScreenPath}. " +
              "That clashes with other mods that change that file.";
    }

    // ---------------- Lists ----------------

    public TechListViewModel Parents { get; }
    public TechListViewModel Children { get; }
    public TechListViewModel Requires { get; }
    public TechListViewModel Exclusives { get; }
    public TechListViewModel Categories { get; }
    public TechListViewModel Equipment { get; }
    public TechListViewModel Modules { get; }
    public TechListViewModel Units { get; }
    public TechListViewModel Buildings { get; }

    private IEnumerable<TechListViewModel> Lists => new[] { Parents, Children, Requires, Exclusives, Categories, Equipment, Modules, Units, Buildings };

    private IReadOnlyList<SuggestOption> Technologies() => TechnologiesViewModel.Options(Project);

    private static IReadOnlyList<SuggestOption> Plain(IEnumerable<string> ids) => ids.Select(i => new SuggestOption(i, "")).ToList();

    private TechListViewModel Words(string title, string hint, Func<IReadOnlyList<SuggestOption>> options, List<string> list) =>
        new(title, hint, options, () => list.Select(x => new TechEntry(x)),
            id => Change(title, list, list.Append(id)), id => Change(title, list, list.Where(x => x != id)));

    private TechListViewModel Entries(string title, string hint, Func<IReadOnlyList<SuggestOption>> options, List<TechEntry> list, string label, string start) =>
        new(title, hint, options, () => list,
            id => Change(title, list, list.Append(new TechEntry(id, start))), id => Change(title, list, list.Where(x => x.Id != id)),
            label, (id, value) => Change(title, list, list.Select(x => x.Id == id ? x with { Value = value } : x)));

    private void Change<T>(string what, List<T> list, IEnumerable<T> contents) =>
        Project.History.Execute(new ListContentsCommand<T>($"Set {what.ToLowerInvariant()} of {_tech.Id}", list, contents));

    // ---------------- Other technologies ----------------

    private IEnumerable<TechEntry> GetParents() => ProjectTechnologies.Effective(Project)
        .SelectMany(t => t.Paths.Where(p => p.Id == _tech.Id).Select(p => new TechEntry(t.Id, p.Value)));

    // changes another technology; one of the game's becomes part of the project
    private void ChangeOther(string description, string id, Func<Technology, IEditCommand> make, IEditCommand? also = null)
    {
        var commands = new List<IEditCommand>();
        if (ProjectTechnologies.ForChange(Project, id, commands) is not { } other)
        {
            Refuse($"There is no technology {id}.");
            return;
        }
        commands.Add(make(other));
        if (also != null)
            commands.Add(also);
        Error = null;
        Project.History.Execute(new CompositeCommand(description, commands));
    }

    private void AddParent(string id) =>
        ChangeOther($"Add a path from {id} to {_tech.Id}", id, other => ProjectTechnologies.AddPath(other, _tech.Id));

    private void RemoveParent(string id) => ChangeOther($"Remove the path from {id} to {_tech.Id}", id,
        other => new ListContentsCommand<TechEntry>("", other.Paths, other.Paths.Where(p => p.Id != _tech.Id)));

    private void SetParentCost(string id, string value) => ChangeOther($"Set the cost of the path from {id} to {_tech.Id}", id,
        other => new ListContentsCommand<TechEntry>("", other.Paths, other.Paths.Select(p => p.Id == _tech.Id ? p with { Value = value } : p)));

    private void AddExclusive(string id)
    {
        if (id != _tech.Id)
            ChangeOther($"Make {_tech.Id} and {id} exclusive", id,
                other => new ListContentsCommand<string>("", other.Exclusives, other.Exclusives.Where(x => x != _tech.Id).Append(_tech.Id)),
                new ListContentsCommand<string>("", _tech.Exclusives, _tech.Exclusives.Append(id)));
    }

    private void RemoveExclusive(string id)
    {
        var description = $"Make {_tech.Id} and {id} not exclusive";
        var mine = new ListContentsCommand<string>(description, _tech.Exclusives, _tech.Exclusives.Where(x => x != id));
        if (ProjectTechnologies.Find(Project, id)?.Exclusives.Contains(_tech.Id) == true)
            ChangeOther(description, id, other => new ListContentsCommand<string>("", other.Exclusives, other.Exclusives.Where(x => x != _tech.Id)), mine);
        else
            Project.History.Execute(mine);
    }

    private string _known = "";

    protected override void Refresh()
    {
        // the lists of technologies follow the project's ids and names
        var known = string.Join("|", ProjectTechnologies.Own(Project).Select(t => t.Id + t.Name));
        if (known != _known)
        {
            _known = known;
            foreach (var list in new[] { Parents, Children, Requires, Exclusives })
                list.Forget();
        }
        foreach (var list in Lists)
            list.Refresh();
        while (Places.Count > _tech.Places.Count)
            Places.RemoveAt(Places.Count - 1);
        while (Places.Count < _tech.Places.Count)
            Places.Add(new TechPlaceViewModel(this, Places.Count));
        foreach (var place in Places)
            place.Refresh();
        PlaceHint = MakePlaceHint();
    }
}
