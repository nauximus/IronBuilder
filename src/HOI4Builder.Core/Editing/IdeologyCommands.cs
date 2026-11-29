using HOI4Builder.Core.Projects;

namespace HOI4Builder.Core.Editing;

public sealed class AddIdeologyCommand : IEditCommand
{
    private readonly ModProject _project;
    private readonly IdeologyGroup _group;

    public AddIdeologyCommand(ModProject project, IdeologyGroup group)
    {
        _project = project;
        _group = group;
    }

    public string Description => $"Add ideology {_group.Id}";

    public void Do() => _project.Ideologies.Add(_group);
    public void Undo() => _project.Ideologies.Remove(_group);
}

public sealed class RemoveIdeologyCommand : IEditCommand
{
    private readonly ModProject _project;
    private readonly IdeologyGroup _group;
    private int _index = -1;

    public RemoveIdeologyCommand(ModProject project, IdeologyGroup group)
    {
        _project = project;
        _group = group;
    }

    public string Description => $"Remove ideology {_group.Id}";

    public void Do()
    {
        _index = _project.Ideologies.IndexOf(_group);
        _project.Ideologies.RemoveAt(_index);
    }

    public void Undo() => _project.Ideologies.Insert(_index, _group);
}

// "Load from game": swaps the whole list in one undoable step.
public sealed class ReplaceIdeologiesCommand : IEditCommand
{
    private readonly ModProject _project;
    private readonly List<IdeologyGroup> _before;
    private readonly List<IdeologyGroup> _after;

    public ReplaceIdeologiesCommand(ModProject project, IEnumerable<IdeologyGroup> after, string description)
    {
        _project = project;
        _before = project.Ideologies.ToList();
        _after = after.ToList();
        Description = description;
    }

    public string Description { get; }

    public void Do() => Set(_after);
    public void Undo() => Set(_before);

    private void Set(List<IdeologyGroup> groups)
    {
        _project.Ideologies.Clear();
        _project.Ideologies.AddRange(groups);
    }
}

public sealed class AddSubIdeologyCommand : IEditCommand
{
    private readonly IdeologyGroup _group;
    private readonly SubIdeology _sub;

    public AddSubIdeologyCommand(IdeologyGroup group, SubIdeology sub)
    {
        _group = group;
        _sub = sub;
    }

    public string Description => $"Add sub-ideology {_sub.Id} to {_group.Id}";

    public void Do() => _group.SubIdeologies.Add(_sub);
    public void Undo() => _group.SubIdeologies.Remove(_sub);
}

public sealed class RemoveSubIdeologyCommand : IEditCommand
{
    private readonly IdeologyGroup _group;
    private readonly SubIdeology _sub;
    private int _index = -1;

    public RemoveSubIdeologyCommand(IdeologyGroup group, SubIdeology sub)
    {
        _group = group;
        _sub = sub;
    }

    public string Description => $"Remove sub-ideology {_sub.Id} from {_group.Id}";

    public void Do()
    {
        _index = _group.SubIdeologies.IndexOf(_sub);
        _group.SubIdeologies.RemoveAt(_index);
    }

    public void Undo() => _group.SubIdeologies.Insert(_index, _sub);
}

// Sets one rule to yes, no or not set (null removes it).
public sealed class SetIdeologyRuleCommand : IEditCommand
{
    private readonly IdeologyGroup _group;
    private readonly string _rule;
    private readonly bool? _before;
    private readonly bool? _after;

    public SetIdeologyRuleCommand(IdeologyGroup group, string rule, bool? value)
    {
        _group = group;
        _rule = rule;
        _before = group.Rules.TryGetValue(rule, out var current) ? current : null;
        _after = value;
    }

    public string Description => $"Set {_rule} of {_group.Id}";

    public void Do() => Set(_after);
    public void Undo() => Set(_before);

    private void Set(bool? value)
    {
        if (value is { } v)
            _group.Rules[_rule] = v;
        else
            _group.Rules.Remove(_rule);
    }
}
