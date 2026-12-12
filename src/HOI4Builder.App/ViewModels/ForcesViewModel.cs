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

namespace HOI4Builder.App.ViewModels;

// Military & Industry > Starting forces: the selected country's army, navy and air force.
public sealed partial class ForcesViewModel : ViewModelBase
{
    private readonly ModProject _project;
    private bool _placesStale = true;
    private ForcePlaces? _places;

    public ForcesViewModel(ModProject project, CountrySelection selection)
    {
        _project = project;
        Selection = selection;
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

    public CountrySelection Selection { get; }

    // set by the main window: opens the Map Editor at a state, and the province selected there
    public event Action<HealthTarget>? NavigateRequested;
    public Func<int>? MapProvince { get; set; }

    internal ModProject Project => _project;
    internal GameForces Game => GameForces.For(_project);
    internal Country? Country => Selection.Selected;
    internal StartingForces? Forces => Country?.Forces;

    internal ForcePlaces Places
    {
        get
        {
            if (_places is null || _placesStale)
                _places = new ForcePlaces(_project);
            _placesStale = false;
            return _places;
        }
    }

    [ObservableProperty]
    private int _tab;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => Error != null;
    public bool HasCountry => Country != null;
    public bool HasNoCountry => !HasCountry;

    public bool IsSkipped => Country is { } c && ForcesHealth.IsSkipped(_project, c);
    public string SkippedText => $"{Country?.Tag} is one of the game's countries. Its history and army stay the game's: what is set here is saved with the project but not exported.";

    public string Summary
    {
        get
        {
            if (Forces is not { } f)
                return "";
            int divisions = f.Divisions.Sum(d => d.Count), ships = f.Ships.Sum(s => s.Count), planes = f.AirWings.Sum(w => w.Amount);
            long manpower = f.Divisions.Sum(d => (long)d.Count * ManpowerOf(f.Templates.FirstOrDefault(t => t.Name == d.Template)));
            return $"{N(divisions)} divisions ({N(manpower)} manpower), {N(ships)} ships, {N(planes)} planes";
        }
    }

    internal static string N(long n) => n.ToString("N0", CultureInfo.InvariantCulture);

    internal int ManpowerOf(DivisionTemplate? t) => t is null ? 0 : t.All.Sum(s => Game.Unit(s.Type)?.Manpower ?? 0);

    // ---------------- Editing ----------------

    internal void Execute(IEditCommand command)
    {
        Error = null;
        _project.History.Execute(command);
    }

    internal void SetList<T>(string description, List<T> list, IEnumerable<T> contents) =>
        Execute(new ListContentsCommand<T>(description, list, contents));

    internal void Apply<T>(string description, Func<T> get, Action<T> set, T value)
    {
        Error = null;
        if (!EqualityComparer<T>.Default.Equals(get(), value))
            Execute(new PropertyChangeCommand<T>(description, get, set, value));
    }

    internal void Refuse(string problem, Action refresh)
    {
        Error = problem;
        // once the box is done writing
        Dispatcher.UIThread.Post(refresh);
    }

    // ---------------- Lists behind the boxes ----------------

    public IReadOnlyList<SuggestOption> ProvinceOptions { get; private set; } = Array.Empty<SuggestOption>();
    public IReadOnlyList<SuggestOption> BaseOptions { get; private set; } = Array.Empty<SuggestOption>();
    public IReadOnlyList<SuggestOption> WingPlaceOptions { get; private set; } = Array.Empty<SuggestOption>();
    public IReadOnlyList<SuggestOption> TemplateOptions { get; private set; } = Array.Empty<SuggestOption>();
    public IReadOnlyList<SuggestOption> NameGroupOptions { get; private set; } = Array.Empty<SuggestOption>();
    public IReadOnlyList<SuggestOption> ShipTypeOptions { get; private set; } = Array.Empty<SuggestOption>();
    public IReadOnlyList<SuggestOption> PlaneOptions { get; private set; } = Array.Empty<SuggestOption>();

    // the game's hulls for the type, then the mod's own of the same archetypes
    internal IReadOnlyList<SuggestOption> HullOptions(string type)
    {
        var hulls = Game.HullsFor(type);
        var archetypes = hulls.Select(Game.ArchetypeOf).OfType<string>().ToHashSet(StringComparer.Ordinal);
        return hulls.Select(h => new SuggestOption(h, Game.NameOf(h)))
            .Concat(ProjectEquipment.Own(_project).Where(e => archetypes.Contains(e.Archetype))
                .Select(e => new SuggestOption(e.Id, $"{ProjectEquipment.NameOf(_project, e.Id)} - this project")))
            .DistinctBy(o => o.Key).ToList();
    }

    // the designs the country starts with (Equipment page): those of the equipment first
    internal IReadOnlyList<SuggestOption> DesignOptions(string equipment) =>
        (Country?.Variants ?? new()).Where(v => v.Name.Length > 0)
            .OrderBy(v => v.Type == equipment || v.Type == Game.WithDlc(equipment) ? 0 : 1)
            .Select(v => new SuggestOption(v.Name, v.Type)).DistinctBy(o => o.Key).ToList();

    internal string ProvinceName(int province)
    {
        if (province <= 0)
            return "";
        var city = Game.NameOf($"VICTORY_POINTS_{province}");
        var state = Places.StateOf(province)?.Name ?? "not in a state";
        return city.Length > 0 && city != state ? $"{city}, {state}" : state;
    }

    private void RefreshOptions()
    {
        static IReadOnlyList<SuggestOption> Keep(IReadOnlyList<SuggestOption> old, IEnumerable<SuggestOption> now) =>
            now.ToList() is var list && list.SequenceEqual(old) ? old : list;

        var tag = Country?.Tag ?? "";
        // places with a city first
        ProvinceOptions = Keep(ProvinceOptions, Places.ProvincesOf(tag).OrderBy(p => Game.NameOf($"VICTORY_POINTS_{p}").Length > 0 ? 0 : 1)
            .Select(p => new SuggestOption(p.ToString(), ProvinceName(p))));
        BaseOptions = Keep(BaseOptions, Places.ProvincesOf(tag).Where(Places.HasNavalBase).Select(p => new SuggestOption(p.ToString(), ProvinceName(p))));
        var carriers = Forces is { } f ? ForcesExporter.ShipNames(_project, f).Where(s => s.Ship.Type == "carrier").Select(s => new SuggestOption(s.Name, "carrier")) : [];
        WingPlaceOptions = Keep(WingPlaceOptions, Places.StatesOf(tag).Where(s => Places.AirBaseOf(s) > 0)
            .Select(s => new SuggestOption(s.Id.ToString(), $"{s.Name} - air base {Places.AirBaseOf(s)}")).Concat(carriers));
        TemplateOptions = Keep(TemplateOptions, (Forces?.Templates ?? []).Select(t => new SuggestOption(t.Name, "")));
        NameGroupOptions = Keep(NameGroupOptions, Game.NameGroups.OrderBy(g => g.Countries.Contains(tag) ? 0 : g.Countries.Count == 0 ? 1 : 2)
            .Select(g => new SuggestOption(g.Id, g.Name + (g.Countries.Count == 0 || g.Countries.Contains(tag) ? "" : $" - for {string.Join(", ", g.Countries.Take(3))}"))));
        ShipTypeOptions = Keep(ShipTypeOptions, Game.Units.Values.Where(u => u.Kind == UnitKind.Ship && Game.HullsFor(u.Id).Count > 0)
            .Select(u => new SuggestOption(u.Id, u.Name)));
        PlaneOptions = Keep(PlaneOptions, Game.PlaneChoices.Select(p => new SuggestOption(p, Game.NameOf(p)))
            .Concat(ProjectEquipment.Own(_project).Where(e => !e.IsArchetype && ProjectEquipment.CategoryOf(_project, e.Id) == EquipmentCategory.Air)
                .Select(e => new SuggestOption(e.Id, $"{ProjectEquipment.NameOf(_project, e.Id)} - this project"))));
    }

    // ---------------- The map ----------------

    internal void ShowOnMap(int? state)
    {
        if (state is { } id)
            NavigateRequested?.Invoke(new HealthTarget(HealthArea.Map, StateId: id));
        else
            Error = "Pick a place first.";
    }

    internal int? PickedProvince()
    {
        if (MapProvince?.Invoke() is { } p and > 0)
            return p;
        Error = "Select a province on the Map Editor first.";
        return null;
    }

    // ---------------- Templates ----------------

    public ObservableCollection<TemplateRow> Templates { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTemplate))]
    [NotifyCanExecuteChangedFor(nameof(DuplicateTemplateCommand), nameof(DeleteTemplateCommand))]
    private TemplateRow? _selectedTemplate;

    public bool HasTemplate => SelectedTemplate != null;

    [ObservableProperty]
    private string _newTemplate = "";

    private string FreeName(string name)
    {
        if (Forces!.Templates.All(t => t.Name != name))
            return name;
        int n = 2;
        while (Forces.Templates.Any(t => t.Name == $"{name} {n}"))
            n++;
        return $"{name} {n}";
    }

    [RelayCommand]
    private void AddTemplate()
    {
        if (Forces is not { } f)
            return;
        var name = NewTemplate.Trim();
        var t = new DivisionTemplate { Name = FreeName(name.Length > 0 ? name : "Infantry Division") };
        for (int x = 0; x < 2; x++)
            for (int y = 0; y < 3; y++)
                t.Regiments.Add(new UnitSlot("infantry", x, y));
        SetList($"Add template {t.Name}", f.Templates, f.Templates.Append(t));
        NewTemplate = "";
        SelectedTemplate = Templates.FirstOrDefault(r => r.Item == t);
    }

    [RelayCommand(CanExecute = nameof(HasTemplate))]
    private void DuplicateTemplate()
    {
        var copy = SelectedTemplate!.Item.Copy();
        copy.Name = FreeName(copy.Name);
        SetList($"Duplicate template {copy.Name}", Forces!.Templates, Forces.Templates.Append(copy));
        SelectedTemplate = Templates.FirstOrDefault(r => r.Item == copy);
    }

    [RelayCommand(CanExecute = nameof(HasTemplate))]
    private void DeleteTemplate() =>
        SetList($"Delete template {SelectedTemplate!.Name}", Forces!.Templates, Forces.Templates.Where(t => t != SelectedTemplate.Item));

    // ---------------- Divisions ----------------

    public ObservableCollection<DivisionRow> Divisions { get; } = new();

    [ObservableProperty]
    private DivisionRow? _selectedDivision;

    [RelayCommand]
    private void AddDivision()
    {
        if (Forces is not { } f)
            return;
        var d = f.Divisions.LastOrDefault() is { } last
            ? new StartingDivision { Template = last.Template, Province = last.Province, Experience = last.Experience, Equipment = last.Equipment }
            : new StartingDivision { Template = f.Templates.FirstOrDefault()?.Name ?? "", Province = CapitalProvince() };
        SetList("Add divisions", f.Divisions, f.Divisions.Append(d));
    }

    // the most valuable city of the capital state
    private int CapitalProvince()
    {
        if (Country?.CapitalStateId is not { } id || !Places.States.TryGetValue(id, out var state))
            return 0;
        return HOI4Builder.Core.Map.StateDetailsEditing.Effective(_project, state).VictoryPoints.OrderByDescending(v => v.Value).FirstOrDefault()?.Province
            ?? HOI4Builder.Core.Map.StateCatalog.CurrentProvinces(_project, state).FirstOrDefault();
    }

    internal void Delete(StartingDivision d) => SetList("Delete divisions", Forces!.Divisions, Forces.Divisions.Where(x => x != d));

    internal void Duplicate(StartingDivision d)
    {
        var list = Forces!.Divisions.ToList();
        var copy = d.Copy();
        copy.NameOrder = null;
        list.Insert(list.IndexOf(d) + 1, copy);
        SetList("Duplicate divisions", Forces.Divisions, list);
    }

    // ---------------- Navy ----------------

    public ObservableCollection<NavyRow> Navy { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNavyRow))]
    [NotifyCanExecuteChangedFor(nameof(AddTaskForceCommand), nameof(DeleteNavyCommand))]
    private NavyRow? _selectedNavy;

    public bool HasNavyRow => SelectedNavy != null;

    [RelayCommand]
    private void AddFleet()
    {
        if (Forces is not { } f)
            return;
        var fleet = new StartingFleet { Name = $"Fleet {f.Fleets.Count + 1}", NavalBase = int.TryParse(BaseOptions.FirstOrDefault()?.Key, out var p) ? p : 0 };
        fleet.TaskForces.Add(new StartingTaskForce { Name = "Task Force 1" });
        SetList("Add fleet", f.Fleets, f.Fleets.Append(fleet));
        SelectedNavy = Navy.FirstOrDefault(r => r.Force == fleet.TaskForces[0]);
    }

    [RelayCommand(CanExecute = nameof(HasNavyRow))]
    private void AddTaskForce()
    {
        var fleet = SelectedNavy!.Fleet;
        var force = new StartingTaskForce { Name = $"Task Force {fleet.TaskForces.Count + 1}" };
        SetList("Add task force", fleet.TaskForces, fleet.TaskForces.Append(force));
        SelectedNavy = Navy.FirstOrDefault(r => r.Force == force);
    }

    [RelayCommand(CanExecute = nameof(HasNavyRow))]
    private void DeleteNavy()
    {
        var row = SelectedNavy!;
        if (row.Force is { } force)
            SetList($"Delete task force {force.Name}", row.Fleet.TaskForces, row.Fleet.TaskForces.Where(t => t != force));
        else
            SetList($"Delete fleet {row.Fleet.Name}", Forces!.Fleets, Forces.Fleets.Where(f => f != row.Fleet));
    }

    // ---------------- Air ----------------

    public ObservableCollection<WingRow> Wings { get; } = new();

    [RelayCommand]
    private void AddWing()
    {
        if (Forces is not { } f)
            return;
        var wing = f.AirWings.LastOrDefault() is { } last
            ? new StartingAirWing { Location = last.Location, Plane = last.Plane, Design = last.Design, Amount = last.Amount }
            : new StartingAirWing
            {
                Location = WingPlaceOptions.FirstOrDefault()?.Key ?? "",
                Plane = Game.Planes.Contains("small_plane_airframe_0") ? "small_plane_airframe_0" : Game.Planes.FirstOrDefault() ?? "",
            };
        SetList("Add air wing", f.AirWings, f.AirWings.Append(wing));
    }

    internal void Delete(StartingAirWing w) => SetList("Delete air wing", Forces!.AirWings, Forces.AirWings.Where(x => x != w));

    // ---------------- Script ----------------

    public string LandScript { get => Forces?.LandScript ?? ""; set => SetScript("army", f => f.LandScript, (f, x) => f.LandScript = x, value); }
    public string NavalScript { get => Forces?.NavalScript ?? ""; set => SetScript("navy", f => f.NavalScript, (f, x) => f.NavalScript = x, value); }
    public string AirScript { get => Forces?.AirScript ?? ""; set => SetScript("air", f => f.AirScript, (f, x) => f.AirScript = x, value); }

    private void SetScript(string what, Func<StartingForces, string> get, Action<StartingForces, string> set, string? value)
    {
        if (Forces is { } f && value != null)
            Apply($"Set extra {what} script", () => get(f), x => set(f, x), value);
    }

    // only worked out while its tab is open
    public string Preview => Tab == 4 && Country is { } c ? ForcesExporter.Preview(_project, c) : "";

    partial void OnTabChanged(int value) => OnPropertyChanged(nameof(Preview));

    // ---------------- Internals ----------------

    // used by Review validation
    public void Select(ForcesPart part, int index, int group)
    {
        Tab = (int)part;
        if (part == ForcesPart.Templates && Templates.ElementAtOrDefault(index) is { } template)
            SelectedTemplate = template;
        if (part == ForcesPart.Divisions && Divisions.ElementAtOrDefault(index) is { } division)
            SelectedDivision = division;
        if (part == ForcesPart.Navy && Forces?.Fleets.ElementAtOrDefault(index) is { } fleet)
            SelectedNavy = Navy.FirstOrDefault(r => r.Fleet == fleet && r.Force == fleet.TaskForces.ElementAtOrDefault(group));
        if (part == ForcesPart.Air && Wings.ElementAtOrDefault(index) is { } wing)
            SelectedWing = wing;
    }

    [ObservableProperty]
    private WingRow? _selectedWing;

    private void Sync()
    {
        _placesStale = true;
        RefreshOptions();

        var template = SelectedTemplate is null ? 0 : Templates.IndexOf(SelectedTemplate);
        var navy = SelectedNavy is null ? 0 : Navy.IndexOf(SelectedNavy);
        Rebuild(Templates, Forces?.Templates ?? [], r => r.Item, t => new TemplateRow(this, t));
        Rebuild(Divisions, Forces?.Divisions ?? [], r => r.Item, d => new DivisionRow(this, d));
        Rebuild(Wings, Forces?.AirWings ?? [], r => r.Item, w => new WingRow(this, w));
        Rebuild(Navy, (Forces?.Fleets ?? []).SelectMany(f => f.TaskForces.Select(t => (f, t: (StartingTaskForce?)t)).Prepend((f, null))).ToList(),
            r => (r.Fleet, r.Force), x => new NavyRow(this, x.Item1, x.Item2));

        if (SelectedTemplate is null || !Templates.Contains(SelectedTemplate))
            SelectedTemplate = Templates.ElementAtOrDefault(Math.Clamp(template, 0, Math.Max(0, Templates.Count - 1)));
        if (SelectedNavy is null || !Navy.Contains(SelectedNavy))
            SelectedNavy = Navy.ElementAtOrDefault(Math.Clamp(navy, 0, Math.Max(0, Navy.Count - 1)));

        foreach (var row in Templates)
            row.Refresh();
        foreach (var row in Divisions)
            row.Refresh();
        foreach (var row in Wings)
            row.Refresh();
        foreach (var row in Navy)
            row.Refresh();
        OnPropertyChanged(string.Empty);
    }

    // rows are kept by the object they show, so boxes keep the focus
    internal static void Rebuild<TRow, TItem>(ObservableCollection<TRow> rows, IReadOnlyList<TItem> items, Func<TRow, TItem> itemOf, Func<TItem, TRow> make)
        where TItem : notnull
    {
        var same = EqualityComparer<TItem>.Default;
        for (int i = rows.Count - 1; i >= 0; i--)
            if (!items.Contains(itemOf(rows[i])))
                rows.RemoveAt(i);
        for (int i = 0; i < items.Count; i++)
        {
            int at = i;
            while (at < rows.Count && !same.Equals(itemOf(rows[at]), items[i]))
                at++;
            if (at >= rows.Count)
                rows.Insert(i, make(items[i]));
            else if (at != i)
                rows.Move(at, i);
        }
    }
}

