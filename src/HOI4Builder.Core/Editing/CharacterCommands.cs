using HOI4Builder.Core.Projects;

namespace HOI4Builder.Core.Editing;

public sealed class AddCharacterCommand : IEditCommand
{
    private readonly ModProject _project;
    private readonly Character _character;

    public AddCharacterCommand(ModProject project, Character character)
    {
        _project = project;
        _character = character;
    }

    public string Description => $"Add character {_character.Id}";
    public void Do() => _project.Characters.Add(_character);
    public void Undo() => _project.Characters.Remove(_character);
}

public sealed class RemoveCharacterCommand : IEditCommand
{
    private readonly ModProject _project;
    private readonly Character _character;
    private int _index = -1;

    public RemoveCharacterCommand(ModProject project, Character character)
    {
        _project = project;
        _character = character;
    }

    public string Description => $"Delete character {_character.Id}";

    public void Do()
    {
        _index = _project.Characters.IndexOf(_character);
        if (_index >= 0)
            _project.Characters.RemoveAt(_index);
    }

    public void Undo()
    {
        if (_index >= 0)
            _project.Characters.Insert(Math.Min(_index, _project.Characters.Count), _character);
    }
}
