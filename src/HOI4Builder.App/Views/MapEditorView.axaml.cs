using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using HOI4Builder.App.ViewModels;

namespace HOI4Builder.App.Views;

public partial class MapEditorView : UserControl
{
    private MapEditorViewModel? _vm;

    public MapEditorView()
    {
        InitializeComponent();
        Canvas.ProvinceClicked += id => _vm?.SelectProvince(id);
        Canvas.ProvinceHovered += id => _vm?.Hover(id);
        Canvas.Painted += (x, y, id) => _vm?.Paint(x, y, id);
        Canvas.PaintEnded += () => _vm?.EndStroke();
        Canvas.LassoDrawn += outline => _vm?.DrawShape(outline);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_vm != null)
        {
            _vm.PixelsChanged -= OnPixelsChanged;
            _vm.FocusRequested -= OnFocusRequested;
            _vm.PropertyChanged -= OnVmPropertyChanged;
        }

        _vm = DataContext as MapEditorViewModel;

        if (_vm != null)
        {
            _vm.PixelsChanged += OnPixelsChanged;
            _vm.FocusRequested += OnFocusRequested;
            _vm.PropertyChanged += OnVmPropertyChanged;
            Canvas.Provinces = _vm.Map?.Provinces;
            SyncTool();
            _vm.RepaintIfLoaded();
        }
    }

    // the map is read from disk the first time the page is shown, not when the project opens
    protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _vm?.EnsureLoaded();
    }

    private void OnVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MapEditorViewModel.Map))
            Canvas.Provinces = _vm?.Map?.Provinces;
        else if (e.PropertyName is nameof(MapEditorViewModel.IsPainting) or nameof(MapEditorViewModel.BrushOutline))
            SyncTool();
    }

    private void SyncTool()
    {
        Canvas.IsPainting = _vm?.IsPainting == true;
        Canvas.IsLasso = _vm?.IsLassoTool == true;
        Canvas.BrushRadius = _vm?.BrushOutline ?? -1;
    }

    private void OnPixelsChanged(int[] pixels, int width, int height, HOI4Builder.Core.Map.PixelBox? region) =>
        Canvas.SetPixels(pixels, width, height, region);

    private void OnFit(object? sender, RoutedEventArgs e) => Canvas.FitToView();

    // after a layout pass, so the canvas knows its size when the page has just opened
    private void OnFocusRequested(HOI4Builder.Core.Map.PixelBox box) =>
        Avalonia.Threading.Dispatcher.UIThread.Post(() => Canvas.ZoomTo(box), Avalonia.Threading.DispatcherPriority.Background);
}