// What the rows share: text boxes over numbers, with an undo step for each change.
public abstract class ForcesRow : ObservableObject
{
    protected ForcesRow(ForcesViewModel owner) => Owner = owner;

    public ForcesViewModel Owner { get; }

    public virtual void Refresh() => OnPropertyChanged(string.Empty);

    protected void Set<T>(string what, Func<T> get, Action<T> set, T value) => Owner.Apply($"Set {what}", get, set, value);

    protected void SetText(string what, Func<string> get, Action<string> set, string? value)
    {
        // null is what a box sets while its list changes
        if (value != null)
            Set(what, get, set, value.Trim());
    }

    protected void SetNumber(string what, Func<int> get, Action<int> set, string? value, int min, int max = 100_000)
    {
        if (value is null)
            return;
        if (value.Trim().Length == 0 && min == 0)
            Set(what, get, set, 0);
        else if (int.TryParse(value, out var n) && n >= min && n <= max)
            Set(what, get, set, n);
        else
            Owner.Refuse($"The {what} must be a whole number from {min} to {ForcesViewModel.N(max)}.", Refresh);
    }

    // a fraction shown as a percentage
    protected void SetPercent(string what, Func<double> get, Action<double> set, string? value)
    {
        if (value is null)
            return;
        if (double.TryParse(value.Trim().TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && n is >= 0 and <= 100)
            Set(what, get, set, Math.Round(n / 100, 4));
        else
            Owner.Refuse($"The {what} must be a percentage from 0 to 100.", Refresh);
    }

    protected static string Percent(double value) => (value * 100).ToString("0.##", CultureInfo.InvariantCulture);
}

// ---------------- Templates ----------------

// A place in the template's grid.
public sealed partial class TemplateCell : ObservableObject
{
    public TemplateCell(UnitKind kind, int x, int y)
    {
        Kind = kind;
        X = x;
        Y = y;
    }

