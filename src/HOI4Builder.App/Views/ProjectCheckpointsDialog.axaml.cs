using Avalonia.Controls;
using Avalonia.Interactivity;
using HOI4Builder.App.ViewModels;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.Views;

// returns the path of the checkpoint to restore, or null if the user just closed it.
public partial class ProjectCheckpointsDialog : Window
{
    public ProjectCheckpointsDialog() : this(new ModProject { FilePath = "design-time.modpr" })
    {
    }

    public ProjectCheckpointsDialog(ModProject project)
    {
        InitializeComponent();
        DataContext = new ProjectCheckpointsDialogViewModel(project);
    }

    private ProjectCheckpointsDialogViewModel Vm => (ProjectCheckpointsDialogViewModel)DataContext!;

    private async void OnRestore(object? sender, RoutedEventArgs e)
    {
        if (Vm.Selected is not { } item)
            return;

        var ok = await new ConfirmDialog("Restore checkpoint",
            $"Replace the open project with \"{item.Label}\" ({item.Created})?\n\n" +
            "What is open now is saved as a \"Before restore\" checkpoint first, so you can go back.",
            "Restore").ShowDialog<bool>(this);

        if (ok)
            Close(item.Path);
    }

    private async void OnDelete(object? sender, RoutedEventArgs e)
    {
        if (Vm.Selected is not { } item)
            return;

        var ok = await new ConfirmDialog("Delete checkpoint",
            $"Delete \"{item.Label}\" ({item.Created})? This can't be undone.",
            "Delete").ShowDialog<bool>(this);

        if (ok)
            Vm.DeleteSelectedCommand.Execute(null);
    }
    private void OnClose(object? sender, RoutedEventArgs e) => Close((string?)null);
}