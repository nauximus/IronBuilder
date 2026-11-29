using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using HOI4Builder.App.ViewModels;

namespace HOI4Builder.App.Views;

public partial class CharactersView : UserControl
{
    private static readonly FilePickerFileType Images = new("Portrait images") { Patterns = new[] { "*.dds", "*.png", "*.tga" } };

    public CharactersView() => InitializeComponent();

    private CharacterEditorViewModel? Editor => (DataContext as CharactersViewModel)?.Editor;

    // the box is bound one way, so typing makes no edit until you leave it or pick a suggestion
    private void OnSubIdeologyLostFocus(object? sender, RoutedEventArgs e) => CommitSubIdeology(sender);

    private void OnSubIdeologyDropDownClosed(object? sender, System.EventArgs e) => CommitSubIdeology(sender);

    private void CommitSubIdeology(object? sender)
    {
        if (sender is AutoCompleteBox box && Editor is { } editor)
            editor.LeaderSubIdeology = box.Text ?? "";
    }

    private async void OnBrowsePortrait(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string slot } || Editor is not { } editor || TopLevel.GetTopLevel(this) is not { } top)
            return;

        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a portrait",
            AllowMultiple = false,
            FileTypeFilter = new[] { Images, FilePickerFileTypes.All },
        });

        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
            editor.SetPortraitFile(slot, path);
    }
}
