using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using HOI4Builder.App.ViewModels;

namespace HOI4Builder.App.Views;

// The picture box of a decision, category, event or law: a game sprite or an image from this computer.
public partial class ItemPictureView : UserControl
{
    public ItemPictureView() => InitializeComponent();

    private async void OnBrowse(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ScriptItemViewModel editor || TopLevel.GetTopLevel(this) is not { } top)
            return;

        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a picture",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Pictures") { Patterns = new[] { "*.dds", "*.png", "*.tga" } },
                FilePickerFileTypes.All,
            },
        });

        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
            editor.Picture = path;
    }
}
