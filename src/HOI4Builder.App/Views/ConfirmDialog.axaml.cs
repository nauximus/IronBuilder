using Avalonia.Controls;
using Avalonia.Interactivity;

namespace HOI4Builder.App.Views;

// Yes/no question. ShowDialog<bool> returns true only when the confirm button was pressed.
public partial class ConfirmDialog : Window
{
    public ConfirmDialog() : this("Confirm", "", "OK")
    {
    }

    public ConfirmDialog(string title, string text, string confirmLabel)
    {
        InitializeComponent();
        Title = title;
        Body.Text = text;
        ConfirmButton.Content = confirmLabel;
    }

    private void OnConfirm(object? sender, RoutedEventArgs e) => Close(true);
    private void OnCancel(object? sender, RoutedEventArgs e) => Close(false);
}
