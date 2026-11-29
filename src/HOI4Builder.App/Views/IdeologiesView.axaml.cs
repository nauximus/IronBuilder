using Avalonia.Controls;
using Avalonia.Interactivity;
using HOI4Builder.App.ViewModels;

namespace HOI4Builder.App.Views;

public partial class IdeologiesView : UserControl
{
    public IdeologiesView() => InitializeComponent();

    private IdeologiesViewModel? Vm => DataContext as IdeologiesViewModel;

    // Loading replaces the base-game ideologies, so edits made to them are asked about first.
    private async void OnLoadFromGame(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || TopLevel.GetTopLevel(this) is not Window owner)
            return;

        if (vm.LoadWouldOverwrite)
        {
            var ok = await new ConfirmDialog("Load from game",
                "Replace the base-game ideologies with the game's current definitions? " +
                "Changes made to them here are lost (you can undo this). The mod's own ideologies stay.",
                "Load").ShowDialog<bool>(owner);
            if (!ok)
                return;
        }

        await vm.LoadFromGame();
    }
}
