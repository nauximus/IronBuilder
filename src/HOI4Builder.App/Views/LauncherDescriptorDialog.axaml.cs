using Avalonia.Controls;
using Avalonia.Interactivity;
using HOI4Builder.App.ViewModels;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.Views;

public partial class LauncherDescriptorDialog : Window
{
    public LauncherDescriptorDialog() : this(new ModProject())
    {
    }

    public LauncherDescriptorDialog(ModProject project)
    {
        InitializeComponent();
        DataContext = new LauncherDescriptorDialogViewModel(project);
    }

    public LauncherDescriptorDialogViewModel Vm => (LauncherDescriptorDialogViewModel)DataContext!;

    private void OnSave(object? sender, RoutedEventArgs e) => Close(true);

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(false);
}