using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.ViewModels;

// One row of the list: a balance of power, or one of its sides or ranges under it. Kept by
// reference, refreshed after edits.
public sealed class BalanceRow : ObservableObject
{
    public BalanceRow(BalanceOfPower balance, ScriptItem item)
    {
        Balance = balance;
        Item = item;
    }

    public BalanceOfPower Balance { get; }
    public ScriptItem Item { get; }

    public BalanceSide? Side => Item as BalanceSide ?? (Item is BalanceRange r ? Balance.SideOf(r) : null);

    public Avalonia.Thickness Indent => new(Item is BalanceOfPower ? 0 : Item is BalanceSide || Side is null ? 14 : 28, 0, 0, 0);

    public string Title => Item.Name.Length > 0 ? Item.Name : Item.Id;

    public string Subtitle => Item switch
    {
        BalanceSide side => ProjectBalances.PlaceOf(Balance, side) switch
        {
            ProjectBalances.Place.Left => "left side",
            ProjectBalances.Place.Right => "right side",
            _ => "not a side at the start",
        },
        BalanceRange range => $"{ItemScript.GetField(range, "min")} to {ItemScript.GetField(range, "max")}" + (Side is null ? " - neither side" : ""),
        _ => $"{Balance.Id} - {(Balance.CountryTag.Length == 0 ? "no country" : Balance.CountryTag)}",
    };

    public void Refresh() => OnPropertyChanged(string.Empty);
}

// A range as the bar draws it.
public sealed record BarSegment(BalanceRange Range, double Min, double Max, string Name, int Side, bool IsSelected);

// Politics > Balance of power: the project's balances, their sides and ranges.
public sealed partial class BalancesViewModel : ViewModelBase
{
    private readonly ModProject _project;
    private readonly CountrySelection _selection;

