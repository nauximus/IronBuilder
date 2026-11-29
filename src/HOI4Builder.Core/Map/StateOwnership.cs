using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.Core.Map;

// Who holds a state when the game starts. Controller null means the owner controls it.
// Cores and claims are kept sorted and distinct, so two values compare equal by content.
public sealed class StateOwnership : IEquatable<StateOwnership>
{
    public StateOwnership(string owner, string? controller, IEnumerable<string> cores, IEnumerable<string> claims)
    {
        Owner = owner;
        Controller = controller == owner ? null : controller;
        Cores = Normalize(cores);
        Claims = Normalize(claims);
    }

    public string Owner { get; }
    public string? Controller { get; }
    public IReadOnlyList<string> Cores { get; }
    public IReadOnlyList<string> Claims { get; }

    // who actually holds it at the start
    public string EffectiveController => Controller ?? Owner;

    public static StateOwnership? FromState(StateInfo state) =>
        state.Owner is null ? null : new StateOwnership(state.Owner, state.Controller, state.Cores, state.Claims);

    public StateOwnership WithOwner(string owner) => new(owner, Controller, Cores, Claims);
    public StateOwnership WithController(string? controller) => new(Owner, controller, Cores, Claims);
    public StateOwnership WithCore(string tag, bool present) => new(Owner, Controller, Toggle(Cores, tag, present), Claims);
    public StateOwnership WithClaim(string tag, bool present) => new(Owner, Controller, Cores, Toggle(Claims, tag, present));

    private static IEnumerable<string> Toggle(IEnumerable<string> list, string tag, bool present) =>
        present ? list.Append(tag) : list.Where(t => t != tag);

    private static IReadOnlyList<string> Normalize(IEnumerable<string> tags) =>
        tags.Where(t => !string.IsNullOrWhiteSpace(t)).Distinct().OrderBy(t => t, StringComparer.Ordinal).ToList();

    public IEnumerable<string> AllTags() =>
        new[] { Owner }.Concat(Controller is null ? Array.Empty<string>() : new[] { Controller }).Concat(Cores).Concat(Claims).Distinct();

    public bool Equals(StateOwnership? other) =>
        other is not null && Owner == other.Owner && Controller == other.Controller
        && Cores.SequenceEqual(other.Cores) && Claims.SequenceEqual(other.Claims);

    public override bool Equals(object? obj) => Equals(obj as StateOwnership);

    public override int GetHashCode() => HashCode.Combine(Owner, Controller, Cores.Count, Claims.Count);
}

public static class StateEditing
{
    // What the state looks like with the project's edits applied.
    public static StateOwnership? Effective(ModProject project, StateInfo state) =>
        project.StateEdits.TryGetValue(state.Id, out var edit) ? edit : StateOwnership.FromState(state);

    // A command that changes one state, or null when nothing would change. When the result
    // matches the game's own file again, the edit is removed instead of stored.
    public static IEditCommand? Change(ModProject project, StateInfo state, Func<StateOwnership, StateOwnership> change, string description)
    {
        var current = Effective(project, state);
        if (current is null)
            return null;    // a state with no owner in its file can't be edited this way

        var next = change(current);
        if (next.Equals(current))
            return null;

        var stored = next.Equals(StateOwnership.FromState(state)) ? null : next;
        return new SetStateOwnershipCommand(project, state.Id, stored, description);
    }

    // Several changes (one brush stroke) as one undo step; null when nothing changes.
    public static IEditCommand? Combine(IEnumerable<IEditCommand?> commands, string description)
    {
        var list = commands.OfType<IEditCommand>().ToList();
        return list.Count switch
        {
            0 => null,
            1 => list[0],
            _ => new CompositeCommand(description, list),
        };
    }
}

// Stores (or with null, removes) the project's edit for one state.
public sealed class SetStateOwnershipCommand : IEditCommand
{
    private readonly ModProject _project;
    private readonly int _stateId;
    private readonly StateOwnership? _old;
    private readonly StateOwnership? _new;

    public SetStateOwnershipCommand(ModProject project, int stateId, StateOwnership? value, string description)
    {
        _project = project;
        _stateId = stateId;
        _old = project.StateEdits.GetValueOrDefault(stateId);
        _new = value;
        Description = description;
    }

    public string Description { get; }

    public void Do() => Set(_new);

    public void Undo() => Set(_old);

    private void Set(StateOwnership? value)
    {
        if (value is null)
            _project.StateEdits.Remove(_stateId);
        else
            _project.StateEdits[_stateId] = value;
    }
}
