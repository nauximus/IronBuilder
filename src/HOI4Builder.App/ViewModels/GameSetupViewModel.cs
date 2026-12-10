using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Projects;
using HOI4Builder.Core.Script;

namespace HOI4Builder.App.ViewModels;

public sealed class ScenarioRow : ObservableObject
{
    public ScenarioRow(Scenario scenario) => Scenario = scenario;

    public Scenario Scenario { get; }
    public string Title => Scenario.Name.Length > 0 ? Scenario.Name : Scenario.Id;
    public string Subtitle => $"{Scenario.Date} - {Scenario.Countries.Count} featured{(Scenario.IsDefault ? " - default" : "")}";

    public void Refresh() => OnPropertyChanged(string.Empty);
}

// What a new scenario starts as: blank, or a copy of one of the game's.
public sealed record ScenarioSource(string Name, GameScenario? Game)
{
    public override string ToString() => Name;
}

// World Setup > Game setup.
public sealed partial class GameSetupViewModel : ViewModelBase
{
    private readonly ModProject _project;

    public GameSetupViewModel(ModProject project)
    {
        _project = project;
        _newSource = new ScenarioSource("Blank", null);
        Sync();
        project.History.Changed += Sync;
    }

    public ObservableCollection<ScenarioRow> Rows { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasScenario), nameof(HasNoScenario))]
    [NotifyCanExecuteChangedFor(nameof(DuplicateCommand), nameof(DeleteCommand), nameof(MoveUpCommand), nameof(MoveDownCommand))]
    private ScenarioRow? _selectedRow;

    public bool HasScenario => SelectedRow != null;
    public bool HasNoScenario => !HasScenario;

    [ObservableProperty]
    private ScenarioEditorViewModel? _editor;

    [ObservableProperty]
    private int _tab;

    [ObservableProperty]
    private string _newName = "";

    [ObservableProperty]
    private ScenarioSource _newSource;

    private string? _sourcesFrom;
    private IReadOnlyList<ScenarioSource> _sources = Array.Empty<ScenarioSource>();

    public IReadOnlyList<ScenarioSource> Sources
    {
        get
        {
            var from = _project.GameInstallFolder ?? "";
            if (from == _sourcesFrom)
                return _sources;
            _sourcesFrom = from;
            _sources = GameScenarios.All(_project)
                .Select(s => new ScenarioSource($"Copy of {s.Id} ({s.Date.Split('.')[0]})", s))
                .Prepend(new ScenarioSource("Blank", null)).ToList();
            NewSource = _sources[0];
            return _sources;
        }
    }

    public bool HideGame
    {
        get => _project.HideGameScenarios;
        set
        {
            if (value != _project.HideGameScenarios)
                _project.History.Execute(new PropertyChangeCommand<bool>(value ? "Hide the game's scenarios" : "Keep the game's scenarios",
                    () => _project.HideGameScenarios, x => _project.HideGameScenarios = x, value));
        }
    }

    public string HideHint =>
        !HideGame ? "Off: yours show beside the game's."
        : _project.Scenarios.Count == 0 ? "Add a scenario first; without one the game's stay."
        : "On: the mod's descriptor tells the game to skip its own common/bookmarks.";

    [RelayCommand]
    private void Add()
    {
        var name = NewName.Trim();
        Scenario scenario;
        if (NewSource?.Game is { } game)
        {
            scenario = ScenarioImporter.FromGame(_project, game, _project.MakeUniqueScenarioId($"{_project.ModId}_{game.Id}"));
            if (name.Length > 0)
                scenario.Name = name;
        }
        else
        {
            var id = NationalSpirit.SuggestId(_project.ModId, name.Length > 0 ? name : "scenario");
            scenario = new Scenario { Id = _project.MakeUniqueScenarioId(id), Name = name };
        }
        NewName = "";
        Insert(scenario, _project.Scenarios.Count);
    }

    private void Insert(Scenario scenario, int index)
    {
        var scenarios = _project.Scenarios.ToList();
        scenarios.Insert(index, scenario);
        SetScenarios($"Add scenario {scenario.Id}", scenarios);
        Select(scenario.Id);
    }

    private void SetScenarios(string description, IEnumerable<Scenario> scenarios) =>
        _project.History.Execute(new ListContentsCommand<Scenario>(description, _project.Scenarios, scenarios));

    [RelayCommand(CanExecute = nameof(HasScenario))]
    private void Duplicate()
    {
        if (SelectedRow?.Scenario is { } s)
            Insert(s.Copy(_project.MakeUniqueScenarioId(s.Id)), _project.Scenarios.IndexOf(s) + 1);
    }

    [RelayCommand(CanExecute = nameof(HasScenario))]
    private void Delete()
    {
        if (SelectedRow?.Scenario is { } s)
            SetScenarios($"Delete scenario {s.Id}", _project.Scenarios.Where(x => x != s));
    }

    private bool CanMove(int by) => SelectedRow?.Scenario is { } s
        && _project.Scenarios.IndexOf(s) + by is var to && to >= 0 && to < _project.Scenarios.Count;

    private bool CanMoveUp() => CanMove(-1);
    private bool CanMoveDown() => CanMove(1);

    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private void MoveUp() => Move(-1);

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private void MoveDown() => Move(1);

    private void Move(int by)
    {
        if (!CanMove(by) || SelectedRow?.Scenario is not { } s)
            return;
        SetScenarios($"Move scenario {s.Id}", RowSync.Moved(_project.Scenarios, s, by));
    }

    // used by Review validation too
    public void Select(string id) => SelectedRow = Rows.FirstOrDefault(r => r.Scenario.Id == id) ?? SelectedRow;

    partial void OnSelectedRowChanged(ScenarioRow? value)
    {
        if (value != null && Editor?.Scenario == value.Scenario)
            return;
        Editor?.Dispose();
        Editor = value is null ? null : new ScenarioEditorViewModel(_project, value.Scenario);
    }

    private void Sync()
    {
        SelectedRow = RowSync.Sync(Rows, _project.Scenarios, r => r.Scenario, s => new ScenarioRow(s), SelectedRow);
        foreach (var row in Rows)
            row.Refresh();
        OnPropertyChanged(nameof(HideGame));
        OnPropertyChanged(nameof(HideHint));
        OnPropertyChanged(nameof(Sources));
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
    }
}