    public UnitKind Kind { get; }
    public int X { get; }
    public int Y { get; }

    [ObservableProperty]
    private string _text = "";

    [ObservableProperty]
    private string _tip = "";

    [ObservableProperty]
    private bool _isFilled;

    [ObservableProperty]
    private bool _isSelected;
}

public sealed record UnitChoice(string Id, string Name, string Info);

public sealed partial class TemplateRow : ForcesRow
{
    public TemplateRow(ForcesViewModel owner, DivisionTemplate item) : base(owner)
    {
        Item = item;
        Cells = Grid(UnitKind.Battalion, DivisionTemplate.Columns, DivisionTemplate.Rows);
        RegimentalCells = Grid(UnitKind.RegimentalSupport, DivisionTemplate.Columns, 1);
        SupportCells = Grid(UnitKind.Support, 1, DivisionTemplate.SupportRows);
        _selected = Cells[0];
        Refresh();
    }

    private static List<TemplateCell> Grid(UnitKind kind, int columns, int rows) =>
        Enumerable.Range(0, rows).SelectMany(y => Enumerable.Range(0, columns).Select(x => new TemplateCell(kind, x, y))).ToList();

    public DivisionTemplate Item { get; }
    public IReadOnlyList<TemplateCell> Cells { get; }
    public IReadOnlyList<TemplateCell> RegimentalCells { get; }
    public IReadOnlyList<TemplateCell> SupportCells { get; }