    public BalancesViewModel(ModProject project, CountrySelection selection)
    {
        _project = project;
        _selection = selection;
        Sync();
        project.History.Changed += Sync;
        selection.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(CountrySelection.Selected))
                return;
            Error = null;
            Sync();
        };
    }

    public CountrySelection Selection => _selection;

    public ObservableCollection<BalanceRow> Rows { get; } = new();

    // off: the selected country's balances and those of no country; on: every balance in the project
    [ObservableProperty]
    private bool _showAll;

    partial void OnShowAllChanged(bool value) => Sync();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasItem), nameof(HasNoItem))]
    [NotifyCanExecuteChangedFor(nameof(AddSideCommand), nameof(AddRangeCommand), nameof(DuplicateCommand), nameof(DeleteCommand))]
    private BalanceRow? _selectedRow;

    public bool HasItem => SelectedRow != null;
    public bool HasNoItem => !HasItem;

    [ObservableProperty]
    private ScriptItemViewModel? _editor;

    // the open tab, kept while moving between ranges
    [ObservableProperty]
    private int _balanceTab;

    [ObservableProperty]
    private int _rangeTab;

    [ObservableProperty]
    private string _newName = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => Error != null;

    public string CountText => Rows.Count(r => r.Item is BalanceOfPower) is var n && n == 1 ? "1 balance of power" : $"{n} balances of power";

    // ---------------- The bar ----------------

    [ObservableProperty]
    private IReadOnlyList<BarSegment> _segments = Array.Empty<BarSegment>();

    [ObservableProperty]
    private double? _startValue;

    [ObservableProperty]
    private string _leftName = "";

    [ObservableProperty]
    private string _rightName = "";

    [ObservableProperty]
    private string _barNote = "";

    public Bitmap? LeftIcon => Icon(_shownLeft);
    public Bitmap? RightIcon => Icon(_shownRight);

    private BalanceSide? _shownLeft, _shownRight;
    private readonly Dictionary<string, Bitmap?> _icons = new();

    private Bitmap? Icon(BalanceSide? side)
    {
        if (side is null)
            return null;
        var file = side.Image.Length > 0 ? side.Image : GameSprites.FileOf(_project.GameInstallFolder, ItemScript.GetField(side, "icon"));
        if (file is null || !File.Exists(file))
            return null;
        if (!_icons.TryGetValue(file, out var image))
            _icons[file] = image = SpiritEditorViewModel.ReadImage(file);
        return image;
    }

    private static string NameOf(ScriptItem? item, string none) => item is null ? none : item.Name.Length > 0 ? item.Name : item.Id;

    private void RefreshBar()
    {
        if (SelectedRow is not { } row)
        {
            Segments = Array.Empty<BarSegment>();
            return;
        }
        var balance = row.Balance;
        var ranges = ProjectBalances.Together(balance, row.Side);
        _shownLeft = balance.Left;
        _shownRight = balance.Right;
        if (row.Side is { } side && side != _shownLeft && side != _shownRight)
        {
            if (side.Ranges.Sum(r => (r.Min ?? 0) + (r.Max ?? 0)) < 0)
                _shownLeft = side;
            else
                _shownRight = side;
        }

        var segments = ProjectBalances.Limits(ranges).Select(x => new BarSegment(x.Range, x.Min, x.Max, NameOf(x.Range, ""),
            balance.SideOf(x.Range) is not { } s ? 0 : s == _shownLeft ? -1 : 1, x.Range == row.Item)).ToList();
        if (!segments.SequenceEqual(Segments))
            Segments = segments;
        StartValue = ProjectBalances.Number(ItemScript.GetField(balance, "initial_value"));
        LeftName = NameOf(_shownLeft, "No left side");
        RightName = NameOf(_shownRight, "No right side");
        var gaps = ProjectBalances.Gaps(ranges);
        BarNote = gaps.Count == 0 ? "" : "No range covers " + string.Join(", ", gaps.Select(g => $"{ProjectBalances.Text(g.Min)} to {ProjectBalances.Text(g.Max)}")) + ".";
        OnPropertyChanged(nameof(LeftIcon));
        OnPropertyChanged(nameof(RightIcon));
    }

    [RelayCommand]
    private void ShowRange(BalanceRange range)
    {
        if (Rows.FirstOrDefault(r => r.Item == range) is { } row)
            SelectedRow = row;
    }

    // ---------------- Adding and removing ----------------

    private string? TakeName()
    {
        var name = NewName.Trim();
        Error = name.Length == 0 ? "Type a name first." : null;
        return name.Length == 0 ? null : name;
    }

    private void SelectItem(ScriptItem item)
    {
        if (Rows.FirstOrDefault(r => r.Item == item) is { } row)
            SelectedRow = row;
    }

    private void SetBalances(string description, IEnumerable<BalanceOfPower> balances) =>
        _project.History.Execute(new ListContentsCommand<BalanceOfPower>(description, _project.Balances, balances));

    private void Insert(BalanceOfPower balance)
    {
        SetBalances($"Add balance of power {balance.Id}", _project.Balances.Append(balance));
        SelectItem(balance);
    }

    [RelayCommand]
    private void AddBalance()
    {
        if (TakeName() is not { } name)
            return;
        NewName = "";
        Insert(ProjectBalances.Create(_project, _selection.Selected?.Tag ?? "", name));
    }

    [RelayCommand(CanExecute = nameof(HasItem))]
    private void AddSide()
    {
        if (SelectedRow?.Balance is not { } balance || TakeName() is not { } name)
            return;
        NewName = "";
        var side = new BalanceSide { Id = ProjectBalances.FreeId(_project, NationalSpirit.SuggestId(balance.Id, name)), Name = name };
        _project.History.Execute(new ListContentsCommand<BalanceSide>($"Add side {side.Id}", balance.Sides, balance.Sides.Append(side)));
        SelectItem(side);
    }

    [RelayCommand(CanExecute = nameof(HasItem))]
    private void AddRange()
    {
        if (SelectedRow is not { } row || TakeName() is not { } name)
            return;
        NewName = "";
        var (range, command) = ProjectBalances.AddRange(_project, row.Balance, row.Side, row.Item as BalanceRange, name);
        _project.History.Execute(command);
        SelectItem(range);
    }

    [RelayCommand(CanExecute = nameof(HasItem))]
    private void Duplicate()
    {
        if (SelectedRow is not { } row)
            return;
        Error = null;
        switch (row.Item)
        {
            case BalanceOfPower balance:
                Insert(ProjectBalances.Duplicate(_project, balance));
                break;
            case BalanceSide side:
                var copy = side.Copy();
                var taken = new HashSet<string>();
                foreach (var item in copy.Ranges.Prepend<ScriptItem>(copy))
                    taken.Add(item.Id = ProjectBalances.FreeId(_project, item.Id, taken));
                _project.History.Execute(new ListContentsCommand<BalanceSide>($"Add side {copy.Id}", row.Balance.Sides, row.Balance.Sides.Append(copy)));
                SelectItem(copy);
                break;
            case BalanceRange range:
                var other = range.Copy();
                other.Id = ProjectBalances.FreeId(_project, range.Id);
                var list = row.Balance.ListOf(range);
                var contents = list.ToList();
                contents.Insert(contents.IndexOf(range) + 1, other);
                _project.History.Execute(new ListContentsCommand<BalanceRange>($"Add range {other.Id}", list, contents));
                SelectItem(other);
                break;
        }
    }

    [RelayCommand(CanExecute = nameof(HasItem))]
    private void Delete()
    {
        if (SelectedRow is not { } row)
            return;
        Error = null;
        switch (row.Item)
        {
            case BalanceOfPower balance:
                SetBalances($"Delete balance of power {balance.Id}", _project.Balances.Where(b => b != balance));
                break;
            case BalanceSide side:
                _project.History.Execute(new ListContentsCommand<BalanceSide>($"Delete side {side.Id}", row.Balance.Sides, row.Balance.Sides.Where(s => s != side)));
                break;
            case BalanceRange range:
                var list = row.Balance.ListOf(range);
                _project.History.Execute(new ListContentsCommand<BalanceRange>($"Delete range {range.Id}", list, list.Where(r => r != range)));
                break;
        }
    }

    // used by Review validation too
    public void Select(string? balanceId, string? partId)
    {
        if (!ShowAll && Rows.All(r => r.Balance.Id != balanceId) && _project.Balances.Any(b => b.Id == balanceId))
            ShowAll = true;
        var row = Rows.FirstOrDefault(r => r.Balance.Id == balanceId && r.Item.Id == (partId ?? balanceId))
            ?? Rows.FirstOrDefault(r => r.Balance.Id == balanceId);
        if (row != null)
            SelectedRow = row;
    }

    // ---------------- Internals ----------------

    partial void OnSelectedRowChanged(BalanceRow? value)
    {
        RefreshBar();
        if (value != null && Editor?.Item == value.Item)
            return;
        Editor?.Dispose();
        Editor = value?.Item switch
        {
            BalanceOfPower balance => new BalanceEditorViewModel(_project, balance),
            BalanceSide side => new BalanceSideEditorViewModel(_project, value.Balance, side),
            BalanceRange range => new BalanceRangeEditorViewModel(_project, value.Balance, range),
            _ => null,
        };
    }

    // a balance of a country the project doesn't have is always listed, so that it can't be lost
    private bool IsListed(BalanceOfPower b) => ShowAll || _selection.Selected is null || b.CountryTag.Length == 0
        || b.CountryTag == _selection.Selected.Tag || _project.FindCountry(b.CountryTag) is null;

    private static IEnumerable<ScriptItem> InOrder(BalanceOfPower balance)
    {
        static IEnumerable<BalanceRange> Sorted(IEnumerable<BalanceRange> ranges) => ranges.OrderBy(r => r.Min ?? 2);
        BalanceSide? left = balance.Left, right = balance.Right == balance.Left ? null : balance.Right;

        yield return balance;
        foreach (var side in new[] { left, null, right }.Concat(balance.Sides.Where(s => s != left && s != right)).Select((s, i) => (Side: s, Index: i)))
        {
            if (side.Side is { } s)
            {
                yield return s;
                foreach (var range in Sorted(s.Ranges))
                    yield return range;
            }
            else if (side.Index == 1)
                foreach (var range in Sorted(balance.Middle))
                    yield return range;
        }
    }

    private void Sync()
    {
        var wanted = _project.Balances.Where(IsListed).SelectMany(b => InOrder(b).Select(i => (Balance: b, Item: i))).ToList();
        var old = Rows.ToDictionary(r => r.Item);
        var index = SelectedRow is { } s ? Rows.IndexOf(s) : 0;
        var selectedItem = SelectedRow?.Item;

        var rows = wanted.Select(w => old.TryGetValue(w.Item, out var r) && r.Balance == w.Balance ? r : new BalanceRow(w.Balance, w.Item)).ToList();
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
        RefreshBar();
    }
}

