using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.ViewModels;

// One text in the table, and in the boxes under it when selected.
public sealed class LocalisationRow : ObservableObject
{
    private readonly LocalisationViewModel _owner;

    public LocalisationRow(LocalisationViewModel owner, ModText text)
    {
        _owner = owner;
        Text = text;
    }

    public ModText Text { get; private set; }

    public string KindName => Text.Kind.ToString();
    public string EnglishLine => Line(Text.IsBlank ? Text.Exported ?? "" : Text.English);
    public string TranslationLine => Line(Translation);
    public double EnglishOpacity => Text.IsBlank ? 0.5 : 1;

    public bool IsCustom => Text.Kind == TextKind.Custom;
    public bool IsNotCustom => !IsCustom;
    public bool IsReadOnly => Text.Set is null;
    public string EnglishHint => IsReadOnly ? "Made from the ideology's name; edit that instead."
        : Text.IsBlank && Text.Fallback is { Length: > 0 } fallback ? $"Blank, so the game shows \"{fallback}\"." : "";

    public string Key
    {
        get => Text.Key;
        set => _owner.Rename(this, value?.Trim() ?? "");
    }

    public string English
    {
        get => Text.English;
        set => _owner.SetEnglish(this, value?.Trim() ?? "");
    }

    public string Translation
    {
        get => _owner.TranslationOf(Text.Key);
        set => _owner.SetTranslation(this, value?.Trim() ?? "");
    }

    public void Refresh(ModText text)
    {
        Text = text;
        OnPropertyChanged(string.Empty);
    }

    private static string Line(string text) => text.Replace("\r", "").Replace('\n', ' ');
}

// A language export can write, with how much of the mod is translated to it.
public sealed class LanguageRow : ObservableObject
{
    private readonly LocalisationViewModel _owner;
    private int _translated;
    private int _total;

    public LanguageRow(LocalisationViewModel owner, GameLanguage language)
    {
        _owner = owner;
        Language = language;
    }

    public GameLanguage Language { get; }
    public string Name => Language.Name;
    public string Coverage => $"{_translated} / {_total}";
    public double Percent => _total == 0 ? 0 : 100.0 * _translated / _total;
    public string Tip => $"{Percent:0}% translated. Tick it to export {Name}; texts without a translation are exported in English.";

    public bool IsOn
    {
        get => _owner.IsOn(Language.Id);
        set => _owner.SetOn(Language.Id, value);
    }

    public void Refresh((int Translated, int Total) coverage)
    {
        (_translated, _total) = coverage;
        OnPropertyChanged(string.Empty);
    }
}

// Project files > Localisation.
public sealed partial class LocalisationViewModel : ViewModelBase
{
    public static IReadOnlyList<string> KindNames { get; } = new[]
    {
        "All kinds", "Countries", "Ideologies", "Characters", "States", "Focuses", "National spirits", "Decisions", "Events", "Scenarios", "Laws", "Balances of power", "Technologies", "Factions", "Custom keys",
    };

    public static IReadOnlyList<string> ShowNames { get; } = new[] { "All texts", "No English text", "Not translated" };

    private readonly ModProject _project;
    private IReadOnlyList<LocalisationRow> _all = Array.Empty<LocalisationRow>();
    private bool _isActive;
    private bool _isStale = true;

    private (string?, bool, string?) _tagsFrom;
    private HashSet<string>? _existingTags;

    public LocalisationViewModel(ModProject project)
    {
        _project = project;
        Languages = GameLanguages.Others.Select(l => new LanguageRow(this, l)).ToList();
        _selectedLanguage = Languages.FirstOrDefault(l => project.Languages.Contains(l.Language.Id)) ?? Languages[0];
        project.History.Changed += () =>
        {
            _isStale = true;
            if (_isActive)
                Refresh();
        };
    }

    // an item to open on its own page
    public event Action<HealthTarget>? NavigateRequested;

    // The list is only kept up to date while the page is shown: other pages' edits can come fast.
    public void SetActive(bool active)
    {
        _isActive = active;
        if (active && _isStale)
            Refresh();
    }