    private TemplateCell _selected;

    public string Name
    {
        get => Item.Name;
        set
        {
            var name = value?.Trim() ?? "";
            if (name == Item.Name)
                return;
            if (name.Length == 0 || Owner.Forces!.Templates.Any(t => t != Item && t.Name == name))
            {
                Owner.Refuse(name.Length == 0 ? "A template needs a name." : $"There already is a template called {name}.", Refresh);
                return;
            }
            // its divisions follow
            var commands = Owner.Forces.Divisions.Where(d => d.Template == Item.Name)
                .Select(d => (IEditCommand)new PropertyChangeCommand<string>("", () => d.Template, x => d.Template = x, name))
                .Append(new PropertyChangeCommand<string>("", () => Item.Name, x => Item.Name = x, name));
            Owner.Execute(new CompositeCommand($"Rename template {Item.Name} to {name}", commands));
        }
    }

    public string NameGroup { get => Item.NameGroup; set => SetText("name group", () => Item.NameGroup, x => Item.NameGroup = x, value); }
    public bool IsLocked { get => Item.IsLocked; set => Set("locked", () => Item.IsLocked, x => Item.IsLocked = x, value); }
    public string Script { get => Item.Script; set => SetText("template script", () => Item.Script, x => Item.Script = x, value); }