// Keeps a list of rows matching a list of items, without replacing the rows that stay.
internal static class RowSync
{
    // the row that should be selected afterwards
    public static TRow? Sync<TRow, T>(ObservableCollection<TRow> rows, IReadOnlyList<T> items, Func<TRow, T> itemOf, Func<T, TRow> make, TRow? selected)
        where TRow : class where T : class
    {
        var index = selected is null ? 0 : Math.Max(0, rows.IndexOf(selected));
        var item = selected is null ? null : itemOf(selected);

        for (int i = rows.Count - 1; i >= 0; i--)
            if (!items.Contains(itemOf(rows[i])))
                rows.RemoveAt(i);
        for (int i = 0; i < items.Count; i++)
        {
            var existing = rows.FirstOrDefault(r => itemOf(r) == items[i]);
            if (existing is null)
                rows.Insert(i, make(items[i]));
            else if (rows.IndexOf(existing) != i)
                rows.Move(rows.IndexOf(existing), i);
        }
        return rows.FirstOrDefault(r => itemOf(r) == item)
            ?? (rows.Count == 0 ? null : rows[Math.Clamp(index, 0, rows.Count - 1)]);
    }

    public static List<T> Moved<T>(IEnumerable<T> items, T item, int by)
    {
        var list = items.ToList();
        var from = list.IndexOf(item);
        list.RemoveAt(from);
        list.Insert(Math.Clamp(from + by, 0, list.Count), item);
        return list;
    }
}

public sealed class FeaturedRow : ObservableObject
{
    private readonly Func<string, string> _nameOf;

    public FeaturedRow(FeaturedCountry country, Func<string, string> nameOf)
    {
        Country = country;
        _nameOf = nameOf;
    }

