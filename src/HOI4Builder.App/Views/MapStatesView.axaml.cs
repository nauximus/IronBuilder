using Avalonia;
using Avalonia.Controls;
using HOI4Builder.App.ViewModels;

namespace HOI4Builder.App.Views;

public partial class MapStatesView : UserControl
{
    public MapStatesView() => InitializeComponent();

    // the states are read the first time the page is shown, not when the project opens
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        (DataContext as MapStatesViewModel)?.EnsureLoaded();
    }

    protected override void OnDataContextChanged(System.EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (TopLevel.GetTopLevel(this) != null)
            (DataContext as MapStatesViewModel)?.EnsureLoaded();
    }
}
