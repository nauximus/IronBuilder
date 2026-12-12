using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Map;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.ViewModels;

// A number of the equipment: its own, or the archetype's it gets when it has none.
public sealed class EquipmentStatViewModel : ObservableObject
{
    private readonly EquipmentEditorViewModel _owner;

    public EquipmentStatViewModel(EquipmentEditorViewModel owner, string key, string label)
    {
        _owner = owner;
        Key = key;
        Label = label;
    }

    public string Key { get; }
    public string Label { get; }

    public string? Value
    {
        get => _owner.GetValue(Key);
        set => _owner.SetValue(Key, value);
    }

    // the archetype's, shown in the empty box
    public string Inherited => _owner.InheritedValue(Key);

    public void Refresh() => OnPropertyChanged(string.Empty);
}

// A resource it needs to be built.
public sealed class EquipmentResourceViewModel : ObservableObject
{
    private readonly EquipmentEditorViewModel _owner;

    public EquipmentResourceViewModel(EquipmentEditorViewModel owner, string id)
    {
        _owner = owner;
        Id = id;
        RemoveCommand = new RelayCommand(() => owner.SetResource(Id, null));
    }

    public string Id { get; }
    public RelayCommand RemoveCommand { get; }

    public string? Amount
    {
        get => _owner.Resource(Id);
        set => _owner.SetResource(Id, value);
    }

    public void Refresh() => OnPropertyChanged(nameof(Amount));
}

public sealed partial class EquipmentEditorViewModel : ScriptItemViewModel
{
    private readonly EquipmentType _item;

    public EquipmentEditorViewModel(ModProject project, EquipmentType item)
        : base(project, item, s => s.StartsWith("GFX_", StringComparison.Ordinal) && s.EndsWith("_medium", StringComparison.Ordinal), "GFX_",
            null, "Advanced script",
            "The rest of its block, kept and exported as written: module_slots, default_modules, module_count_limit, can_be_lend_leased and so on.")
    {
        _item = item;
        var all = GameForces.For(project);
        Upgrades = new TechListViewModel("Upgrades", "What the designer can improve, for variants of it and its tiers.",
            () => all.Upgrades.Keys.OrderBy(k => k, StringComparer.Ordinal).Select(k => new SuggestOption(k, all.NameOf(k))).ToList(),
            () => item.Upgrades.Select(u => new TechEntry(u)),
            id => Project.History.Execute(EquipmentType.SetUpgrades(item, item.Upgrades.Append(id).Distinct(), $"Add upgrade {id} to {item.Id}")),
            id => Project.History.Execute(EquipmentType.SetUpgrades(item, item.Upgrades.Where(u => u != id), $"Remove upgrade {id} from {item.Id}")));
        UnlockedBy = new TechListViewModel("Unlocked by", "The technologies that let a country build it. Adding one of the game's changes that technology.",
            () => TechnologiesViewModel.Options(project),
            () => ProjectEquipment.Unlocking(project, item.Id).Select(t => new TechEntry(t)),
            id => ChangeTech(id, true), id => ChangeTech(id, false));
        CanBeProduced = Section("can_be_produced", ScriptRowCatalog.Triggers, "Can be built when", "A country can only produce it while all of these hold.");
        ResourceOptions = BaseGameIndex.For(project).Resources.Select(r => new SuggestOption(r, "")).ToList();
        Refresh();
    }

    protected override IReadOnlyList<string> SpritePrefixes { get; } = new[] { "GFX_" };
    protected override string PictureSuffix => "_medium";

    public bool IsGame => _item.IsGame;
    public bool IsOwn => !_item.IsGame;
    public string GameNote => $"{ProjectEquipment.NameOf(Project, _item.Id)} is one of the game's equipment types. Export writes the game's whole " +
                              $"{GameForces.Base(Project).Equipment(_item.Id)?.File ?? "file"} with it changed, so it clashes with other mods that change that file. Delete puts it back.";

    public override string Id
    {
        get => _item.Id;
        set
        {
            var id = value?.Trim() ?? "";
            if (IsOwn)
                Rename(id, EquipmentViewModel.IdProblem(Project, _item, id), ScriptFieldKind.Equipment);
        }
    }