    public FeaturedCountry Country { get; }
    public string Title => Country.IsOther ? "Other countries" : $"{Country.Tag} {_nameOf(Country.Tag)}".Trim();
    public string Subtitle => Country.IsOther ? "every country not listed" : (Country.IsMinor ? "minor" : "major") + (Country.Ideology.Length > 0 ? $" - {Country.Ideology}" : "");

    public void Refresh() => OnPropertyChanged(string.Empty);
}

public sealed partial class ScenarioEditorViewModel : ViewModelBase, IDisposable
{
    private readonly ModProject _project;
    private readonly Scenario _s;

    public ScenarioEditorViewModel(ModProject project, Scenario scenario)
    {
        _project = project;
        _s = scenario;
        Options = new ScriptOptions(project);
        PictureOptions = GameSprites.All(project.GameInstallFolder).Keys
            .Where(k => k.Contains("select_date", StringComparison.Ordinal) && !k.EndsWith("_bg", StringComparison.Ordinal))
            .OrderBy(k => k, StringComparer.Ordinal).Select(k => new SuggestOption(k, "")).ToList();
        Sync();
        LoadPicture();
        project.History.Changed += OnHistoryChanged;
    }

    public void Dispose() => _project.History.Changed -= OnHistoryChanged;

    public ModProject Project => _project;
    public Scenario Scenario => _s;
    public ScriptOptions Options { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => Error != null;

    internal void Refuse(string problem)
    {
        Error = problem;
        // once the box is done writing
        Dispatcher.UIThread.Post(Refresh);
    }

    internal void Apply<T>(string description, Func<T> get, Action<T> set, T value)
    {
        Error = null;
        if (!EqualityComparer<T>.Default.Equals(get(), value))
            _project.History.Execute(new PropertyChangeCommand<T>(description, get, set, value));
    }

    internal void SetList<T>(string description, List<T> list, IEnumerable<T> contents)
    {
        Error = null;
        _project.History.Execute(new ListContentsCommand<T>(description, list, contents));
    }

    // ---------------- Scenario ----------------

    public string Id
    {
        get => _s.Id;
        set
        {
            var id = value?.Trim() ?? "";
            if (id == _s.Id)
                return;
            if (!GameLists.IsScriptId(id))
                Refuse("The id may only use letters, digits, underscores, dots and dashes.");
            else if (_project.MakeUniqueScenarioId(id) != id)
                Refuse($"{id} is already used by another scenario.");
            else
                Apply($"Rename scenario {_s.Id} to {id}", () => _s.Id, x => _s.Id = x, id);
        }
    }

    public string Name
    {
        get => _s.Name;
        set => Apply($"Set name of {_s.Id}", () => _s.Name, x => _s.Name = x, value?.Trim() ?? "");
    }

    public string Description
    {
        get => _s.Description;
        set => Apply($"Set description of {_s.Id}", () => _s.Description, x => _s.Description = x, value?.Trim() ?? "");
    }

    public string Date
    {
        get => _s.Date;
        set
        {
            var date = value?.Trim() ?? "";
            if (date == _s.Date)
                return;
            if (ScenarioDates.Problem(date) is { } problem)
                Refuse($"The date was not changed: {problem}.");
            else
                Apply($"Set date of {_s.Id}", () => _s.Date, x => _s.Date = x, date);
        }
    }

    public bool IsDefault
    {
        get => _s.IsDefault;
        set
        {
            if (value == _s.IsDefault)
                return;
            // only one can be
            var description = $"{(value ? "Make" : "Stop making")} {_s.Id} the default scenario";
            var commands = _project.Scenarios.Where(s => s == _s || value && s.IsDefault)
                .Select(s => new PropertyChangeCommand<bool>(description, () => s.IsDefault, x => s.IsDefault = x, s == _s && value));
            _project.History.Execute(new CompositeCommand(description, commands));
        }
    }

    public string DefaultHint => IsDefault && !_project.HideGameScenarios
        ? "The game's 1936 scenario is marked too, so the game may still start on that one."
        : "Selected when the new-game screen opens.";

    public IReadOnlyList<SuggestOption> CountryOptions => Options.For(ScriptFieldKind.Country);

    // null is what a SuggestBox sets while its list changes
    public string? DefaultCountry
    {
        get => _s.DefaultCountry;
        set
        {
            if (value != null)
                Apply($"Set default country of {_s.Id}", () => _s.DefaultCountry, x => _s.DefaultCountry = x, value.Trim().ToUpperInvariant());
        }
    }

    public string ExtraScript
    {
        get => _s.ExtraScript;
        set => Apply($"Set advanced script of {_s.Id}", () => _s.ExtraScript, x => _s.ExtraScript = x, value?.Trim() ?? "");
    }

    public string ExtraError => ScriptError(_s.ExtraScript);

    internal static string ScriptError(string script) =>
        string.IsNullOrWhiteSpace(script) || PdxParser.TryParse(script, out _, out var error) ? "" : "Not exported, because it does not parse: " + error.Message;

    public string Preview => ScenarioExporter.Preview(_project, _s);

    // ---------------- Picture ----------------

    public IReadOnlyList<SuggestOption> PictureOptions { get; }

    public string? Picture
    {
        get => _s.Picture;
        set
        {
            if (value != null)
                Apply($"Set picture of {_s.Id}", () => _s.Picture, x => _s.Picture = x, value.Trim());
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPictureImage))]
    private Bitmap? _pictureImage;

