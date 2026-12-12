using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Projects;
using HOI4Builder.Core.Script;

namespace HOI4Builder.App.ViewModels;

// One design in the list of the country's.
public sealed class VariantRow
{
    public VariantRow(ModProject project, EquipmentVariant variant)
    {
        Variant = variant;
        Title = variant.Name.Length > 0 ? variant.Name : "(no name)";
        Subtitle = variant.Type.Length == 0 ? "no equipment"
            : $"{(ProjectEquipment.NameOf(project, variant.Type) is { Length: > 0 } n ? n : variant.Type)}{(variant.Obsolete ? " - obsolete" : "")}";
    }

    public EquipmentVariant Variant { get; }
    public string Title { get; }
    public string Subtitle { get; }
}

// A module slot of the design's equipment, and what is in it.
public sealed class VariantSlotViewModel
{
    private readonly VariantDesignerViewModel _owner;

    public VariantSlotViewModel(VariantDesignerViewModel owner, EquipmentSlot slot, IReadOnlyList<SuggestOption> options, string? module)
    {
        _owner = owner;
        Slot = slot;
        Options = options;
        _selected = Options.FirstOrDefault(o => o.Key == (module ?? (slot.Required ? "" : "empty")));
        Problem = module is { } m && m != "empty" && options.All(o => o.Key != m) ? $"{m} does not fit" : slot.Required && module is null or "empty" ? "must be filled" : "";
    }

    public EquipmentSlot Slot { get; }
    public string Label => (Slot.IsFixed ? Slot.Name["fixed_".Length..] : Slot.Name).Replace('_', ' ') + (Slot.Required ? " *" : "");
    public string Tip => $"{Slot.Name}: {string.Join(", ", Slot.Categories)}{(Slot.Required ? " - must be filled" : "")}";
    public IReadOnlyList<SuggestOption> Options { get; }
    public string Problem { get; }
    public bool HasProblem => Problem.Length > 0;

    private SuggestOption? _selected;

    // what the design has; picking another changes the design
    public SuggestOption? Selected
    {
        get => _selected;
        set
        {
            if (value != null && value.Key != _selected?.Key)
                _owner.SetModule(Slot.Name, value.Key);
            _selected = value;
        }
    }
}

// An upgrade the design's equipment can have, and its level.
public sealed class VariantUpgradeViewModel
{
    private readonly VariantDesignerViewModel _owner;

    public VariantUpgradeViewModel(VariantDesignerViewModel owner, string id, string name, int max, int level)
    {
        _owner = owner;
        Id = id;
        Name = name.Length > 0 ? name : id;
        Max = max;
        _level = level;
    }

    private readonly int _level;

    public string Id { get; }
    public string Name { get; }
    public int Max { get; }
    public string MaxText => Max > 0 ? $"0 to {Max}" : "";

    public string? Level
    {
        get => _level == 0 ? "" : _level.ToString(CultureInfo.InvariantCulture);
        set => _owner.SetUpgrade(Id, value);
    }
}

// The designs a country starts with: create_equipment_variant in its history.
public sealed partial class VariantDesignerViewModel : ViewModelBase
{
    private readonly ModProject _project;

