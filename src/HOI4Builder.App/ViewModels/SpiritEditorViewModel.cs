using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.ViewModels;

// A modifier key in the suggestion list; the box shows ToString when one is picked.
public sealed record ModifierOption(string Key, string Info)
{
    public override string ToString() => Key;
}

// One line of the modifier table. Rows are kept by position, so editing a row's key or value
// replaces that line of the spirit's list as one undoable step.
public sealed class ModifierRow : ObservableObject
{
    private readonly SpiritEditorViewModel _owner;

    public ModifierRow(SpiritEditorViewModel owner, int index)
    {
        _owner = owner;
        Index = index;
    }

    public int Index { get; }

    private SpiritModifier Line => _owner.ModifierAt(Index);

    public string Key
    {
        get => Line.Key;
        set => _owner.SetModifier(Index, Line with { Key = value?.Trim() ?? "" });
    }

    public string Value
    {
        get => Line.Value;
        set => _owner.SetModifier(Index, Line with { Value = value?.Trim() ?? "" });
    }

    public bool IsBad => _owner.ModifierProblem(Line) != null;
    public string Hint => _owner.ModifierProblem(Line) ?? _owner.ModifierInfo(Line.Key);

    public void Refresh() => OnPropertyChanged(string.Empty);
}

// Country > National spirits: the editor for one spirit.
public sealed partial class SpiritEditorViewModel : ViewModelBase, IDisposable
{
    public const string AnyCountry = "(any country)";

    private readonly ModProject _project;
    private readonly NationalSpirit _s;

    public SpiritEditorViewModel(NationalSpirit spirit, ModProject project)
    {
        _s = spirit;
        _project = project;
        ModifierOptions = GameSpirits.Modifiers(project.GameInstallFolder)
            .Select(m => new ModifierOption(m.Key, m.Format.Length == 0 ? m.Categories : $"{m.Format}; {m.Categories}"))
            .ToList();
        var keys = ModifierOptions.Select(o => o.Key).ToHashSet(StringComparer.Ordinal);
        // a box that already holds a whole key lists everything, so another one can be picked;
        // otherwise the list narrows to the keys containing what was typed
        ModifierFilter = (search, item) => item is ModifierOption o
            && (string.IsNullOrEmpty(search) || keys.Contains(search) || o.Key.Contains(search, StringComparison.OrdinalIgnoreCase));
        PictureOptions = GameSpirits.Sprites(project.GameInstallFolder).Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
        SyncOptions();
        SyncRows();
        LoadPicture();
        project.History.Changed += OnHistoryChanged;
    }

    public void Dispose() => _project.History.Changed -= OnHistoryChanged;

    public NationalSpirit Spirit => _s;

    // raised after the owner changes, so the page can follow the spirit to its new country
    public event Action<string>? OwnerChanged;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => Error != null;

    // ---------------- Basics ----------------