    public string NamePlaceholder => IsGame ? GameForces.For(Project).NameOf(_item.Id) : "";

    public string ShortName
    {
        get => _item.ShortName;
        set => Apply($"Set short name of {_item.Id}", () => _item.ShortName, x => _item.ShortName = x, value?.Trim() ?? "");
    }

    public string? Year { get => Get("year"); set => Set("year", value); }
    public string? Cost { get => Get("build_cost_ic"); set => Set("build_cost_ic", value); }
    public string? Manpower { get => Get("manpower"); set => Set("manpower", value); }
    public string? Type { get => Get("type"); set => Set("type", value); }
    public string? ProductionTab { get => Get("interface_category"); set => Set("interface_category", value); }

    public bool IsArchetype
    {
        get => GetFlag("is_archetype");
        set => SetFlag("is_archetype", value);
    }

    public bool IsNotArchetype => !IsArchetype;

    public bool CanBeBuilt
    {
        get => Get("is_buildable") != "no";
        set => Set("is_buildable", value ? "" : "no");
    }

    public string? Archetype { get => Get("archetype"); set => Set("archetype", value); }
    public string? Parent { get => Get("parent"); set => Set("parent", value); }

    public string CostHint => InheritedValue("build_cost_ic") is { Length: > 0 } v ? v : "";
    public string YearHint => InheritedValue("year");
    public string TypeHint => InheritedValue("type");

    public string CategoryText => $"{ProjectEquipment.CategoryOf(Project, _item.Id)}" +
                                  (ProjectEquipment.DesignerDlc(Project, _item.Id) is { } dlc ? $" - made in the designer ({dlc}): {ProjectEquipment.Slots(Project, _item.Id).Count} module slots" : "");

    // the lists of the boxes
    private IReadOnlyList<SuggestOption>? _archetypes, _equipment;
    public IReadOnlyList<SuggestOption> ArchetypeOptions => _archetypes ??= EquipmentViewModel.ArchetypeOptions(Project);
    public IReadOnlyList<SuggestOption> EquipmentOptions => _equipment ??= EquipmentViewModel.EquipmentOptions(Project, false);
    public IReadOnlyList<SuggestOption> ResourceOptions { get; }

    public static IReadOnlyList<string> ProductionTabs { get; } = new[]
    {
        "interface_category_land", "interface_category_armor", "interface_category_air",
        "interface_category_capital_ships", "interface_category_screen_ships", "interface_category_other_ships",
    };

    public override string Preview => EquipmentExporter.Preview(_item);

    // ---------------- Stats ----------------

    public ObservableCollection<EquipmentStatViewModel> Stats { get; } = new();

    // the box of a number shows its own value; empty, it has the archetype's
    internal string GetValue(string key) => Get(key);
    internal void SetValue(string key, string? value) => Set(key, value);

    internal string InheritedValue(string key) =>
        ProjectEquipment.Value(Project, _item.Id, key) is { } v && v.From != _item.Id ? v.Value : "";

    private IEnumerable<(string Key, string Label)> ShownStats()
    {
        var category = ProjectEquipment.CategoryOf(Project, _item.Id);
        var land = category is EquipmentCategory.Land or EquipmentCategory.Armour;
        return EquipmentType.Stats
            .Where(s => s.Only is null || s.Only == category || land && s.Only == EquipmentCategory.Land
                        || ProjectEquipment.Value(Project, _item.Id, s.Key) != null)
            .Select(s => (s.Key, s.Label));
    }

    // ---------------- Resources ----------------

    public ObservableCollection<EquipmentResourceViewModel> Resources { get; } = new();
    public bool HasOwnResources => _item.Resources.Count > 0;

    public string InheritedResources
    {
        get
        {
            if (HasOwnResources || ProjectEquipment.ArchetypeOf(Project, _item.Id) is not { } a || a == _item.Id
                || ProjectEquipment.Find(Project, a)?.Body.GetBlock("resources") is not { } block)
                return "";
            var list = block.Entries.Where(e => e.Key != null).Select(e => $"{e.Key} {e.Value}").ToList();
            return list.Count == 0 ? "" : $"None of its own: it needs what {a} does ({string.Join(", ", list)}).";
        }
    }

