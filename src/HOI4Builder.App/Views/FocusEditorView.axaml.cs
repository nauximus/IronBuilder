using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using HOI4Builder.Core.Focuses;
using HOI4Builder.App.ViewModels;

namespace HOI4Builder.App.Views;


public partial class FocusEditorView : UserControl
{
    private FocusEditorViewModel? _vm;
    public FocusEditorView()
    {
        InitializeComponent();
        Surface.SelectionChanged += focus => _vm?.SelectFocus(focus);
        Surface.Notice += text => _vm?.ShowNotice(text); 
        DataContextChanged += OnDataContextChanged;
    }

    private void OnAddFocus(object? sender, RoutedEventArgs e) => Surface.AddFocusInView();
    private void OnDeleteFocus(object? sender, RoutedEventArgs e) => Surface.DeleteSelected();
    private void OnAddPrerequisite(object? sender, RoutedEventArgs e) => Surface.BeginLink(LinkMode.AddPrerequisite);
    private void OnMakePrerequisiteOf(object? sender, RoutedEventArgs e) => Surface.BeginLink(LinkMode.MakePrerequisiteOf);
    private void OnExclusive(object? sender, RoutedEventArgs e) => Surface.BeginLink(LinkMode.Exclusive);
    private void OnResetView(object? sender, RoutedEventArgs e) => Surface.ResetView();

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_vm != null)
        {
            _vm.PropertyChanged -= OnVmPropertyChanged;
            _vm.FocusRequested -= OnFocusRequested;
        }

        _vm = DataContext as FocusEditorViewModel;
        if (_vm is null)
            return;
        
        Surface.History = _vm.Project.History;
        Surface.Tree = _vm.SelectedTree;
        _vm.PropertyChanged += OnVmPropertyChanged;
        _vm.FocusRequested += OnFocusRequested;

        // back on the page, or sent here by Review validation: show the focus that is being edited,
        // once the canvas has its size
        if (_vm.Properties is { } properties)
            Dispatcher.UIThread.Post(() => OnFocusRequested(properties.Focus), DispatcherPriority.Loaded);
    }

    private void OnFocusRequested(Focus focus) => Surface.Select(focus);

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
       if (e.PropertyName == nameof(FocusEditorViewModel.SelectedTree) && _vm != null)
            Surface.Tree = _vm.SelectedTree;

    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);

        if (_vm != null)
        {
            _vm.PropertyChanged -= OnVmPropertyChanged;
            _vm.FocusRequested -= OnFocusRequested;
        }

        Surface.History = null;
    }
}