    public IReadOnlyList<string> Priorities { get; } = new[] { "Normal", "Low", "Medium", "High" };
    public int PriorityIndex
    {
        get => Item.Priority is { } p and >= 0 and <= 2 ? p + 1 : 0;
        set
        {
            if (value >= 0)
                Set("reinforcement priority", () => Item.Priority, x => Item.Priority = x, value == 0 ? null : value - 1);
        }
    }

    public string Subtitle => $"{Item.Regiments.Count} battalions, {Item.Support.Count + Item.RegimentalSupport.Count} support" +
        (Owner.Forces?.Divisions.Where(d => d.Template == Item.Name).Sum(d => d.Count) is { } n and > 0 ? $", {n} divisions" : "");

    public string Totals
    {
        get
        {
            var units = Item.All.Select(s => Owner.Game.Unit(s.Type)).OfType<UnitType>().ToList();
            var needs = units.SelectMany(u => u.Needs).GroupBy(n => n.Key)
                .Select(g => $"{ForcesViewModel.N(g.Sum(n => n.Value))} {NameOr(g.Key)}");
            return $"Combat width {units.Sum(u => u.Width).ToString("0.##", CultureInfo.InvariantCulture)}, manpower {ForcesViewModel.N(Owner.ManpowerOf(Item))}"
                + (units.Count == 0 ? "" : $"\nEquipment: {string.Join(", ", needs)}");
        }
    }

