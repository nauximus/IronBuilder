using System;
using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.ViewModels;

public sealed record CheckpointItem(string Path, string Label, string Created, string Size);

public partial class ProjectCheckpointsDialogViewModel : ViewModelBase
{
    private readonly ModProject _project;
    public ProjectCheckpointsDialogViewModel(ModProject project)
    {
        _project = project;
        Folder = ProjectCheckpoints.FolderFor(project.FilePath!);
        Reload();
    }

    public string Folder { get; }
    public ObservableCollection<CheckpointItem> Checkpoints { get; } = new();

    public bool IsEmpty => Checkpoints.Count == 0;

    [ObservableProperty]
    private string _newLabel = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyCanExecuteChangedFor(nameof(DeleteSelectedCommand))]
    private CheckpointItem? _selected;

    public bool HasSelection => Selected != null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _errorText;

    public bool HasError => ErrorText != null;

    [RelayCommand]
    private void CreateCheckpoint()
    {
        try
        {
            ProjectCheckpoints.Create(_project, NewLabel);
            NewLabel = "";
            ErrorText = null;
            Reload();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ErrorText = ex.Message;
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void DeleteSelected()
    {
        if (Selected is not { } item)
            return;
        
        try
        {
            ProjectCheckpoints.Delete(item.Path);
            ErrorText = null;
            Reload();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ErrorText = ex.Message;
        }
    }

    private void Reload()
    {
        Checkpoints.Clear();

        foreach (var c in ProjectCheckpoints.List(_project.FilePath!))
        {
            Checkpoints.Add(new CheckpointItem(
                c.Path,
                c.Label,
                c.CreatedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"),
                FormatSize(c.SizeBytes)));
        }

        OnPropertyChanged(nameof(IsEmpty));
    }

    private static string FormatSize(long bytes) =>
        bytes < 1024 ? $"{bytes} B"
        : bytes < 1024 * 1024 ? $"{bytes / 1024.0:0.#} KB"
        : $"{bytes / (1024.0 * 1024.0):0.#} MB";
}