    public VariantDesignerViewModel(ModProject project, CountrySelection selection)
    {
        _project = project;
        Selection = selection;
        selection.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CountrySelection.Selected))
            {
                SelectedIndex = Country?.Variants.Count > 0 ? 0 : -1;
                Sync();
            }
        };
        _selectedIndex = Country?.Variants.Count > 0 ? 0 : -1;
        Sync();
        project.History.Changed += Sync;
    }

    public CountrySelection Selection { get; }
    private Country? Country => Selection.Selected;

    public bool HasCountry => Country != null;
    public bool HasNoCountry => !HasCountry;
    public bool IsGameCountry => Country is { } c && CountryExporter.IsExistingTag(_project, c.Tag);
    public string GameCountryText => $"{Country?.Tag} is one of the game's countries. Its history stays the game's: designs made here are saved with the project but not exported.";

    public ObservableCollection<VariantRow> Rows { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVariant), nameof(HasNoVariant))]
    [NotifyCanExecuteChangedFor(nameof(DuplicateCommand), nameof(DeleteCommand))]
    private int _selectedIndex = -1;

    private EquipmentVariant? Variant => Country is { } c && SelectedIndex >= 0 && SelectedIndex < c.Variants.Count ? c.Variants[SelectedIndex] : null;
    public bool HasVariant => Variant != null;
    public bool HasNoVariant => !HasVariant;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => Error != null;

    [ObservableProperty] private string _newName = "";
    [ObservableProperty] private string? _newType = "";

    partial void OnSelectedIndexChanged(int value)
    {
        if (!_syncing)
            Fill();
    }

    // ---------------- Lists for the boxes ----------------

    private IReadOnlyList<SuggestOption>? _types, _icons;

    // equipment with a designer first
    public IReadOnlyList<SuggestOption> TypeOptions => _types ??= EquipmentViewModel.EquipmentOptions(_project, true)
        .OrderBy(o => ProjectEquipment.IsModular(_project, o.Key) ? 0 : 1).ToList();

    public IReadOnlyList<SuggestOption> IconOptions => _icons ??= GameSprites.All(_project.GameInstallFolder).Keys
        .Where(k => k.EndsWith("_medium", StringComparison.Ordinal)).OrderBy(k => k, StringComparer.Ordinal).Select(k => new SuggestOption(k, "")).ToList();

    // ---------------- Adding and removing ----------------

    private void SetVariants(string description, IEnumerable<EquipmentVariant> variants)
    {
        Error = null;
        if (Country is { } c)
            _project.History.Execute(new ListContentsCommand<EquipmentVariant>(description, c.Variants, variants.ToList()));
    }

    [RelayCommand]
    private void Add()
    {
        if (Country is not { } c)
            return;
        var type = (NewType ?? "").Trim();
        var name = NewName.Trim();
        if (type.Length == 0 || !ProjectEquipment.Exists(_project, type))
        {
            Error = type.Length == 0 ? "Pick the equipment the design is of first." : $"There is no equipment {type}.";
            return;
        }
        if (name.Length == 0)
        {
            Error = "Type the design's name first.";
            return;
        }
        // a working design to start from: the default modules of its type
        var variant = new EquipmentVariant { Type = type, Name = name };
        var slots = ProjectEquipment.Slots(_project, type);
        foreach (var (slot, module) in GameDefaults(type))
            if (slots.Any(s => s.Name == slot))
                variant.Modules.Add(new VariantModule(slot, module));
        SetVariants($"Add design {name} to {c.Tag}", c.Variants.Append(variant));
        NewName = "";
        SelectedIndex = c.Variants.Count - 1;
    }

    private IEnumerable<(string, string)> GameDefaults(string type)
    {
        for (var at = ProjectEquipment.Find(_project, type); at != null;)
        {
            if (at.Body.GetBlock("default_modules") is { } b)
                return b.Entries.Where(e => e is { Key: not null, Value: PdxScalar }).Select(e => (e.Key!, ((PdxScalar)e.Value).Text)).ToList();
            var up = at.Parent ?? (at.IsArchetype ? null : at.Archetype);
            at = up is null || up == at.Id ? null : ProjectEquipment.Find(_project, up);
        }
        return Array.Empty<(string, string)>();
    }

    [RelayCommand(CanExecute = nameof(HasVariant))]
    private void Duplicate()
    {
        if (Country is not { } c || Variant is not { } v)
            return;
        var copy = v.Copy();
        int n = 2;
        while (c.Variants.Any(x => x.Name == $"{v.Name} {n}"))
            n++;
        copy.Name = $"{v.Name} {n}";
        SetVariants($"Copy design {v.Name}", c.Variants.Append(copy));
        SelectedIndex = c.Variants.Count - 1;
    }

    [RelayCommand(CanExecute = nameof(HasVariant))]
    private void Delete()
    {
        if (Country is not { } c || Variant is not { } v)
            return;
        var index = SelectedIndex;
        SetVariants($"Delete design {v.Name}", c.Variants.Where(x => x != v));
        SelectedIndex = Math.Min(index, c.Variants.Count - 1);
    }

    // used by Review validation
    public void Select(string? tag, int index)
    {
        if (tag != null && _project.FindCountry(tag) is { } country)
            Selection.Selected = country;
        if (Country is { } c && index >= 0 && index < c.Variants.Count)
            SelectedIndex = index;
    }

    // ---------------- The design ----------------

    private void Change(string what, Action<EquipmentVariant> change)
    {
        if (Country is not { } c || Variant is not { } v)
            return;
        var copy = v.Copy();
        change(copy);
        var index = SelectedIndex;
        SetVariants($"Set {what} of {v.Name}", c.Variants.Select((x, i) => i == index ? copy : x));
    }

    private void Refuse(string problem)
    {
        Error = problem;
        Dispatcher.UIThread.Post(() => OnPropertyChanged(string.Empty));
    }

    public string Name
    {
        get => Variant?.Name ?? "";
        set
        {
            var name = value?.Trim() ?? "";
            if (Variant is not { } v || name == v.Name)
                return;
            if (name.Length == 0)
                Refuse("A design needs a name.");
            else
                Change("name", x => x.Name = name);
        }
    }

    public string? Type
    {
        get => Variant?.Type ?? "";
        set
        {
            var type = value?.Trim() ?? "";
            if (Variant is not { } v || value is null || type == v.Type)
                return;
            if (!ProjectEquipment.Exists(_project, type))
            {
                Refuse($"There is no equipment {type}.");
                return;
            }
            // modules that fit the new one stay
            var slots = ProjectEquipment.Slots(_project, type).Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
            var upgrades = ProjectEquipment.UpgradesOf(_project, type);
            Change("equipment", x =>
            {
                x.Type = type;
                x.Modules = x.Modules.Where(m => slots.Contains(m.Slot)).ToList();
                x.Upgrades = x.Upgrades.Where(u => upgrades.Contains(u.Id)).ToList();
            });
        }
    }

    public string TypeName => Variant is { } v ? ProjectEquipment.NameOf(_project, v.Type) : "";

    public bool Obsolete
    {
        get => Variant?.Obsolete ?? false;
        set
        {
            if (Variant is { } v && v.Obsolete != value)
                Change("obsolete", x => x.Obsolete = value);
        }
    }

    public bool WithoutTech
    {
        get => Variant?.WithoutTech ?? false;
        set
        {
            if (Variant is { } v && v.WithoutTech != value)
                Change("without the technology", x => x.WithoutTech = value);
        }
    }

    public string? Icon
    {
        get => Variant?.Icon ?? "";
        set
        {
            var icon = value?.Trim() ?? "";
            if (Variant is { } v && value != null && icon != v.Icon)
            {
                if (icon.Contains('"'))
                    Refuse("The icon can't have quotes.");
                else
                    Change("icon", x => x.Icon = icon);
            }
        }
    }

    public string Script
    {
        get => Variant?.Script ?? "";
        set
        {
            var script = value?.Trim() ?? "";
            if (Variant is { } v && script != v.Script)
                Change("script", x => x.Script = script);
        }
    }

    internal void SetModule(string slot, string module)
    {
        if ((Variant?.ModuleIn(slot) ?? "empty") == module)
            return;
        Change($"module in {slot}", x =>
        {
            var at = x.Modules.FindIndex(m => m.Slot == slot);
            if (at >= 0)
                x.Modules[at] = new VariantModule(slot, module);
            else
                x.Modules.Add(new VariantModule(slot, module));
        });
    }

    internal void SetUpgrade(string id, string? text)
    {
        if (text is null || Variant is not { } v)
            return;
        text = text.Trim();
        var level = 0;
        if (text.Length > 0 && !int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out level))
        {
            Refuse($"{id}: '{text}' is not a whole number.");
            return;
        }
        if ((v.Upgrades.FirstOrDefault(u => u.Id == id)?.Level ?? 0) == level)
            return;
        Change($"upgrade {id}", x =>
        {
            x.Upgrades.RemoveAll(u => u.Id == id);
            if (level > 0)
                x.Upgrades.Add(new VariantUpgrade(id, level));
        });
    }

    public ObservableCollection<VariantSlotViewModel> Slots { get; } = new();
    public ObservableCollection<VariantUpgradeViewModel> Upgrades { get; } = new();
    public bool HasSlots => Slots.Count > 0;
    public bool HasUpgrades => Upgrades.Count > 0;

    // the slots that don't fit and what else is wrong
    [ObservableProperty] private string _problems = "";
    [ObservableProperty] private string _conditionText = "";
    [ObservableProperty] private string _techText = "";
    [ObservableProperty] private string _preview = "";

    public bool HasProblems => Problems.Length > 0;

    private void Fill()
    {
        Slots.Clear();
        Upgrades.Clear();
        var v = Variant;
        if (v != null && Country is { } country)
        {
            var all = GameForces.For(_project);
            foreach (var slot in ProjectEquipment.Slots(_project, v.Type))
            {
                var options = ProjectEquipment.ModulesFor(_project, slot).Select(m => new SuggestOption(m, all.NameOf(m))).ToList();
                if (!slot.Required)
                    options.Insert(0, new SuggestOption("empty", "nothing"));
                Slots.Add(new VariantSlotViewModel(this, slot, options, v.ModuleIn(slot.Name)));
            }
            foreach (var id in ProjectEquipment.UpgradesOf(_project, v.Type))
                Upgrades.Add(new VariantUpgradeViewModel(this, id, all.NameOf(id), all.Upgrades.GetValueOrDefault(id),
                    v.Upgrades.FirstOrDefault(u => u.Id == id)?.Level ?? 0));

            var problems = ProjectEquipment.ModuleProblems(_project, v).ToList();
            if (EquipmentExporter.VariantProblem(_project, country, v) is { } p)
                problems.Insert(0, p);
            Problems = string.Join("\n", problems.Select(x => char.ToUpperInvariant(x[0]) + x[1..] + (x.EndsWith('.') ? "" : ".")));
            ConditionText = ProjectEquipment.VariantCondition(_project, v.Type) is { } when
                ? when.Without ? $"Written for players without {when.Dlc}, as the game does for its older designs." : $"Written for players with {when.Dlc}, whose designer it is made in."
                : "Written for every player.";
            var techs = ProjectEquipment.Unlocking(_project, v.Type);
            TechText = techs.Count == 0 ? "No technology unlocks it."
                : $"Unlocked by {string.Join(" or ", techs.Take(3))}{(techs.Count > 3 ? ", ..." : "")}. " +
                  (techs.Any(country.StartingTechnologies.Contains) ? $"{country.Tag} starts with it."
                      : v.WithoutTech ? $"{country.Tag} doesn't start with it; the design is made anyway."
                      : $"{country.Tag} doesn't start with it, so the game won't make this design.");
            var root = new PdxBlock();
            root.Entries.Add(new PdxEntry("create_equipment_variant", v.Build()));
            Preview = PdxWriter.Write(root).TrimEnd('\n');
        }
        else
        {
            Problems = ConditionText = TechText = Preview = "";
        }
        foreach (var name in new[] { nameof(Name), nameof(Type), nameof(TypeName), nameof(Obsolete), nameof(WithoutTech), nameof(Icon), nameof(Script),
                     nameof(HasSlots), nameof(HasUpgrades), nameof(HasProblems), nameof(HasVariant), nameof(HasNoVariant) })
            OnPropertyChanged(name);
    }

    private bool _syncing;

    // the list is made again; clearing it makes the list box let go of the selection, which is put back
    private void Sync()
    {
        _types = null;
        var saved = SelectedIndex;
        _syncing = true;
        Rows.Clear();
        foreach (var v in Country?.Variants ?? new())
            Rows.Add(new VariantRow(_project, v));
        _syncing = false;
        SelectedIndex = Math.Min(saved, Rows.Count - 1);
        foreach (var name in new[] { nameof(HasCountry), nameof(HasNoCountry), nameof(IsGameCountry), nameof(GameCountryText), nameof(TypeOptions), nameof(SelectedIndex) })
            OnPropertyChanged(name);
        Fill();
    }
}