    private string NameOr(string id) => Owner.Game.NameOf(id) is { Length: > 0 } name ? name : id;

    private List<UnitSlot> ListOf(UnitKind kind) => kind switch
    {
        UnitKind.Support => Item.Support,
        UnitKind.RegimentalSupport => Item.RegimentalSupport,
        _ => Item.Regiments,
    };

    // ---------------- Picking ----------------

    public string ChoiceTitle => _selected.Kind switch
    {
        UnitKind.Support => "Support companies",
        UnitKind.RegimentalSupport => "Regimental support",
        _ => "Battalions",
    };

    private UnitKind? _choiceKind;
    public IReadOnlyList<UnitChoice> Choices { get; private set; } = Array.Empty<UnitChoice>();

    [RelayCommand]
    private void SelectCell(TemplateCell cell)
    {
        _selected = cell;
        Refresh();
    }

    [RelayCommand]
    private void Clear()
    {
        if (At(_selected) is not { } old)
            return;
        var list = ListOf(_selected.Kind);
        var kept = list.Where(s => s != old).ToList();
        // battalions and support companies close the gap, as in the game's designer
        if (_selected.Kind != UnitKind.RegimentalSupport)
            kept = kept.Select(s => s.X == old.X && s.Y > old.Y ? s with { Y = s.Y - 1 } : s).ToList();
        Owner.SetList($"Change template {Item.Name}", list, kept);
    }

    // picking a type in the list puts it in the selected place and moves on to the next
    [RelayCommand]
    private void Pick(UnitChoice value)
    {
        var list = ListOf(_selected.Kind);
        // no gaps: the first free place of the column, unless this one is taken
        var y = At(_selected) != null || _selected.Kind == UnitKind.RegimentalSupport ? _selected.Y
            : Enumerable.Range(0, DivisionTemplate.Rows).First(r => list.All(s => s.X != _selected.X || s.Y != r));
        var cell = AllCells.First(c => c.Kind == _selected.Kind && c.X == _selected.X && c.Y == y);
        _selected = AllCells.FirstOrDefault(c => c.Kind == cell.Kind && (cell.Kind == UnitKind.RegimentalSupport
            ? c.X == cell.X + 1 : c.X == cell.X && c.Y == cell.Y + 1)) ?? cell;
        var now = list.Where(s => s.X != cell.X || s.Y != cell.Y).Append(new UnitSlot(value.Id, cell.X, cell.Y));
        Owner.SetList($"Change template {Item.Name}", list, now);
    }

    private IEnumerable<TemplateCell> AllCells => Cells.Concat(RegimentalCells).Concat(SupportCells);

    private UnitSlot? At(TemplateCell c) => ListOf(c.Kind).FirstOrDefault(s => s.X == c.X && s.Y == c.Y);

    public override void Refresh()
    {
        foreach (var cell in AllCells)
        {
            var slot = At(cell);
            var unit = slot is null ? null : Owner.Game.Unit(slot.Type);
            cell.IsFilled = slot != null;
            cell.Text = slot is null ? "" : unit is { Name.Length: > 0 } ? unit.Name : slot.Type;
            cell.Tip = slot is null ? "Empty: click, then pick a type in the list" : $"{cell.Text} ({slot.Type})";
            cell.IsSelected = cell == _selected;
        }
        if (_choiceKind != _selected.Kind)
        {
            _choiceKind = _selected.Kind;
            Choices = Owner.Game.Units.Values.Where(u => u.Kind == _selected.Kind && !u.IsHq)
                .OrderBy(u => u.NeedsTechnology && ProjectTechnologies.Unlocking(Owner.Project, u.Id).Count == 0 ? 1 : 0).ThenBy(u => u.Name, StringComparer.Ordinal)
                .Select(u => new UnitChoice(u.Id, u.Name.Length > 0 ? u.Name : u.Id,
                    $"{u.Id} - {(u.Width > 0 ? $"width {u.Width.ToString("0.##", CultureInfo.InvariantCulture)}, " : "")}{ForcesViewModel.N(u.Manpower)} men")).ToList();
        }
        base.Refresh();
    }
}

// ---------------- Divisions ----------------

public sealed partial class DivisionRow : ForcesRow
{
    public DivisionRow(ForcesViewModel owner, StartingDivision item) : base(owner) => Item = item;