    public string Id
    {
        get => _s.Id;
        set
        {
            var id = value?.Trim() ?? "";
            if (id == _s.Id)
                return;

            var error = !GameLists.IsScriptId(id) ? "The id may only use letters, digits, underscores, dots and dashes."
                : _project.FindSpirit(id) != null ? $"{id} is already used by another national spirit."
                : ProjectLaws.Has(_project, id) ? $"{id} is already used by a law."
                : GameSpirits.HasIdea(_project.GameInstallFolder, id) ? $"The game already has an idea called {id}."
                : null;
            if (error != null)
            {
                Error = error;
                OnPropertyChanged();
                return;
            }

            // countries that start with the spirit, and script that uses it, follow the rename
            var old = _s.Id;
            var commands = new List<IEditCommand>
            {
                new PropertyChangeCommand<string>($"Rename national spirit {old} to {id}", () => _s.Id, x => _s.Id = x, id),
            };
            commands.AddRange(ScriptReferences.RenameCommands(_project, ScriptFieldKind.Spirit, old, id));
            Error = null;
            _project.History.Execute(new CompositeCommand($"Rename national spirit {old} to {id}", commands));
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
        set => Apply($"Set description of {_s.Id}", () => _s.Description, x => _s.Description = x, (value ?? "").Trim());
    }

    public ObservableCollection<string> OwnerOptions { get; } = new();

    public string? Owner
    {
        get => _s.CountryTag.Length == 0 ? AnyCountry : _s.CountryTag;
        set
        {
            // the ComboBox sets null while its list is rebuilt
            if (value is null)
                return;
            var tag = value == AnyCountry ? "" : value;
            if (tag == _s.CountryTag)
                return;

            Apply($"Set country of {_s.Id}", () => _s.CountryTag, x => _s.CountryTag = x, tag);
            OwnerChanged?.Invoke(tag);
        }
    }

    public string RemovalCost
    {
        get => _s.RemovalCost is { } v ? v.ToString("0.###", CultureInfo.InvariantCulture) : "";
        set
        {
            var text = (value ?? "").Trim();
            double? cost = null;
            if (text.Length > 0)
            {
                if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                {
                    Error = "The removal cost must be a number; -1 means it can't be removed by hand.";
                    OnPropertyChanged();
                    return;
                }
                cost = v;
            }
            Apply($"Set removal cost of {_s.Id}", () => _s.RemovalCost, x => _s.RemovalCost = x, cost);
        }
    }

    // ---------------- Picture ----------------

    // game sprite keys for the picture box
    public IReadOnlyList<string> PictureOptions { get; }

    public string Picture
    {
        get => _s.Picture;
        set => Apply($"Set picture of {_s.Id}", () => _s.Picture, x => _s.Picture = x, value?.Trim() ?? "");
    }

    [ObservableProperty]
    private Bitmap? _pictureImage;

    [ObservableProperty]
    private string _pictureHint = "";

    public bool HasPictureImage => PictureImage != null;

    partial void OnPictureImageChanged(Bitmap? value) => OnPropertyChanged(nameof(HasPictureImage));

    private string? _loadedPicture;

    private void LoadPicture()
    {
        if (_loadedPicture == _s.Picture)
            return;
        _loadedPicture = _s.Picture;

        var picture = _s.Picture.Trim();
        string? file;
        if (picture.Length == 0)
        {
            PictureImage = null;
            PictureHint = "No picture: the game shows its placeholder. Pick a game sprite or browse to an image.";
            return;
        }

        if (_s.HasLocalPicture)
        {
            file = File.Exists(picture) ? picture : null;
            PictureHint = file is null ? "The file was not found." : "Export copies this image into the mod and registers it as a sprite.";
        }
        else
        {
            file = GameSpirits.SpriteFile(_project.GameInstallFolder, picture);
            PictureHint = file is null
                ? GameSpirits.Sprites(_project.GameInstallFolder).Count == 0
                    ? "Set the HOI4 install folder to preview game sprites."
                    : $"The game has no sprite GFX_idea_{SpiritPictures.SpriteKey(picture)}."
                : $"Game sprite GFX_idea_{SpiritPictures.SpriteKey(picture)}.";
        }

        PictureImage = file is null ? null : ReadImage(file);
        if (file != null && PictureImage is null)
            PictureHint += " (No preview for this image format.)";
    }

    // frames: the image is that many frames side by side, and only the first is shown
    internal static Bitmap? ReadImage(string file, int frames = 1)
    {
        try
        {
            var ext = Path.GetExtension(file).ToLowerInvariant();
            if (ext == ".png")
                return frames <= 1 ? new Bitmap(file) : FirstFrame(new Bitmap(file), frames);
            if (ext != ".dds" || !DdsReader.TryRead(file, out var width, out var height, out var bgra))
                return null;

            var shown = Math.Max(1, width / Math.Max(1, frames));
            var bitmap = new WriteableBitmap(new PixelSize(shown, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
            using (var fb = bitmap.Lock())
            {
                for (int y = 0; y < height; y++)
                    System.Runtime.InteropServices.Marshal.Copy(bgra, y * width * 4, fb.Address + y * fb.RowBytes, shown * 4);
            }
            return bitmap;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    private static Bitmap FirstFrame(Bitmap image, int frames)
    {
        using (image)
        {
            var size = new PixelSize(Math.Max(1, image.PixelSize.Width / frames), image.PixelSize.Height);
            var frame = new WriteableBitmap(size, image.Dpi, image.Format ?? PixelFormat.Bgra8888, image.AlphaFormat ?? AlphaFormat.Premul);
            using var fb = frame.Lock();
            image.CopyPixels(new PixelRect(size), fb.Address, fb.RowBytes * size.Height, fb.RowBytes);
            return frame;
        }
    }

    // ---------------- Modifiers ----------------

    // every modifier the game documents, for the key boxes
    public IReadOnlyList<ModifierOption> ModifierOptions { get; }

    public AutoCompleteFilterPredicate<object?> ModifierFilter { get; }

    public ObservableCollection<ModifierRow> Modifiers { get; } = new();

    public bool HasModifiers => Modifiers.Count > 0;

    internal SpiritModifier ModifierAt(int index) =>
        index < _s.Modifiers.Count ? _s.Modifiers[index] : new SpiritModifier("", "");

    internal void SetModifier(int index, SpiritModifier line)
    {
        if (index >= _s.Modifiers.Count || _s.Modifiers[index] == line)
            return;
        var contents = _s.Modifiers.ToList();
        contents[index] = line;
        Error = null;
        _project.History.Execute(new ListContentsCommand<SpiritModifier>($"Set modifier of {_s.Id}", _s.Modifiers, contents));
    }

    internal string? ModifierProblem(SpiritModifier m)
    {
        if (m.Key.Length == 0)
            return m.Value.Length == 0 ? null : "Choose a modifier.";
        if (!m.HasNumber)
            return m.Value.Length == 0 ? "Type a value." : $"'{m.Value}' is not a number.";
        if (GameSpirits.HasModifierList(_project.GameInstallFolder)
            && !ProjectLaws.IsKnownModifier(_project, m.Key))
            return "Not a modifier the game documents.";
        return null;
    }

    internal string ModifierInfo(string key)
    {
        if (GameSpirits.FindModifier(_project.GameInstallFolder, key) is not { } m)
            return "";
        return m.Format.Length == 0 ? m.Categories : $"{m.Format}; {m.Categories}";
    }

    [RelayCommand]
    private void AddModifier()
    {
        Error = null;
        _project.History.Execute(new ListContentsCommand<SpiritModifier>($"Add modifier to {_s.Id}", _s.Modifiers,
            _s.Modifiers.Append(new SpiritModifier("", ""))));
    }

    [RelayCommand]
    private void RemoveModifier(ModifierRow? row)
    {
        if (row is null || row.Index >= _s.Modifiers.Count)
            return;
        var contents = _s.Modifiers.ToList();
        contents.RemoveAt(row.Index);
        Error = null;
        _project.History.Execute(new ListContentsCommand<SpiritModifier>($"Remove modifier from {_s.Id}", _s.Modifiers, contents));
    }

    // ---------------- Script ----------------

    public string AllowedScript
    {
        get => _s.AllowedScript;
        set => Apply($"Set allowed script of {_s.Id}", () => _s.AllowedScript, x => _s.AllowedScript = x, value ?? "");
    }

    public string ExtraScript
    {
        get => _s.ExtraScript;
        set => Apply($"Set advanced script of {_s.Id}", () => _s.ExtraScript, x => _s.ExtraScript = x, value ?? "");
    }

    public string AllowedError => ScriptError(_s.AllowedScript);
    public string ExtraError => ScriptError(_s.ExtraScript);

    private static string ScriptError(string script) =>
        string.IsNullOrWhiteSpace(script) || HOI4Builder.Core.Script.PdxParser.TryParse(script, out _, out var error)
            ? ""
            : $"Does not parse: {error.Message}";

    // ---------------- Preview ----------------

    public string Preview => GameLists.IsScriptId(_s.Id)
        ? SpiritExporter.Preview(_project, _s)
        : "# Not exported yet: give the spirit a valid id.";

    // which countries start with it
    public string UsedByText
    {
        get
        {
            var tags = _project.Countries.Where(c => c.StartingSpirits.Contains(_s.Id)).Select(c => c.Tag).ToList();
            return tags.Count == 0 ? "No country starts with it." : $"Starting spirit of {string.Join(", ", tags)}.";
        }
    }

    // ---------------- Internals ----------------

    private void OnHistoryChanged()
    {
        SyncOptions();
        SyncRows();
        LoadPicture();
        OnPropertyChanged(string.Empty);
    }

    private void SyncOptions()
    {
        var wanted = new List<string> { AnyCountry };
        wanted.AddRange(_project.Countries.Select(c => c.Tag));
        if (_s.CountryTag.Length > 0 && !wanted.Contains(_s.CountryTag))
            wanted.Add(_s.CountryTag);
        if (OwnerOptions.SequenceEqual(wanted))
            return;
        OwnerOptions.Clear();
        foreach (var tag in wanted)
            OwnerOptions.Add(tag);
    }

    // rows by position: only the count changes the collection, so a box being edited keeps its focus
    private void SyncRows()
    {
        while (Modifiers.Count > _s.Modifiers.Count)
            Modifiers.RemoveAt(Modifiers.Count - 1);
        while (Modifiers.Count < _s.Modifiers.Count)
            Modifiers.Add(new ModifierRow(this, Modifiers.Count));
        foreach (var row in Modifiers)
            row.Refresh();
    }

    private void Apply<T>(string description, Func<T> get, Action<T> set, T value)
    {
        Error = null;
        if (EqualityComparer<T>.Default.Equals(get(), value))
            return;
        _project.History.Execute(new PropertyChangeCommand<T>(description, get, set, value));
    }
}
