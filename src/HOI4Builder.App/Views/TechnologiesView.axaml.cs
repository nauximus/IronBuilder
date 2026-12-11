using Avalonia.Controls;
using HOI4Builder.App.ViewModels;

namespace HOI4Builder.App.Views;

public partial class TechnologiesView : UserControl
{
    public TechnologiesView()
    {
        InitializeComponent();
        Tree.NameOf = tech => (DataContext as TechnologiesViewModel)?.NameOf(tech) ?? tech.Id;
        Tree.Moved += (id, x, y) => (DataContext as TechnologiesViewModel)?.MoveTo(id, x, y);
    }
}
