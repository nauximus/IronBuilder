using HOI4Builder.Core.Projects;

namespace HOI4Builder.Core.Editing;

public sealed class AddSubjectCommand : IEditCommand
{
    private readonly Country _country;
    private readonly SubjectRelation _relation;

    public AddSubjectCommand(Country country, SubjectRelation relation)
    {
        _country = country;
        _relation = relation;
    }

    public string Description => $"Add subject {_relation.TargetTag} to {_country.Tag}";
    public void Do() => _country.Subjects.Add(_relation);
    public void Undo() => _country.Subjects.Remove(_relation);
}

public sealed class RemoveSubjectCommand : IEditCommand
{
    private readonly Country _country;
    private readonly SubjectRelation _relation;
    private int _index = -1;

    public RemoveSubjectCommand(Country country, SubjectRelation relation)
    {
        _country = country;
        _relation = relation;
    }

    public string Description => $"Remove subject {_relation.TargetTag} from {_country.Tag}";

    public void Do()
    {
        _index = _country.Subjects.IndexOf(_relation);
        if (_index >= 0)
            _country.Subjects.RemoveAt(_index);

    }

    public void Undo()
    {
        if (_index < 0)
            return;

        _country.Subjects.Insert(Math.Min(_index, _country.Subjects.Count), _relation);
    }
}