    public IReadOnlyList<LanguageRow> Languages { get; }

    [ObservableProperty]
    private IReadOnlyList<LocalisationRow> _rows = Array.Empty<LocalisationRow>();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRow))]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand), nameof(OpenCommand), nameof(NextCommand))]
    private LocalisationRow? _selectedRow;

    public bool HasRow => SelectedRow != null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LanguageName), nameof(LanguageNote))]
    private LanguageRow? _selectedLanguage;

    public string LanguageName => SelectedLanguage?.Name ?? "";

    public string LanguageNote => SelectedLanguage is { IsOn: false } l && _project.Translations.GetValueOrDefault(l.Language.Id) is { Count: > 0 }
        ? $"{l.Name} has translations but isn't ticked, so it is not exported." : "";

    [ObservableProperty]
    private string _filter = "";

    [ObservableProperty]
    private int _kind;

    [ObservableProperty]
    private int _show;

    [ObservableProperty]
    private string _newKey = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => Error != null;

    [ObservableProperty]
    private string _countText = "";

    partial void OnFilterChanged(string value) => ApplyFilter(keepSelected: false);
    partial void OnKindChanged(int value) => ApplyFilter(keepSelected: false);
    partial void OnShowChanged(int value) => ApplyFilter(keepSelected: false);

    partial void OnSelectedLanguageChanged(LanguageRow? value)
    {
        foreach (var row in _all)
            row.Refresh(row.Text);
        ApplyFilter(keepSelected: false);
    }

    partial void OnSelectedRowChanged(LocalisationRow? value) => Error = null;

    // ---------------- Texts ----------------

    internal string TranslationOf(string key) =>
        SelectedLanguage is { } l && _project.Translations.GetValueOrDefault(l.Language.Id)?.GetValueOrDefault(key) is { } text ? text : "";

    internal void SetEnglish(LocalisationRow row, string text)
    {
        if (row.IsReadOnly || text == row.English.Trim())
            return;
        if (row.Text.Kind == TextKind.State && text.Length == 0)
        {
            Error = "A state needs a name.";
            row.Refresh(row.Text);
            return;
        }
        Error = null;
        _project.History.Execute(row.Text.SetCommand(text));
    }

    internal void SetTranslation(LocalisationRow row, string text)
    {
        if (SelectedLanguage is not { } language || text == row.Translation.Trim())
            return;
        Error = null;
        _project.History.Execute(LocalisationCommands.SetTranslation(_project, language.Language.Id, row.Text.Key, text));
    }

    internal bool IsOn(string language) => _project.Languages.Contains(language);

    internal void SetOn(string language, bool on)
    {
        if (on != IsOn(language))
            _project.History.Execute(LocalisationCommands.SetLanguage(_project, language, on));
    }

    // ---------------- Custom keys ----------------

    private string? KeyProblem(string key) =>
        !GameLists.IsScriptId(key) ? "A key may only use letters, digits, underscores, dots and dashes."
        : _all.FirstOrDefault(r => r.Text.Key == key) is { } used ? $"{key} is already used ({used.Text.OwnerName})."
        : null;

    [RelayCommand]
    private void Add()
    {
        var key = NewKey.Trim();
        Error = KeyProblem(key);
        if (HasError)
            return;
        NewKey = "";
        _project.History.Execute(LocalisationCommands.AddCustom(_project, key));
        Select(key);
    }

    internal void Rename(LocalisationRow row, string key)
    {
        if (!row.IsCustom || key == row.Text.Key)
            return;
        if (KeyProblem(key) is { } problem)
        {
            row.Refresh(row.Text);
            Error = problem;
            return;
        }
        _project.History.Execute(LocalisationCommands.RenameCustom(_project, row.Text.Key, key));
        Select(key);
    }

    private bool CanDelete => SelectedRow is { IsCustom: true };

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private void Delete()
    {
        if (SelectedRow is { IsCustom: true } row)
            _project.History.Execute(LocalisationCommands.RemoveCustom(_project, row.Text.Key));
    }

    // ---------------- Moving around ----------------

    private bool CanOpen => SelectedRow is { IsCustom: false };

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private void Open()
    {
        if (SelectedRow is { IsCustom: false } row)
            NavigateRequested?.Invoke(row.Text.Target);
    }

    // the next row; the one left goes from the list if it was only kept because it was selected
    [RelayCommand(CanExecute = nameof(HasRow))]
    private void Next()
    {
        var index = SelectedRow is null ? -1 : Rows.ToList().IndexOf(SelectedRow);
        if (index + 1 < Rows.Count)
            SelectedRow = Rows[index + 1];
        ApplyFilter(keepSelected: true);
    }

    // used by Review validation too
    public void Select(string key)
    {
        if (_isStale)
            Refresh();
        if (_all.FirstOrDefault(r => r.Text.Key == key) is not { } row)
            return;
        if (!Rows.Contains(row))
        {
            Filter = "";
            Kind = 0;
            Show = 0;
        }
        SelectedRow = row;
    }

    // ---------------- The list ----------------

    private void Refresh()
    {
        _isStale = false;

        var tagsFrom = (_project.GameInstallFolder, _project.isSubmod, _project.ImportFromFolder);
        if (_existingTags is null || tagsFrom != _tagsFrom)
        {
            _existingTags = CountryExporter.LoadExistingTags(_project, new List<string>());
            _tagsFrom = tagsFrom;
        }

        // only needed, and slow the first time, once the game's ideologies were loaded into the project
        var game = !string.IsNullOrWhiteSpace(_project.GameInstallFolder) && _project.Ideologies.Any(g => !g.IsBare)
            ? GameLocalisation.English(_project.GameInstallFolder) : null;

        var translated = _project.Translations.Values.SelectMany(t => t.Keys).ToHashSet(StringComparer.Ordinal);
        var texts = ModTexts.All(_project, _existingTags, game)
            .Where(t => t.Exported != null || translated.Contains(t.Key) || (!t.IsGame && !t.Optional))
            .ToList();

        var old = new Dictionary<(string, TextKind), LocalisationRow>();
        foreach (var row in _all)
            old.TryAdd((row.Text.Key, row.Text.Kind), row);

        var rows = new List<LocalisationRow>(texts.Count);
        foreach (var text in texts)
        {
            // Remove: two items with the same key get a row each
            if (old.Remove((text.Key, text.Kind), out var row))
                row.Refresh(text);
            else
                row = new LocalisationRow(this, text);
            rows.Add(row);
        }
        _all = rows;

        foreach (var l in Languages)
            l.Refresh(LocalisationExporter.Coverage(_project, texts, l.Language.Id));
        OnPropertyChanged(nameof(LanguageNote));
        ApplyFilter(keepSelected: true);
    }

    private void ApplyFilter(bool keepSelected)
    {
        var text = Filter.Trim();
        bool Has(string s) => s.Contains(text, StringComparison.OrdinalIgnoreCase);
        bool Shown(LocalisationRow r) =>
            (Kind <= 0 || (int)r.Text.Kind == Kind - 1)
            && Show switch
            {
                1 => r.Text.IsBlank && !r.Text.Optional,
                2 => r.Translation.Length == 0 && !string.IsNullOrWhiteSpace(r.Text.Exported),
                _ => true,
            }
            && (text.Length == 0 || Has(r.Text.Key) || Has(r.Text.OwnerName) || Has(r.Text.English) || Has(r.Translation));

        var selected = SelectedRow;
        var index = selected is null ? -1 : Rows.ToList().IndexOf(selected);
        var rows = _all.Where(r => Shown(r) || (keepSelected && r == selected)).ToList();
        CountText = rows.Count == _all.Count ? $"{rows.Count} texts" : $"{rows.Count} of {_all.Count} texts";

        if (!rows.SequenceEqual(Rows))
            Rows = rows;   // may make the list box clear the selection
        SelectedRow = selected != null && rows.Contains(selected) ? selected
            : index >= 0 && rows.Count > 0 ? rows[Math.Min(index, rows.Count - 1)]
            : rows.FirstOrDefault();
    }
}