    [ObservableProperty]
    private string _pictureHint = "";

    public bool HasPictureImage => PictureImage != null;

    private string? _loadedPicture;

    private void LoadPicture()
    {
        if (_s.Picture == _loadedPicture)
            return;
        _loadedPicture = _s.Picture;

        string? file;
        if (_s.HasLocalPicture)
        {
            file = File.Exists(_s.Picture) ? _s.Picture : null;
            PictureHint = ScenarioExporter.PictureProblem(_s) ?? "Export copies this image into the mod. The game's are 180 x 104 pixels.";
        }
        else
        {
            file = GameSprites.FileOf(_project.GameInstallFolder, _s.Picture.Length > 0 ? _s.Picture : ScenarioExporter.DefaultPicture);
            PictureHint = _s.Picture.Length == 0 ? "Blank uses the game's 1936 picture."
                : file is null && GameSprites.All(_project.GameInstallFolder).Count > 0 ? "The game has no picture of that name." : "";
        }
        PictureImage = file is null ? null : SpiritEditorViewModel.ReadImage(file);
    }

    // ---------------- Featured countries ----------------

    public ObservableCollection<FeaturedRow> Rows { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCountry), nameof(HasNoCountry))]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand), nameof(MoveUpCommand), nameof(MoveDownCommand))]
    private FeaturedRow? _selectedRow;

    public bool HasCountry => SelectedRow != null;
    public bool HasNoCountry => !HasCountry;

    [ObservableProperty]
    private FeaturedEditorViewModel? _featured;

    partial void OnSelectedRowChanged(FeaturedRow? value)
    {
        if (value != null && Featured?.Country == value.Country)
            return;
        Featured = value is null ? null : new FeaturedEditorViewModel(this, value.Country);
    }

    internal string CountryName(string tag) =>
        _project.FindCountry(tag)?.Name ?? CountryOptions.FirstOrDefault(o => o.Key == tag)?.Info ?? "";

    // choosing a country in the box adds it; the box goes blank again
    public string? AddTag
    {
        get => "";
        set
        {
            var tag = value?.Trim().ToUpperInvariant() ?? "";
            if (tag.Length == 0)
                return;
            if (!ScenarioExporter.IsKnownTag(_project, tag))
                Refuse($"{tag} is not a country of the project or the game.");
            else
                AddCountry(tag);
        }
    }

    private void AddCountry(string tag)
    {
        // what it starts the game with is a good first guess
        var own = _project.FindCountry(tag);
        var country = new FeaturedCountry { Tag = tag, Ideology = own?.RulingIdeology ?? "", IsMinor = false };
        if (own != null)
            country.Ideas.AddRange(own.StartingSpirits.Take(3));
        SetList($"Feature {tag} in {_s.Id}", _s.Countries, _s.Countries.Append(country));
        SelectedRow = Rows.FirstOrDefault(r => r.Country == country);
    }

    public bool HasNoOther => _s.Countries.All(c => !c.IsOther);

    [RelayCommand]
    private void AddOther() => AddCountry(FeaturedCountry.OtherTag);

    [RelayCommand(CanExecute = nameof(HasCountry))]
    private void Remove()
    {
        if (SelectedRow?.Country is { } c)
            SetList($"Remove {c.Tag} from {_s.Id}", _s.Countries, _s.Countries.Where(x => x != c));
    }

    private bool CanMove(int by) => SelectedRow?.Country is { } c
        && _s.Countries.IndexOf(c) + by is var to && to >= 0 && to < _s.Countries.Count;

    private bool CanMoveUp() => CanMove(-1);
    private bool CanMoveDown() => CanMove(1);

    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private void MoveUp() => Move(-1);

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private void MoveDown() => Move(1);

    private void Move(int by)
    {
        if (CanMove(by) && SelectedRow?.Country is { } c)
            SetList($"Move {c.Tag} in {_s.Id}", _s.Countries, RowSync.Moved(_s.Countries, c, by));
    }

    private void Sync()
    {
        SelectedRow = RowSync.Sync(Rows, _s.Countries, r => r.Country, c => new FeaturedRow(c, CountryName), SelectedRow);
        foreach (var row in Rows)
            row.Refresh();
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
    }

    private void OnHistoryChanged()
    {
        Options.Refresh();
        Sync();
        LoadPicture();
        Refresh();
    }

    private void Refresh()
    {
        OnPropertyChanged(string.Empty);
        Featured?.Refresh();
    }
}