    public StartingDivision Item { get; }

    public string Template { get => Item.Template; set => SetText("template of divisions", () => Item.Template, x => Item.Template = x, value); }

    public string Province
    {
        get => Item.Province > 0 ? Item.Province.ToString() : "";
        set => SetNumber("province", () => Item.Province, x => Item.Province = x, value, 0);
    }

    public string PlaceName => Owner.ProvinceName(Item.Province);
    public string Count { get => Item.Count.ToString(); set => SetNumber("count", () => Item.Count, x => Item.Count = x, value, 1, 500); }
    public string Name { get => Item.Name; set => SetText("division name", () => Item.Name, x => Item.Name = x, value); }

    public string Order
    {
        get => Item.NameOrder?.ToString() ?? "";
        set
        {
            if (string.IsNullOrWhiteSpace(value))
                Set<int?>("division number", () => Item.NameOrder, x => Item.NameOrder = x, null);
            else if (int.TryParse(value, out var n) && n is > 0 and < 10000)
                Set<int?>("division number", () => Item.NameOrder, x => Item.NameOrder = x, n);
            else
                Owner.Refuse("The division number must be a whole number from 1.", Refresh);
        }
    }

    public string Experience { get => Percent(Item.Experience); set => SetPercent("experience", () => Item.Experience, x => Item.Experience = x, value); }
    public string Equipment { get => Percent(Item.Equipment); set => SetPercent("equipment", () => Item.Equipment, x => Item.Equipment = x, value); }
    public bool HasScript => Item.Script.Length > 0;
    public string Script { get => Item.Script; set => SetText("division script", () => Item.Script, x => Item.Script = x, value); }

    [RelayCommand]
    private void Delete() => Owner.Delete(Item);

    [RelayCommand]
    private void Duplicate() => Owner.Duplicate(Item);

    [RelayCommand]
    private void ShowOnMap() => Owner.ShowOnMap(Owner.Places.StateOf(Item.Province)?.Id);

    [RelayCommand]
    private void TakeFromMap()
    {
        if (Owner.PickedProvince() is { } p)
            Province = p.ToString();
    }
}

// ---------------- Navy ----------------

// A fleet, or one of its task forces under it.
public sealed partial class NavyRow : ForcesRow
{
    public NavyRow(ForcesViewModel owner, StartingFleet fleet, StartingTaskForce? force) : base(owner)
    {
        Fleet = fleet;
        Force = force;
        Refresh();
    }

    public StartingFleet Fleet { get; }
    public StartingTaskForce? Force { get; }
    public bool IsForce => Force != null;
    public Avalonia.Thickness Indent => new(IsForce ? 14 : 0, 0, 0, 0);

    public string Title => Force?.Name ?? Fleet.Name;

    public string Subtitle => Force is { } f ? Ships(f.Ships) : $"{Owner.ProvinceName(Fleet.NavalBase)} - {Ships(Fleet.TaskForces.SelectMany(t => t.Ships))}";

    private static string Ships(IEnumerable<StartingShip> ships) => ships.Sum(s => s.Count) is var n && n == 1 ? "1 ship" : $"{n} ships";

    public string Name
    {
        get => Title;
        set
        {
            if (Force is { } f)
                SetText("task force name", () => f.Name, x => f.Name = x, value);
            else
                SetText("fleet name", () => Fleet.Name, x => Fleet.Name = x, value);
        }
    }

    public string PlaceLabel => IsForce ? "Location" : "Naval base";
    public string PlaceHint => IsForce ? "Empty: at the fleet's base." : "";

    public string Place
    {
        get => (Force?.Location ?? Fleet.NavalBase) is var p and > 0 ? p.ToString() : "";
        set
        {
            if (Force is { } f)
                SetNumber("location", () => f.Location, x => f.Location = x, value, 0);
            else
                SetNumber("naval base", () => Fleet.NavalBase, x => Fleet.NavalBase = x, value, 0);
        }
    }

    public string PlaceName => Owner.ProvinceName(Force is { Location: > 0 } f ? f.Location : Fleet.NavalBase);

    public string Script
    {
        get => Force?.Script ?? Fleet.Script;
        set
        {
            if (Force is { } f)
                SetText("task force script", () => f.Script, x => f.Script = x, value);
            else
                SetText("fleet script", () => Fleet.Script, x => Fleet.Script = x, value);
        }
    }

    public ObservableCollection<ShipRow> Rows { get; } = new();

    [RelayCommand]
    private void AddShip()
    {
        if (Force is not { } f)
            return;
        var ship = f.Ships.LastOrDefault()?.Copy() ?? new StartingShip { Hull = Owner.Game.HullsFor("destroyer").FirstOrDefault() ?? "" };
        ship.Name = "";
        ship.Count = 1;
        ship.Pride = false;
        Owner.SetList("Add ship", f.Ships, f.Ships.Append(ship));
    }

