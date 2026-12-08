using HOI4Builder.Core.Projects;

namespace HOI4Builder.Core.Editing;

public sealed class AddSpiritCommand : IEditCommand
{
    private readonly ModProject _project;
    private readonly NationalSpirit _spirit;

    public AddSpiritCommand(ModProject project, NationalSpirit spirit)
    {
        _project = project;
        _spirit = spirit;
    }

    public string Description => $"Add national spirit {_spirit.Id}";
    public void Do() => _project.Spirits.Add(_spirit);
    public void Undo() => _project.Spirits.Remove(_spirit);
}

public sealed class RemoveSpiritCommand : IEditCommand
{
    private readonly ModProject _project;
    private readonly NationalSpirit _spirit;
    private int _index = -1;

    public RemoveSpiritCommand(ModProject project, NationalSpirit spirit)
    {
        _project = project;
        _spirit = spirit;
    }

    public string Description => $"Delete national spirit {_spirit.Id}";

    public void Do()
    {
        _index = _project.Spirits.IndexOf(_spirit);
        if (_index >= 0)
            _project.Spirits.RemoveAt(_index);
    }

    public void Undo()
    {
        if (_index >= 0)
            _project.Spirits.Insert(Math.Min(_index, _project.Spirits.Count), _spirit);
    }
}
