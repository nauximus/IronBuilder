using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using HOI4Builder.App.ViewModels;

namespace HOI4Builder.App.Views;

public partial class SpiritsView : UserControl
{
    private static readonly FilePickerFileType Images = new("Spirit pictures") { Patterns = new[] { "*.dds", "*.png", "*.tga" } };

    public SpiritsView() => InitializeComponent();

    private SpiritsViewModel? Page => DataContext as SpiritsViewModel;
    private SpiritEditorViewModel? Editor => Page?.Editor;

    // the suggestion boxes are bound one way, so typing makes no edit until you leave the box or pick a suggestion
    private void OnPictureLostFocus(object? sender, RoutedEventArgs e) => CommitPicture(sender);
    private void OnPictureDropDownClosed(object? sender, System.EventArgs e) => CommitPicture(sender);

    private void CommitPicture(object? sender)
    {
        if (sender is AutoCompleteBox box && Editor is { } editor)
            editor.Picture = box.Text ?? "";
    }

    // the key box works like a drop-down: focusing it lists every modifier
    private void OnModifierKeyGotFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is AutoCompleteBox { IsDropDownOpen: false } box)
            box.IsDropDownOpen = true;
    }

    private void OnModifierKeyLostFocus(object? sender, RoutedEventArgs e) => CommitModifierKey(sender);

    // closing the list after a pick sets the key; closing it while typing waits for the box to lose focus
    private void OnModifierKeyDropDownClosed(object? sender, System.EventArgs e)
    {
        if (sender is AutoCompleteBox { SelectedItem: ModifierOption })
            CommitModifierKey(sender);
    }

    private static void CommitModifierKey(object? sender)
    {
        if (sender is AutoCompleteBox { DataContext: ModifierRow row } box)
            row.Key = box.Text ?? "";
    }

    private async void OnBrowsePicture(object? sender, RoutedEventArgs e)
    {
        if (Editor is not { } editor || TopLevel.GetTopLevel(this) is not { } top)
            return;

        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a spirit picture",
            AllowMultiple = false,
            FileTypeFilter = new[] { Images, FilePickerFileTypes.All },
        });

        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
            editor.Picture = path;
    }

    // starting spirits: pick from the list, or type an id and press Enter
    private void OnStartingKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        CommitStarting();
        e.Handled = true;
    }

    private void OnStartingDropDownClosed(object? sender, System.EventArgs e)
    {
        if (StartingBox.SelectedItem is SpiritOption)
            CommitStarting();
    }

    private void CommitStarting()
    {
        if (Page is not { } page)
            return;
        var picked = StartingBox.SelectedItem;
        if (page.AddStarting(picked, picked is null ? StartingBox.Text : null))
        {
            StartingBox.SelectedItem = null;
            StartingBox.Text = "";
        }
    }
}
