using Avalonia.Controls;
using Avalonia.Interactivity;
using HOI4Builder.App.ViewModels;

namespace HOI4Builder.App.Views;

public partial class BalancesView : UserControl
{
    public BalancesView() => InitializeComponent();

    private void OnOpenCategory(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is BalanceEditorViewModel { CategoryTarget: { } target }
            && TopLevel.GetTopLevel(this)?.DataContext is MainViewModel main)
            main.NavigateTo(target);
    }
}