// An idea or focus shown for a featured country.
public sealed record ShownItem(FeaturedEditorViewModel Owner, bool IsFocus, int Index, string Id, string Name);

public sealed partial class FeaturedEditorViewModel : ViewModelBase
{
    private readonly ScenarioEditorViewModel _owner;
    private readonly FeaturedCountry _c;

    public FeaturedEditorViewModel(ScenarioEditorViewModel owner, FeaturedCountry country)
    {
        _owner = owner;
        _c = country;
        Refresh();
    }

    public FeaturedCountry Country => _c;
    public bool IsCountry => !_c.IsOther;

    private string Who => $"{_c.Tag} in {_owner.Scenario.Id}";

    public IReadOnlyList<SuggestOption> CountryOptions => _owner.CountryOptions;
    public IReadOnlyList<SuggestOption> IdeologyOptions => _owner.Options.For(ScriptFieldKind.Ideology);

    // the country's own first: the game's lists run to thousands
    private IReadOnlyList<SuggestOption>? _ideas, _ideasFrom, _focuses, _focusesFrom;

    public IReadOnlyList<SuggestOption> IdeaOptions =>
        Own(ref _ideas, ref _ideasFrom, _owner.Options.For(ScriptFieldKind.Spirit), Array.Empty<string>());

    public IReadOnlyList<SuggestOption> FocusOptions =>
        Own(ref _focuses, ref _focusesFrom, _owner.Options.For(ScriptFieldKind.Focus), GameScriptLists.For(_owner.Project.GameInstallFolder).FocusIds);

    private IReadOnlyList<SuggestOption> Own(ref IReadOnlyList<SuggestOption>? list, ref IReadOnlyList<SuggestOption>? from,
        IReadOnlyList<SuggestOption> source, IEnumerable<string> more)
    {
        if (list is null || from != source)
        {
            from = source;
            var start = _c.Tag + "_";
            var all = source.Concat(more.OrderBy(i => i, StringComparer.Ordinal).Select(i => new SuggestOption(i, ""))).DistinctBy(o => o.Key).ToList();
            list = all.OrderBy(o => o.Key.StartsWith(start, StringComparison.Ordinal) ? 0 : 1).ToList();
        }
        return list;
    }

