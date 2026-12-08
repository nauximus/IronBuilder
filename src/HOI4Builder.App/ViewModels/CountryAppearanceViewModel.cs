using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;
using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.ViewModels;

public enum FlagSize { Large, Medium, Small }

public sealed record CultureOption(string Id, string Display);

// One flag (the country's own, one per ideology, one per identity) and its three image files.
public sealed partial class FlagRowViewModel : ViewModelBase
{
    private readonly CountryAppearanceViewModel _owner;

    public FlagRowViewModel(CountryAppearanceViewModel owner, string name, string label)
    {
        _owner = owner;
        Name = name;
        Label = label;
    }

    // file name without .tga, e.g. TST_fascism
    public string Name { get; }
    public string Label { get; }

    private FlagFiles Files => _owner.FilesFor(Name);

    public string LargeText => Show(Files.Large);
    public string MediumText => Show(Files.Medium);
    public string SmallText => Show(Files.Small);
    public string? LargeTip => Files.Large;
    public string? MediumTip => Files.Medium;
    public string? SmallTip => Files.Small;
    public bool HasLarge => !string.IsNullOrWhiteSpace(Files.Large);
    public bool HasMedium => !string.IsNullOrWhiteSpace(Files.Medium);
    public bool HasSmall => !string.IsNullOrWhiteSpace(Files.Small);

    public void SetFile(FlagSize size, string? path) => _owner.SetFlagFile(Name, size, path);

    [RelayCommand] private void ClearLarge() => SetFile(FlagSize.Large, null);
    [RelayCommand] private void ClearMedium() => SetFile(FlagSize.Medium, null);
    [RelayCommand] private void ClearSmall() => SetFile(FlagSize.Small, null);

    public void Refresh() => OnPropertyChanged(string.Empty);

    private static string Show(string? path) => string.IsNullOrWhiteSpace(path) ? "-" : Path.GetFileName(path);
}

// Appearance tab: graphical culture, map colour and flags.
public sealed class CountryAppearanceViewModel : CountryTabViewModel
{
    private readonly ModProject _project;

    public CountryAppearanceViewModel(Country country, ModProject project) : base(country, project.History)
    {
        _project = project;
        Sync();
    }

    public ObservableCollection<CultureOption> CultureOptions { get; } = new();
    public ObservableCollection<CultureOption> Culture2dOptions { get; } = new();

    public CultureOption? SelectedCulture
    {
        get => CultureOptions.FirstOrDefault(o => o.Id == Country.GraphicalCulture);
        set
        {
            if (value is not null)
                Apply($"Set {Country.Tag}'s graphical culture", () => Country.GraphicalCulture,
                    x => Country.GraphicalCulture = x, value.Id);
        }
    }

    public CultureOption? SelectedCulture2d
    {
        get => Culture2dOptions.FirstOrDefault(o => o.Id == Country.GraphicalCulture2d);
        set
        {
            if (value is not null)
                Apply($"Set {Country.Tag}'s 2D graphical culture", () => Country.GraphicalCulture2d,
                    x => Country.GraphicalCulture2d = x, value.Id);
        }
    }

    // "#RRGGBB"; "R G B" is accepted too
    public string MapColor
    {
        get => $"#{Country.MapColor.R:X2}{Country.MapColor.G:X2}{Country.MapColor.B:X2}";
        set
        {
            if (!TryParseColor(value, out var color))
            {
                Error = "Enter the colour as #RRGGBB (e.g. #4A6B8C) or as three numbers from 0 to 255 (e.g. 74 107 140).";
                OnPropertyChanged();
                return;
            }

            Apply($"Set {Country.Tag}'s map colour", () => Country.MapColor, x => Country.MapColor = x, color);
            OnPropertyChanged();
        }
    }

    public string MapColorRgb => $"{Country.MapColor.R} {Country.MapColor.G} {Country.MapColor.B}";

    // the colour picker's value; one undo step per pick
    public Color MapColorValue
    {
        get => Color.FromRgb(Country.MapColor.R, Country.MapColor.G, Country.MapColor.B);
        set
        {
            Error = null;
            Apply($"Set {Country.Tag}'s map colour", () => Country.MapColor, x => Country.MapColor = x, new Rgb(value.R, value.G, value.B));
            OnPropertyChanged(nameof(MapColor));
            OnPropertyChanged(nameof(MapColorRgb));
            OnPropertyChanged(nameof(MapColorBrush));
        }
    }

