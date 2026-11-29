using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using HOI4Builder.Core.Projects;
using HOI4Builder.App.ViewModels;

namespace HOI4Builder.App.Views;

public partial class OverviewView : UserControl
{
    public OverviewView() => InitializeComponent();

    private OverviewViewModel? Vm => DataContext as OverviewViewModel;

    private async Task<string?> PickFolderAsync(string title)
    {
        var top = TopLevel.GetTopLevel(this);
        if (top is null)
            return null;

        var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
        });

        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    private async void OnBrowseExport(object? sender, RoutedEventArgs e)
    {
        if (await PickFolderAsync("Choose the export folder") is { } path && Vm is { } vm)
            vm.ExportFolder = path;
    }

    private async void OnBrowseInstall(object? sender, RoutedEventArgs e)
    {
        if (await PickFolderAsync("Choose the Hearts of Iron IV install folder") is { } path && Vm is { } vm)
            vm.Hoi4InstallFolder = path;
    }

    private async void OnBrowseImported(object? sender, RoutedEventArgs e)
    {
        if (await PickFolderAsync("Choose the imported mod folder") is { } path && Vm is { } vm)
            vm.ImportedModFolder = path;
    }

    private async void OnEditDescriptor(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || TopLevel.GetTopLevel(this) is not Window owner)
            return;

        var dialog = new LauncherDescriptorDialog(vm.Project);

        if (await dialog.ShowDialog<bool>(owner))
            vm.ApplyDescriptor(dialog.Vm.ResultVersion, dialog.Vm.Tags);
    }

    private async void OnCheckpoints(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || TopLevel.GetTopLevel(this) is not Window owner)
            return;
        
        if (vm.Project.FilePath is null)
        {
            await new MessageDialog("Project checkpoints",
                "Save the project first (Ctrl+S). Checkpoints are stored in a folder next to the project file.")
                .ShowDialog(owner);
            return;
        }

        var chosen = await new ProjectCheckpointsDialog(vm.Project).ShowDialog<string?>(owner);

        if (chosen is null || owner.DataContext is not MainViewModel main)
            return;
        
        try
        {
            var restored = ProjectCheckpoints.Restore(vm.Project, chosen);

            // write the restored project to disk before swapping it in, so a failed write leaves the
            // current project open as it was (its "Before restore" checkpoint already exists).
            ProjectFile.Save(restored, restored.FilePath!);
            restored.History.MarkSaved();

            // replacing the project rebuilds the pages, so 'vm' is stale after this line.
            main.Project = restored;
            main.StatusText = $"Restored checkpoint {Path.GetFileNameWithoutExtension(chosen)}";
        }
        catch (Exception ex) when (ex is ProjectFileException or IOException or UnauthorizedAccessException)
        {
            await new MessageDialog("Restore failed", ex.Message).ShowDialog(owner);
        }
    }

    // Placeholder for features that are not built yet; the button's Tag names the feature.
    private async void OnNotBuilt(object? sender, RoutedEventArgs e)
    {
        var name = (sender as Button)?.Tag as string ?? "This feature";

        if (TopLevel.GetTopLevel(this) is Window owner)
            await new MessageDialog(name, $"{name} isn't built yet.").ShowDialog(owner);
    }
}