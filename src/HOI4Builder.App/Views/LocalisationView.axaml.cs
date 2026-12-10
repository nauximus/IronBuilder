using Avalonia;
using Avalonia.Controls;
using HOI4Builder.App.ViewModels;

namespace HOI4Builder.App.Views;

public partial class LocalisationView : UserControl
{
    public LocalisationView() => InitializeComponent();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        (DataContext as LocalisationViewModel)?.SetActive(true);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        (DataContext as LocalisationViewModel)?.SetActive(false);
    }
}
