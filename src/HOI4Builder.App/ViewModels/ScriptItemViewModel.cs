using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.ViewModels;

// What the editors of decision categories, decisions and events share: name, description, picture,
// the lines of the body shown as boxes, and the sections shown as rows.
public abstract partial class ScriptItemViewModel : ViewModelBase, IDisposable
{
    private readonly ScriptItem _item;
    // the start of the sprites' names that the script leaves out
    private readonly string _picturePrefix;

    private readonly List<ScriptSectionViewModel> _sections = new();

    protected ScriptItemViewModel(ModProject project, ScriptItem item, Func<string, bool> isPicture, string picturePrefix = "",
        IReadOnlyList<ScriptRowType>? otherTypes = null, string otherTitle = "Other script", string otherHint = "Anything else for its block, kept and exported as written.")
    {
        Project = project;
        _item = item;
        _picturePrefix = picturePrefix;
        Options = new ScriptOptions(project);
        PictureOptions = GameSprites.All(project.GameInstallFolder).Keys.Where(isPicture)
            .OrderBy(k => k, StringComparer.Ordinal).Select(k => new SuggestOption(Bare(k[picturePrefix.Length..]), "")).ToList();
        Other = Section(ItemScript.RestSection(item, ItemScript.Rest, otherTypes ?? Array.Empty<ScriptRowType>()), otherTitle, otherHint);
        LoadPicture();
        project.History.Changed += OnHistoryChanged;
    }

    public void Dispose() => Project.History.Changed -= OnHistoryChanged;

    protected ModProject Project { get; }
    protected ScriptOptions Options { get; }

    public ScriptItem Item => _item;
    public ScriptSectionViewModel Other { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => Error != null;

    protected ScriptSectionViewModel Section(string key, IReadOnlyList<ScriptRowType> types, string title, string hint = "") =>
        Section(ItemScript.Section(_item, key, types), title, hint);

    protected ScriptSectionViewModel Section(ScriptSection section, string title, string hint = "")
    {
        var vm = new ScriptSectionViewModel(Project, section, Options, title, hint);
        _sections.Add(vm);
        return vm;
    }

    public abstract string Id { get; set; }
    public abstract string Preview { get; }

    // a new id, with everything in the project that mentions the old one following it
    protected void Rename(string id, string? problem, ScriptFieldKind kind)
    {
        id = id.Trim();
        var old = _item.Id;
        if (id == old)
            return;
        if (problem != null)
        {
            Refuse(problem);
            return;
        }
        var description = $"Rename {old} to {id}";
        var commands = ScriptReferences.RenameCommands(Project, kind, old, id);
        commands.Insert(0, new PropertyChangeCommand<string>(description, () => _item.Id, x => _item.Id = x, id));
        Error = null;
        Project.History.Execute(new CompositeCommand(description, commands));
    }

    public string Name
    {
        get => _item.Name;
        set => Apply($"Set name of {_item.Id}", () => _item.Name, x => _item.Name = x, value?.Trim() ?? "");
    }

    public string Description
    {
        get => _item.Description;
        set => Apply($"Set description of {_item.Id}", () => _item.Description, x => _item.Description = x, value?.Trim() ?? "");
    }

    // ---------------- Lines of the body shown as boxes ----------------

    protected string Get(string key) => ItemScript.GetField(_item, key);

    protected void Set(string key, string? value)
    {
        // null is what a ComboBox or SuggestBox sets while its list changes
        if (value is null)
            return;
        value = value.Trim();
        if (value == Get(key))
            return;

        var field = _item.Fields.First(f => f.Key == key);
        if (ScriptFieldRules.Problem(field, value) is { } problem)
        {
            Refuse($"{field.Label}: {problem}.");
            return;
        }
        Error = null;
        Project.History.Execute(ItemScript.SetField(_item, key, value, $"Set {key} of {_item.Id}"));
    }

    protected bool GetFlag(string key) => Get(key) == "yes";

    // no is what the game assumes, so it is not written
    protected void SetFlag(string key, bool value) => Set(key, value ? "yes" : "");

    protected void Refuse(string problem)
    {
        Error = problem;
        // once the box is done writing
        Dispatcher.UIThread.Post(() => OnPropertyChanged(string.Empty));
    }

    protected void Apply<T>(string description, Func<T> get, Action<T> set, T value)
    {
        Error = null;
        if (!EqualityComparer<T>.Default.Equals(get(), value))
            Project.History.Execute(new PropertyChangeCommand<T>(description, get, set, value));
    }

    // ---------------- Picture ----------------

    public IReadOnlyList<SuggestOption> PictureOptions { get; }
    protected abstract IReadOnlyList<string> SpritePrefixes { get; }

    // the end of the sprites' names that the script leaves out (_medium for equipment)
    protected virtual string PictureSuffix => "";

    private string Bare(string sprite) =>
        PictureSuffix.Length > 0 && sprite.EndsWith(PictureSuffix, StringComparison.Ordinal) ? sprite[..^PictureSuffix.Length] : sprite;

    // the picture is a strip of this many frames; the first is shown
    protected virtual int PictureFrames => 1;

    public string PictureLabel => _item.PictureKey == "icon" ? "Icon" : "Picture";

    // a game sprite, or an image file on this computer
    public string? Picture
    {
        get => _item.Image.Length > 0 ? _item.Image : Get(_item.PictureKey);
        set
        {
            var picture = value?.Trim();
            if (_picturePrefix.Length > 0 && picture?.StartsWith(_picturePrefix, StringComparison.Ordinal) == true)
                picture = Bare(picture[_picturePrefix.Length..]);
            if (picture is null || picture == Picture)
                return;

            var isFile = SpiritPictures.IsLocalFile(picture);
            var description = $"Set picture of {_item.Id}";
            if (!isFile && ScriptFieldRules.Problem(_item.Fields.First(f => f.Key == _item.PictureKey), picture) is { } problem)
            {
                Refuse($"{PictureLabel}: {problem}.");
                return;
            }
            Error = null;
            Project.History.Execute(new CompositeCommand(description, new[]
            {
                new PropertyChangeCommand<string>(description, () => _item.Image, x => _item.Image = x, isFile ? picture : ""),
                ItemScript.SetField(_item, _item.PictureKey, isFile ? "" : picture, description),
            }));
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
        var picture = Picture ?? "";
        if (picture == _loadedPicture)
            return;
        _loadedPicture = picture;

        string? file = null;
        if (_item.Image.Length > 0)
        {
            file = File.Exists(picture) ? picture : null;
            PictureHint = file is null ? "The file was not found." : "Export copies this image into the mod.";
        }
        else if (picture.Length > 0)
        {
            var install = Project.GameInstallFolder;
            file = SpritePrefixes.Select(p => GameSprites.FileOf(install, p + picture + PictureSuffix)).FirstOrDefault(f => f != null);
            PictureHint = file is null && GameSprites.All(install).Count > 0 ? "The game has no picture of that name." : "";
        }
        else
            PictureHint = "";
        PictureImage = file is null ? null : SpiritEditorViewModel.ReadImage(file, PictureFrames);
    }

    private void OnHistoryChanged()
    {
        Options.Refresh();
        foreach (var section in _sections)
            section.Refresh();
        LoadPicture();
        Refresh();
        OnPropertyChanged(string.Empty);
    }

    protected virtual void Refresh() { }

    // sections of an option that was removed
    protected void Forget(IEnumerable<ScriptSectionViewModel> sections) => _sections.RemoveAll(sections.Contains);
}