public sealed partial class BalanceEditorViewModel : ScriptItemViewModel
{
    private readonly BalanceOfPower _b;

    public BalanceEditorViewModel(ModProject project, BalanceOfPower balance) : base(project, balance, _ => false) => _b = balance;

    protected override IReadOnlyList<string> SpritePrefixes { get; } = Array.Empty<string>();

    internal static string? IdProblem(ModProject project, ScriptItem item, string id) =>
        id == item.Id ? null
        : !GameLists.IsScriptId(id) ? "The id may only use letters, digits, underscores, dots and dashes."
        : ProjectBalances.Items(project).Any(i => i != item && i.Id == id) ? $"{id} is already used in the project."
        : ProjectBalances.IsTaken(project, id) ? $"The game already uses {id}." : null;

    public override string Id
    {
        get => _b.Id;
        set
        {
            var id = value?.Trim() ?? "";
            Rename(id, IdProblem(Project, _b, id), ScriptFieldKind.Balance);
        }
    }

    public IReadOnlyList<SuggestOption> Countries => Options.For(ScriptFieldKind.Country);

    public string? Country
    {
        get => _b.CountryTag;
        set
        {
            if (value is null)
                return;
            var tag = value.Trim().ToUpperInvariant();
            if (tag.Length > 0 && Project.FindCountry(tag) is null && CountryTagRules.Validate(tag) is { } problem)
                Refuse(problem);
            else
                Apply($"Set country of {_b.Id}", () => _b.CountryTag, x => _b.CountryTag = x, tag);
        }
    }

