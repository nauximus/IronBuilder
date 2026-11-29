using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using HOI4Builder.App.ViewModels;

namespace HOI4Builder.App.Views;

public partial class CountriesView : UserControl
{
    private static readonly FilePickerFileType TgaFiles = new("TGA images") { Patterns = new[] { "*.tga" } };

    public CountriesView() => InitializeComponent();

    private CountriesViewModel? Vm => DataContext as CountriesViewModel;

    // the history editor saves its text as one undo step when you leave it
    private void OnHistoryLostFocus(object? sender, RoutedEventArgs e) => Vm?.History?.Commit();

    private async void OnBrowseFlag(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: FlagRowViewModel row, Tag: string sizeText }
            || !System.Enum.TryParse<FlagSize>(sizeText, out var size)
            || TopLevel.GetTopLevel(this) is not { } top)
            return;

        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = $"Choose the {sizeText.ToLowerInvariant()} {row.Name} flag",
            AllowMultiple = false,
            FileTypeFilter = new[] { TgaFiles, FilePickerFileTypes.All },
        });

        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
            row.SetFile(size, path);
    }
}