    public IBrush MapColorBrush => new SolidColorBrush(Color.FromRgb(Country.MapColor.R, Country.MapColor.G, Country.MapColor.B));

    public ObservableCollection<FlagRowViewModel> Flags { get; } = new();

    internal FlagFiles FilesFor(string name) => Country.Flags.GetValueOrDefault(name) ?? new FlagFiles();

    internal void SetFlagFile(string name, FlagSize size, string? path)
    {
        var files = FilesFor(name).Copy();
        switch (size)
        {
            case FlagSize.Large: files.Large = path; break;
            case FlagSize.Medium: files.Medium = path; break;
            case FlagSize.Small: files.Small = path; break;
        }

        var description = path is null
            ? $"Clear the {size.ToString().ToLowerInvariant()} {name} flag"
            : $"Set the {size.ToString().ToLowerInvariant()} {name} flag";

        Error = null;
        History.Execute(files.IsEmpty
            ? DictionaryEntryCommand<string, FlagFiles>.Remove(description, Country.Flags, name)
            : DictionaryEntryCommand<string, FlagFiles>.Set(description, Country.Flags, name, files));
    }

    protected override void OnHistoryChanged()
    {
        Sync();
        base.OnHistoryChanged();
    }

    internal static bool TryParseColor(string? text, out Rgb color)
    {
        color = default;
        var s = (text ?? "").Trim();

        if (s.StartsWith('#') && s.Length == 7
            && int.TryParse(s.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex))
        {
            color = new Rgb((byte)(hex >> 16), (byte)(hex >> 8), (byte)hex);
            return true;
        }

        var parts = s.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 3 && parts.All(p => byte.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out _)))
        {
            color = new Rgb(byte.Parse(parts[0], CultureInfo.InvariantCulture),
                byte.Parse(parts[1], CultureInfo.InvariantCulture),
                byte.Parse(parts[2], CultureInfo.InvariantCulture));
            return true;
        }

        return false;
    }

    private void Sync()
    {
        SyncOptions(CultureOptions, GameLists.GraphicalCultures, Country.GraphicalCulture, CountryExporter.DefaultGraphicalCulture);
        SyncOptions(Culture2dOptions, GameLists.GraphicalCultures2d, Country.GraphicalCulture2d, CountryExporter.DefaultGraphicalCulture2d);

        // one flag for the country, one per ideology, one per identity, then any others it has files for
        var wanted = new List<(string Name, string Label)> { (Country.Tag, $"{Country.Tag} (default)") };
        wanted.AddRange(_project.Ideologies.Select(i => ($"{Country.Tag}_{i.Id}", $"{Country.Tag}_{i.Id}")));
        wanted.AddRange(Country.CosmeticIdentities.Where(i => GameLists.IsScriptId(i.Id)).Select(i => (i.Id, $"{i.Id} (identity)")));
        wanted.AddRange(Country.Flags.Keys
            .Where(k => wanted.All(w => w.Name != k))
            .OrderBy(k => k, StringComparer.Ordinal)
            .Select(k => (k, $"{k} (unused)")));
        wanted = wanted.GroupBy(w => w.Name).Select(g => g.First()).ToList();

        if (!Flags.Select(f => (f.Name, f.Label)).SequenceEqual(wanted))
        {
            Flags.Clear();
            foreach (var (name, label) in wanted)
                Flags.Add(new FlagRowViewModel(this, name, label));
        }
        else
        {
            foreach (var row in Flags)
                row.Refresh();
        }

        OnPropertyChanged(nameof(SelectedCulture));
        OnPropertyChanged(nameof(SelectedCulture2d));
    }

    private static void SyncOptions(ObservableCollection<CultureOption> target, IReadOnlyList<string> known, string current, string fallback)
    {
        var options = new List<CultureOption> { new("", $"Default ({fallback})") };
        options.AddRange(known.Select(k => new CultureOption(k, k)));
        if (current.Length > 0 && !known.Contains(current))
            options.Add(new CultureOption(current, current));   // a modded culture stays selectable

        if (target.SequenceEqual(options))
            return;

        target.Clear();
        foreach (var option in options)
            target.Add(option);
    }
}