    public string? Tag
    {
        get => _c.Tag;
        set
        {
            var tag = value?.Trim().ToUpperInvariant() ?? "";
            if (tag.Length == 0 || tag == _c.Tag)
                return;
            if (!ScenarioExporter.IsKnownTag(_owner.Project, tag))
            {
                _owner.Refuse($"{tag} is not a country of the project or the game.");
                return;
            }
            _ideas = _focuses = null;
            _owner.Apply($"Change {Who} to {tag}", () => _c.Tag, x => _c.Tag = x, tag);
        }
    }

    public bool IsMajor { get => !_c.IsMinor; set => IsMinor = !value; }

    public bool IsMinor
    {
        get => _c.IsMinor;
        set => _owner.Apply($"Make {Who} a {(value ? "minor" : "major")}", () => _c.IsMinor, x => _c.IsMinor = x, value);
    }

    public string? Ideology
    {
        get => _c.Ideology;
        set
        {
            if (value != null)
                _owner.Apply($"Set ideology of {Who}", () => _c.Ideology, x => _c.Ideology = x, value.Trim());
        }
    }

    public string History
    {
        get => _c.History;
        set => _owner.Apply($"Set history text of {Who}", () => _c.History, x => _c.History = x, value?.Trim() ?? "");
    }

    public string ExtraScript
    {
        get => _c.ExtraScript;
        set => _owner.Apply($"Set advanced script of {Who}", () => _c.ExtraScript, x => _c.ExtraScript = x, value?.Trim() ?? "");
    }

    public string ExtraError => ScenarioEditorViewModel.ScriptError(_c.ExtraScript);

    // ---------------- Ideas and focuses ----------------

    [ObservableProperty]
    private IReadOnlyList<ShownItem> _ideaItems = Array.Empty<ShownItem>();

    [ObservableProperty]
    private IReadOnlyList<ShownItem> _focusItems = Array.Empty<ShownItem>();

    // choosing one in the box adds it; the box goes blank again
    public string? AddIdea { get => ""; set => AddItem(_c.Ideas, value); }
    public string? AddFocus { get => ""; set => AddItem(_c.Focuses, value); }

    private void AddItem(List<string> list, string? value)
    {
        var id = value?.Trim() ?? "";
        if (id.Length == 0)
            return;
        if (!GameLists.IsGameId(id))
            _owner.Refuse($"{id} is not an id.");
        else if (list.Contains(id))
            _owner.Refuse($"{id} is already shown.");
        else
            _owner.SetList($"Show {id} for {Who}", list, list.Append(id));
    }

    [RelayCommand]
    private void RemoveItem(ShownItem? item)
    {
        if (item is null)
            return;
        var list = item.IsFocus ? _c.Focuses : _c.Ideas;
        _owner.SetList($"Stop showing {item.Id} for {Who}", list, list.Where((_, i) => i != item.Index));
    }

    [RelayCommand]
    private void MoveItemUp(ShownItem? item)
    {
        if (item is null || item.Index == 0)
            return;
        var list = item.IsFocus ? _c.Focuses : _c.Ideas;
        _owner.SetList($"Move {item.Id} for {Who}", list, RowSync.Moved(list, item.Id, -1));
    }

    internal void Refresh()
    {
        IReadOnlyList<ShownItem> Items(List<string> ids, bool focus, Func<IReadOnlyList<SuggestOption>> options) => ids
            .Select((id, i) => new ShownItem(this, focus, i, id, options().FirstOrDefault(o => o.Key == id)?.Info ?? "")).ToList();

        IReadOnlyList<ShownItem> ideas = Items(_c.Ideas, false, () => IdeaOptions), focuses = Items(_c.Focuses, true, () => FocusOptions);
        if (!ideas.SequenceEqual(IdeaItems))
            IdeaItems = ideas;
        if (!focuses.SequenceEqual(FocusItems))
            FocusItems = focuses;
        OnPropertyChanged(string.Empty);
    }
}
