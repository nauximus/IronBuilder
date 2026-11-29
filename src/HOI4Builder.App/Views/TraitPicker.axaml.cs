using Avalonia.Controls;
using Avalonia.Input;
using HOI4Builder.App.ViewModels;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.Views;

// Chips for a character's traits and a box to add one: pick a game trait from the list,
// or type an id and press Enter.
public partial class TraitPicker : UserControl
{
    public TraitPicker() => InitializeComponent();

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        Commit();
        e.Handled = true;
    }

    // closing the list after a pick adds it; closing it any other way (Escape, focus loss) does not
    private void OnDropDownClosed(object? sender, System.EventArgs e)
    {
        if (Box.SelectedItem is TraitInfo)
            Commit();
    }

    private void Commit()
    {
        if (DataContext is not TraitListViewModel list)
            return;
        var picked = Box.SelectedItem;
        if (list.Add(picked, picked is null ? Box.Text : null))
        {
            Box.SelectedItem = null;
            Box.Text = "";
        }
    }
}