    internal string Resource(string id) => _item.Resources.FirstOrDefault(r => r.Id == id).Amount ?? "";

    internal void SetResource(string id, string? amount)
    {
        if (amount != null && (amount = amount.Trim()) == Resource(id))
            return;
        if (amount != null && !ScriptFieldRules.IsNumber(amount))
        {
            Refuse($"{id}: '{amount}' is not a number.");
            return;
        }
        Error = null;
        var list = _item.Resources.Where(r => r.Id != id || amount != null)
            .Select(r => r.Id == id ? (r.Id, amount!) : r).ToList();
        Project.History.Execute(EquipmentType.SetResources(_item, list, amount is null ? $"Remove {id} from {_item.Id}" : $"Set {id} of {_item.Id}"));
    }

    // the box adds a resource and empties again
    public string? NewResource
    {
        get => "";
        set
        {
            var id = value?.Trim() ?? "";
            if (id.Length > 0 && Resources.All(r => r.Id != id))
            {
                Error = null;
                Project.History.Execute(EquipmentType.SetResources(_item, _item.Resources.Append((id, "1")), $"Add {id} to {_item.Id}"));
            }
            OnPropertyChanged();
        }
    }

    // ---------------- Lists ----------------

    public TechListViewModel Upgrades { get; }
    public TechListViewModel UnlockedBy { get; }
    public ScriptSectionViewModel CanBeProduced { get; }

    private void ChangeTech(string id, bool add)
    {
        var commands = new List<IEditCommand>();
        if (ProjectTechnologies.ForChange(Project, id, commands) is not { } tech)
        {
            Refuse($"There is no technology {id}.");
            return;
        }
        commands.Add(new ListContentsCommand<string>("", tech.Equipment,
            add ? tech.Equipment.Where(x => x != _item.Id).Append(_item.Id) : tech.Equipment.Where(x => x != _item.Id)));
        Error = null;
        Project.History.Execute(new CompositeCommand(add ? $"Unlock {_item.Id} with {id}" : $"Stop {id} unlocking {_item.Id}", commands));
    }

    // ---------------- The archetype's picture ----------------

    [ObservableProperty] private Bitmap? _inheritedImage;
    [ObservableProperty] private string _inheritedPictureText = "";

    private string? _inheritedLoaded;

    private void LoadInherited()
    {
        var own = Picture ?? "";
        var from = own.Length > 0 ? null : ProjectEquipment.Value(Project, _item.Id, "picture");
        var sprite = from is { } f ? $"GFX_{f.Value}_medium" : "";
        if (sprite == _inheritedLoaded)
            return;
        _inheritedLoaded = sprite;
        var file = sprite.Length == 0 ? null : GameSprites.FileOf(Project.GameInstallFolder, sprite);
        InheritedImage = file is null ? null : SpiritEditorViewModel.ReadImage(file);
        InheritedPictureText = from is { } src ? $"No picture of its own: it shows {src.From}'s ({src.Value})." : "";
    }

    protected override void Refresh()
    {
        var shown = ShownStats().ToList();
        if (!shown.Select(s => s.Key).SequenceEqual(Stats.Select(s => s.Key)))
        {
            Stats.Clear();
            foreach (var (key, label) in shown)
                Stats.Add(new EquipmentStatViewModel(this, key, label));
        }
        foreach (var s in Stats)
            s.Refresh();

        var ids = _item.Resources.Select(r => r.Id).ToList();
        if (!ids.SequenceEqual(Resources.Select(r => r.Id)))
        {
            Resources.Clear();
            foreach (var id in ids)
                Resources.Add(new EquipmentResourceViewModel(this, id));
        }
        foreach (var r in Resources)
            r.Refresh();

        Upgrades.Refresh();
        UnlockedBy.Refresh();
        LoadInherited();
    }
}