    public bool StartsActive
    {
        get => _b.StartsActive;
        set => Apply($"Set whether {_b.Id} is there from the start", () => _b.StartsActive, x => _b.StartsActive = x, value);
    }

    public string? InitialValue
    {
        get => Get("initial_value");
        set
        {
            if (value != null && ProjectBalances.Number(value.Trim()) is < -1 or > 1)
                Refuse("Starting value: it must be from -1 to 1.");
            else
                Set("initial_value", value);
        }
    }

    // ---------------- Decision category ----------------

    public IReadOnlyList<SuggestOption> Categories => Options.For(ScriptFieldKind.DecisionCategory);

    public string? Category { get => Get("decision_category"); set => Set("decision_category", value); }

    private DecisionCategory? OwnCategory => Project.DecisionCategories.FirstOrDefault(c => c.Id == Category);

    // where its category can be edited, when the project has it
    public HealthTarget? CategoryTarget => OwnCategory is { } c ? ScriptReferences.TargetOf(c) : null;
    public bool HasOwnCategory => OwnCategory != null;
    public bool HasNoOwnCategory => !HasOwnCategory;

    [RelayCommand]
    private void NewCategory()
    {
        var game = GameScriptLists.For(Project.GameInstallFolder);
        bool Taken(string x) => game.Decisions.ContainsKey(x) || game.DecisionCategories.Contains(x)
            || Project.DecisionCategories.Any(c => c.Id == x || c.Decisions.Any(d => d.Id == x));
        var id = _b.Id + "_category";
        for (int n = 2; Taken(id); n++)
            id = $"{_b.Id}_category_{n}";

        var category = new DecisionCategory { Id = id, Name = _b.Name };
        if (_b.CountryTag.Length > 0)
            category.Body.AddBlock("allowed").Add("original_tag", _b.CountryTag);
        category.Body.AddBlock("visible").AddBlock("has_power_balance").Add("id", _b.Id);
        var description = $"Add decision category {id}";
        Error = null;
        Project.History.Execute(new CompositeCommand(description, new[]
        {
            new ListContentsCommand<DecisionCategory>(description, Project.DecisionCategories, Project.DecisionCategories.Append(category)),
            ItemScript.SetField(_b, "decision_category", id, description),
        }));
    }

    public override string Preview => BalanceExporter.Preview(_b);
}

public sealed class BalanceSideEditorViewModel : ScriptItemViewModel
{
    private static readonly string[] PlaceNames = { "Left side", "Right side", "Neither, at the start" };
    private readonly BalanceOfPower _b;
    private readonly BalanceSide _side;

    public BalanceSideEditorViewModel(ModProject project, BalanceOfPower balance, BalanceSide side)
        : base(project, side, s => s.StartsWith("GFX_bop_", StringComparison.Ordinal) && s.EndsWith("_side", StringComparison.Ordinal))
    {
        _b = balance;
        _side = side;
    }

