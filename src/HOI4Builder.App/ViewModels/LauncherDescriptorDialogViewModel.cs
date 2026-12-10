using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.ViewModels;

public partial class LauncherDescriptorDialogViewModel : ViewModelBase
{
    public LauncherDescriptorDialogViewModel(ModProject project)
    {
        _replacePaths = ImportedMod.ReplacePaths(project, string.IsNullOrWhiteSpace(project.ExportFolder) ? null : Path.Combine(project.ExportFolder, project.ModId));
        ModName = project.Name;
        SupportedVersion = project.GameVersion;
        _version = project.ModVersion ?? "";
        Tags = new ObservableCollection<string>(project.Tags);
        Tags.CollectionChanged += (_, _) => OnPropertyChanged(nameof(Preview));
    }

    private readonly List<string> _replacePaths;

    // Read-only here, edited on the Overview page.
    public string ModName { get; }
    public string SupportedVersion { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Preview))]
    private string _version;

    public ObservableCollection<string> Tags { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddTagCommand))]
    private string _newTag = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveTagCommand))]
    private string? _selectedTag;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTagError))]
    private string? _tagError;

    public bool HasTagError => TagError != null;

    // Blank means "use the exporter's default", which is stored as null.
    public string? ResultVersion => string.IsNullOrWhiteSpace(Version) ? null : Version.Trim();

    // Exactly what the exporter will write to descriptor.mod.
    public string Preview
    {
        get
        {
            var temp = new ModProject { Name = ModName, GameVersion = SupportedVersion, ModVersion = ResultVersion };
            temp.Tags.AddRange(Tags);
            return ModExporter.BuildDescriptor(temp, null, _replacePaths).TrimEnd();
        }
    }

    private bool CanAddTag() => !string.IsNullOrWhiteSpace(NewTag);

    [RelayCommand(CanExecute = nameof(CanAddTag))]
    private void AddTag()
    {
        var tag = NewTag.Trim();

        if (tag.Contains('"'))
        {
            TagError = "Tags cannot contain quotation marks.";
            return;
        }

        if (Tags.Any(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase)))
        {
            TagError = "That tag is already in the list.";
            return;
        }

        Tags.Add(tag);
        NewTag = "";
        TagError = null;
    }

    private bool CanRemoveTag() => SelectedTag != null;

    [RelayCommand(CanExecute = nameof(CanRemoveTag))]
    private void RemoveTag()
    {
        if (SelectedTag is { } tag)
            Tags.Remove(tag);

        TagError = null;
    }
}