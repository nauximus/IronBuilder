using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.ViewModels;

// Politics > Ideologies: the list of ideologies on the left, the selected one's editor on the right.
public partial class IdeologiesViewModel : ViewModelBase
{
    private static readonly Regex IdPattern = new("^[a-z][a-z0-9_]*$");

    private readonly ModProject _project;

    public IdeologiesViewModel(ModProject project)
    {
        _project = project;
        project.History.Changed += Sync;
        Sync();
    }

    public ObservableCollection<IdeologyGroup> All { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyCanExecuteChangedFor(nameof(RemoveIdeologyCommand))]
    private IdeologyGroup? _selected;

    public bool HasSelection => Selected != null;

    [ObservableProperty]
    private IdeologyEditorViewModel? _editor;

    [ObservableProperty]
    private string _newId = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => Error != null;

    [ObservableProperty]
    private string? _notice;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoadFromGameCommand))]
    private bool _isLoading;

    public bool CanLoadFromGame => !IsLoading;

    // true when "Load from game" would overwrite base-game ideologies that were filled in before
    public bool LoadWouldOverwrite => _project.Ideologies.Any(g => g.IsVanilla && !g.IsBare);

    partial void OnSelectedChanged(IdeologyGroup? value)
    {
        Editor?.Dispose();
        Editor = value is null ? null : new IdeologyEditorViewModel(value, _project);
        Error = null;
    }

    public void Select(string id)
    {
        if (All.FirstOrDefault(g => g.Id == id) is { } group)
            Selected = group;
    }

    [RelayCommand]
    private void AddIdeology()
    {
        var id = NewId.Trim().ToLowerInvariant();

        Error = !IdPattern.IsMatch(id) ? "An ideology id uses lowercase letters, digits and underscores, and starts with a letter."
              : _project.FindIdeology(id) != null ? $"The ideology {id} already exists."
              : _project.AllSubIdeologies().Contains(id) ? $"{id} is already a sub-ideology id."
              : null;
        if (Error != null)
            return;

        var group = new IdeologyGroup(id) { Name = Titleize(id) };
        _project.History.Execute(new AddIdeologyCommand(_project, group));
        NewId = "";
        Selected = group;
    }

    private bool CanRemove() => Selected is { IsVanilla: false };

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private void RemoveIdeology()
    {
        if (Selected is not { } group)
            return;

        var users = _project.Countries.Where(c => c.RulingIdeology == group.Id).Select(c => c.Tag).ToList();
        if (users.Count > 0)
        {
            Error = $"{string.Join(", ", users)} {(users.Count == 1 ? "is" : "are")} ruled by {group.Id}. Change that first.";
            return;
        }

        _project.History.Execute(new RemoveIdeologyCommand(_project, group));
    }

    // Fills the base-game ideologies in from the install folder; the mod's own ideologies stay.
    [RelayCommand(CanExecute = nameof(CanLoadFromGame))]
    public async Task LoadFromGame()
    {
        Error = null;
        Notice = null;

        if (string.IsNullOrWhiteSpace(_project.GameInstallFolder))
        {
            Error = "Set the HOI4 install folder on the Overview page first.";
            return;
        }

        IsLoading = true;
        try
        {
            var warnings = new List<string>();
            var folder = _project.GameInstallFolder;
            var game = await Task.Run(() => GameIdeologies.Load(folder, warnings));

            if (game is null || game.Groups.Count == 0)
            {
                Error = "No ideologies were found in the install folder's common/ideologies.";
                return;
            }

            var gameIds = game.Groups.Select(g => g.Id).ToHashSet();
            var result = game.Groups
                .Concat(_project.Ideologies.Where(g => !gameIds.Contains(g.Id)))
                .ToList();

            var selectedId = Selected?.Id;
            _project.History.Execute(new ReplaceIdeologiesCommand(_project, result, "Load ideologies from the game"));
            if (selectedId != null)
                Select(selectedId);

            Notice = $"Loaded {game.Groups.Count} ideologies from the game."
                     + (warnings.Count > 0 ? " " + string.Join(" ", warnings) : "");
        }
        finally
        {
            IsLoading = false;
        }
    }

    // undo and redo can add, remove or replace ideologies
    private void Sync()
    {
        var wanted = _project.Ideologies.ToList();
        if (!All.SequenceEqual(wanted))
        {
            var selected = Selected;
            All.Clear();
            foreach (var g in wanted)
                All.Add(g);

            Selected = selected != null && All.Contains(selected) ? selected
                     : selected != null ? All.FirstOrDefault(g => g.Id == selected.Id) ?? All.FirstOrDefault()
                     : All.FirstOrDefault();
        }

        OnPropertyChanged(nameof(LoadWouldOverwrite));
        RemoveIdeologyCommand.NotifyCanExecuteChanged();
    }

    private static string Titleize(string id) =>
        string.Join(" ", id.Split('_', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => char.ToUpperInvariant(w[0]) + w[1..]));
}