    protected override IReadOnlyList<string> SpritePrefixes { get; } = new[] { "" };

    public override string Id
    {
        get => _side.Id;
        set
        {
            var id = value?.Trim() ?? "";
            Rename(id, BalanceEditorViewModel.IdProblem(Project, _side, id), ScriptFieldKind.BalanceSide);
        }
    }

    public IReadOnlyList<string> Places => PlaceNames;

    public string? Place
    {
        get => PlaceNames[(int)ProjectBalances.PlaceOf(_b, _side)];
        set
        {
            if (value is null || value == Place)
                return;
            Error = null;
            Project.History.Execute(ProjectBalances.SetPlace(_b, _side, (ProjectBalances.Place)Array.IndexOf(PlaceNames, value)));
        }
    }

    public override string Preview => BalanceExporter.Preview(_side);
}

public sealed class BalanceRangeEditorViewModel : ScriptItemViewModel
{
    private const string Neither = "Neither side";
    private readonly BalanceOfPower _b;
    private readonly BalanceRange _range;

    public BalanceRangeEditorViewModel(ModProject project, BalanceOfPower balance, BalanceRange range) : base(project, range, _ => false)
    {
        _b = balance;
        _range = range;
        Modifier = Section("modifier", ScriptRowCatalog.Modifiers, "Modifiers", "Apply while the value is in this range. 0.1 is +10% for percentage modifiers.");
        OnActivate = Section("on_activate", ScriptRowCatalog.Effects, "When it begins", "What happens when the value enters this range.");
        OnDeactivate = Section("on_deactivate", ScriptRowCatalog.Effects, "When it ends", "What happens when the value leaves this range.");
        Owners = new ObservableCollection<string>(OwnerNames());
    }

    protected override IReadOnlyList<string> SpritePrefixes { get; } = Array.Empty<string>();

    public ScriptSectionViewModel Modifier { get; }
    public ScriptSectionViewModel OnActivate { get; }
    public ScriptSectionViewModel OnDeactivate { get; }

    public override string Id
    {
        get => _range.Id;
        set
        {
            var id = value?.Trim() ?? "";
            Rename(id, BalanceEditorViewModel.IdProblem(Project, _range, id), ScriptFieldKind.BalanceRange);
        }
    }

    public string? Min { get => Get("min"); set => SetLimit("min", value); }
    public string? Max { get => Get("max"); set => SetLimit("max", value); }

    private void SetLimit(string key, string? value)
    {
        value = value?.Trim();
        if (value is null || value == Get(key))
            return;
        var field = _range.Fields.First(f => f.Key == key);
        if (ScriptFieldRules.Problem(field, value) is { } problem)
            Refuse($"{field.Label}: {problem}.");
        else if (ProjectBalances.Number(value) is not { } number || number is < -1 or > 1)
            Refuse($"{field.Label}: it must be a number from -1 to 1.");
        else if (key == "min" ? number >= _range.Max : number <= _range.Min)
            Refuse("A range has to end after it begins.");
        else
        {
            Error = null;
            Project.History.Execute(ProjectBalances.SetLimit(_b, _range, key, value));
        }
    }

    // ---------------- Side ----------------

    public ObservableCollection<string> Owners { get; }

    private IEnumerable<string> OwnerNames() => _b.Sides.Select(s => s.Id).Prepend(Neither);

    public string? Owner
    {
        get => _b.SideOf(_range)?.Id ?? Neither;
        set
        {
            if (value is null || value == Owner)
                return;
            var from = _b.ListOf(_range);
            var to = value == Neither ? _b.Middle : _b.Sides.FirstOrDefault(s => s.Id == value)?.Ranges;
            if (to is null || to == from)
                return;
            var description = $"Move {_range.Id} to {value}";
            Project.History.Execute(new CompositeCommand(description, new IEditCommand[]
            {
                new ListContentsCommand<BalanceRange>(description, from, from.Where(r => r != _range)),
                new ListContentsCommand<BalanceRange>(description, to, to.Append(_range)),
            }));
        }
    }

    protected override void Refresh()
    {
        var wanted = OwnerNames().ToList();
        if (Owners.SequenceEqual(wanted))
            return;
        Owners.Clear();
        foreach (var name in wanted)
            Owners.Add(name);
    }

    public override string Preview => BalanceExporter.Preview(_range);
}