    [RelayCommand]
    private void ShowOnMap() => Owner.ShowOnMap(Owner.Places.StateOf(Force is { Location: > 0 } f ? f.Location : Fleet.NavalBase)?.Id);

    internal void Delete(StartingShip ship) => Owner.SetList("Delete ship", Force!.Ships, Force.Ships.Where(s => s != ship));

    public override void Refresh()
    {
        ForcesViewModel.Rebuild(Rows, Force?.Ships ?? [], r => r.Item, s => new ShipRow(Owner, this, s));
        foreach (var row in Rows)
            row.Refresh();
        base.Refresh();
    }
}

public sealed partial class ShipRow : ForcesRow
{
    private readonly NavyRow _force;

    public ShipRow(ForcesViewModel owner, NavyRow force, StartingShip item) : base(owner)
    {
        _force = force;
        Item = item;
    }

    public StartingShip Item { get; }

    public string Name { get => Item.Name; set => SetText("ship name", () => Item.Name, x => Item.Name = x, value); }

    // a hull of the new type comes with it
    public string Type
    {
        get => Item.Type;
        set
        {
            var type = value?.Trim() ?? "";
            if (type.Length == 0 || type == Item.Type)
                return;
            var hulls = Owner.Game.HullsFor(type);
            var hull = hulls.Count == 0 || hulls.Contains(Item.Hull) ? Item.Hull : hulls[0];
            Owner.Execute(new CompositeCommand("Set ship type", new IEditCommand[]
            {
                new PropertyChangeCommand<string>("", () => Item.Type, x => Item.Type = x, type),
                new PropertyChangeCommand<string>("", () => Item.Hull, x => Item.Hull = x, hull),
            }));
        }
    }

    public string Hull { get => Item.Hull; set => SetText("hull", () => Item.Hull, x => Item.Hull = x, value); }
    public string HullName => Owner.Game.NameOf(Item.Hull);
    public string Design { get => Item.Design; set => SetText("ship design", () => Item.Design, x => Item.Design = x, value); }
    public IReadOnlyList<SuggestOption> DesignOptions => Owner.DesignOptions(Item.Hull);
    public string Script { get => Item.Script; set => SetText("ship script", () => Item.Script, x => Item.Script = x, value); }
    public bool HasScript => Item.Script.Length > 0;
    public string Count { get => Item.Count.ToString(); set => SetNumber("count", () => Item.Count, x => Item.Count = x, value, 1, 500); }
    public string Experience { get => Percent(Item.Experience); set => SetPercent("experience", () => Item.Experience, x => Item.Experience = x, value); }

    public bool Pride { get => Item.Pride; set => Set("pride of the fleet", () => Item.Pride, x => Item.Pride = x, value); }

    private (string Type, IReadOnlyList<SuggestOption> List)? _hulls;
    public IReadOnlyList<SuggestOption> HullOptions
    {
        get
        {
            if (_hulls is not { } h || h.Type != Item.Type)
                _hulls = h = (Item.Type, Owner.HullOptions(Item.Type));
            return h.List;
        }
    }

    [RelayCommand]
    private void Delete() => _force.Delete(Item);
}

// ---------------- Air ----------------

public sealed partial class WingRow : ForcesRow
{
    public WingRow(ForcesViewModel owner, StartingAirWing item) : base(owner) => Item = item;

    public StartingAirWing Item { get; }

    public string Location { get => Item.Location; set => SetText("air wing location", () => Item.Location, x => Item.Location = x, value); }

    public string PlaceName => Item.StateId is { } id
        ? Owner.Places.States.TryGetValue(id, out var s) ? $"{s.Name}, air base {Owner.Places.AirBaseOf(s)}" : "no such state"
        : Item.Location.Length > 0 ? "carrier" : "";

    public string Plane { get => Item.Plane; set => SetText("plane", () => Item.Plane, x => Item.Plane = x, value); }
    public string PlaneName => Owner.Game.NameOf(Item.Plane);
    public string Design { get => Item.Design; set => SetText("plane design", () => Item.Design, x => Item.Design = x, value); }
    public IReadOnlyList<SuggestOption> DesignOptions => Owner.DesignOptions(Item.Plane);
    public string Script { get => Item.Script; set => SetText("air wing script", () => Item.Script, x => Item.Script = x, value); }
    public bool HasScript => Item.Script.Length > 0;
    public string Amount { get => Item.Amount.ToString(); set => SetNumber("amount", () => Item.Amount, x => Item.Amount = x, value, 1, 10000); }
    public string Name { get => Item.Name; set => SetText("air wing name", () => Item.Name, x => Item.Name = x, value); }

    [RelayCommand]
    private void Delete() => Owner.Delete(Item);

    [RelayCommand]
    private void ShowOnMap() => Owner.ShowOnMap(Item.StateId);
}
