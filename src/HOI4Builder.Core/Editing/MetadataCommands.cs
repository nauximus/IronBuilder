using HOI4Builder.Core.Projects;

namespace HOI4Builder.Core.Editing;

public sealed class ResetAdvancedMetadataCommand : IEditCommand
{
    private readonly ModProject _project;
    private readonly string? _oldVersion;
    private readonly List<string> _oldTags;

    public ResetAdvancedMetadataCommand(ModProject project)
    {
        _project = project;
        _oldVersion = project.ModVersion;
        _oldTags = new List<string>(project.Tags);
    }

    public string Description => "Reset advanced metadata";

    public void Do()
    {
        _project.ModVersion = null;
        _project.Tags.Clear();
    }

    public void Undo()
    {
        _project.ModVersion = _oldVersion;
        _project.Tags.Clear();
        _project.Tags.AddRange(_oldTags);
    }
}

public sealed class EditLauncherDescriptorCommand : IEditCommand
{
    private readonly ModProject _project;
    private readonly string? _oldVersion;
    private readonly List<string> _oldTags;
    private readonly string? _newVersion;
    private readonly List<string> _newTags;

    public EditLauncherDescriptorCommand(ModProject project, string? newVersion, IEnumerable<string> newTags)
    {
        _project = project;
        _oldVersion = project.ModVersion;
        _oldTags = new List<string>(project.Tags);
        _newVersion = newVersion;
        _newTags = newTags.ToList();
    }

    public string Description => "Edit launcher descriptor";

    public void Do() => Apply(_newVersion, _newTags);

    public void Undo() => Apply(_oldVersion, _oldTags);

    private void Apply(string? version, List<string> tags)
    {
        _project.ModVersion = version;
        _project.Tags.Clear();
        _project.Tags.AddRange(tags);
    }
}