using System.Runtime.CompilerServices;
using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.Core.Map;

// A state the project adds. Its provinces are the provinces whose MapEdits.ProvinceState
// override names its id. At game start Owner owns it and has a core on it; further ownership
// changes go through StateEdits like for any other state.
public sealed record NewState(int Id, string Name, string Category, long Manpower, string Owner)
{
    public string NameKey => $"STATE_{Id}";

    public string FileName => $"{Id}-{SafeFileName(Name)}.txt";

    private static string SafeFileName(string name)
    {
        var bad = Path.GetInvalidFileNameChars().Concat(new[] { '"', '\'', '/', '\\', ':' }).ToHashSet();
        var clean = new string(name.Where(c => !bad.Contains(c) && !char.IsControl(c)).ToArray()).Trim();
        return clean.Length == 0 ? "New state" : clean;
    }
}

// The game's states together with the project's new ones.
public static class StateCatalog
{
    // one StateInfo per NewState value, so views that hold a StateInfo keep the same object
    // until the state itself is changed
    private static readonly ConditionalWeakTable<NewState, StateInfo> Infos = new();

    public static StateInfo InfoFor(NewState state) => Infos.GetValue(state, Create);

    private static StateInfo Create(NewState s)
    {
        var info = new StateInfo
        {
            Id = s.Id,
            FileName = s.FileName,
            NameKey = s.NameKey,
            Name = s.Name,
            Manpower = s.Manpower,
            Category = s.Category,
            Owner = s.Owner,
            IsNew = true,
        };
        info.Cores.Add(s.Owner);
        info.Details = new StateDetails(s.Manpower, s.Category, [], [], [], []);
        return info;
    }

    public static IEnumerable<StateInfo> NewStates(ModProject project) =>
        project.MapEdits.NewStates.Values.OrderBy(s => s.Id).Select(InfoFor);

    // every state by id; a new state never hides a game state of the same id (health warns)
    public static IReadOnlyDictionary<int, StateInfo> All(ModProject project, BaseGameIndex index)
    {
        if (project.MapEdits.NewStates.Count == 0)
            return index.States;

        var all = new Dictionary<int, StateInfo>(index.States);
        foreach (var info in NewStates(project))
            all.TryAdd(info.Id, info);
        return all;
    }

    // The provinces a state has with the project's province moves applied: the file's list
    // minus provinces moved elsewhere, plus provinces moved in. Needs no loaded map.
    public static List<int> CurrentProvinces(ModProject project, StateInfo state)
    {
        var moves = project.MapEdits.ProvinceState;
        var result = state.Provinces.Where(p => !moves.TryGetValue(p, out var to) || to == state.Id).ToList();
        result.AddRange(moves.Where(m => m.Value == state.Id && !state.Provinces.Contains(m.Key)).Select(m => m.Key));
        result.Sort();
        return result;
    }

    // HOI4 needs state ids 1..N with no gaps, so a new state always comes right after the highest.
    public static int NextStateId(IEnumerable<int> existing) => existing.DefaultIfEmpty(0).Max() + 1;
}

public static class StateOperations
{
    public const string DefaultCategory = "rural";

    // Adds a state holding one province (taken out of the state it was in).
    public static (int Id, IEditCommand Command) CreateState(ModProject project, MapData map, int province, string owner, string? name = null) =>
        CreateState(project, map, new[] { province }, owner, name);

    // Adds a state holding the given provinces, taken out of the states they were in. The
    // category is the one most of them had; manpower is each old state's per-province share.
    public static (int Id, IEditCommand Command) CreateState(
        ModProject project, MapData map, IReadOnlyCollection<int> provinces, string owner, string? name = null)
    {
        int id = StateCatalog.NextStateId(map.States.Select(s => s.Id));

        long manpower = 0;
        var sources = new List<StateInfo>();
        foreach (var province in provinces)
        {
            if (map.StateOfProvince(province) is not { } source)
                continue;
            sources.Add(source);
            if (source.Manpower > 0)
                manpower += source.Manpower / Math.Max(1, map.ProvincesOf(source).Count);
        }
        manpower = manpower == 0 ? 1000 : Math.Max(100, (long)Math.Round(manpower / 100.0) * 100);

        var category = sources.Where(s => !string.IsNullOrWhiteSpace(s.Category))
            .GroupBy(s => s.Category).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();

        var state = new NewState(
            id,
            string.IsNullOrWhiteSpace(name) ? $"New state {id}" : name.Trim(),
            category ?? DefaultCategory,
            manpower,
            owner);

        var edits = project.MapEdits;
        var commands = new List<IEditCommand>
        {
            new SetProvinceValueCommand<NewState>(edits, edits.NewStates, id, true, state, "Add state"),
        };
        foreach (var province in provinces)
            commands.AddRange(MapOperations.OverrideCommands(map, edits, province, id, null));
        return (id, new CompositeCommand($"New state {id}", commands));
    }

    // The land provinces with more than half their pixels inside a closed outline (map pixel
    // coordinates; the last point joins the first).
    public static List<int> LandProvincesInside(MapData map, IReadOnlyList<(double X, double Y)> outline)
    {
        var result = new List<int>();
        if (outline.Count < 3)
            return result;

        int w = map.Provinces.Width;
        var ids = map.Provinces.Ids;
        var inside = new Dictionary<int, int>();
        Polygon.Scan(outline, w, map.Provinces.Height, (y, x0, x1) =>
        {
            for (int x = x0; x <= x1; x++)
            {
                int id = ids[y * w + x];
                inside[id] = inside.GetValueOrDefault(id) + 1;
            }
        });

        var counts = map.Provinces.PixelCounts;
        foreach (var (id, n) in inside)
        {
            if (id > 0 && id < counts.Length && n * 2 > counts[id] && id < map.TableSize
                && map.DefinitionById[id] is { Kind: ProvinceKind.Land })
                result.Add(id);
        }
        result.Sort();
        return result;
    }

    // Changes a new state's name, category or manpower; null when nothing changes.
    public static IEditCommand? Update(ModProject project, NewState updated, string description)
    {
        var edits = project.MapEdits;
        if (!edits.NewStates.TryGetValue(updated.Id, out var current) || current == updated)
            return null;
        return new SetProvinceValueCommand<NewState>(edits, edits.NewStates, updated.Id, true, updated, description);
    }

    // Removes a new state. Its provinces go back to the states the game has them in (new
    // provinces to no state), and the new states after it move down one id so ids stay without gaps.
    public static IEditCommand? Delete(ModProject project, int id)
    {
        var edits = project.MapEdits;
        if (!edits.NewStates.TryGetValue(id, out var removed))
            return null;

        int Shift(int stateId) => stateId > id && edits.NewStates.ContainsKey(stateId) ? stateId - 1 : stateId;

        var states = new Dictionary<int, NewState>();
        foreach (var (key, s) in edits.NewStates)
        {
            if (key == id)
                continue;
            int to = Shift(key);
            states[to] = to == key ? s : s with { Id = to };
        }

        var provinceState = new Dictionary<int, int>();
        foreach (var (province, stateId) in edits.ProvinceState)
        {
            if (stateId != id)
                provinceState[province] = Shift(stateId);
        }

        var ownership = new Dictionary<int, StateOwnership>();
        foreach (var (stateId, o) in project.StateEdits)
        {
            if (stateId != id)
                ownership[Shift(stateId)] = o;
        }

        var details = new Dictionary<int, StateDetails>();
        foreach (var (stateId, d) in project.StateDetailEdits)
        {
            if (stateId != id)
                details[Shift(stateId)] = d;
        }

        return new ReplaceStatesCommand(project, states, provinceState, ownership, details, $"Delete state {removed.Name}");
    }
}

// Swaps the project's new states, province-to-state overrides, ownership and detail edits
// for new sets in one step (deleting a state renumbers the ones after it).
public sealed class ReplaceStatesCommand : IEditCommand
{
    private readonly ModProject _project;
    private readonly Snapshot _before;
    private readonly Snapshot _after;

    private sealed record Snapshot(
        Dictionary<int, NewState> States,
        Dictionary<int, int> Provinces,
        Dictionary<int, StateOwnership> Ownership,
        Dictionary<int, StateDetails> Details);

    public ReplaceStatesCommand(
        ModProject project,
        Dictionary<int, NewState> states,
        Dictionary<int, int> provinceState,
        Dictionary<int, StateOwnership> ownership,
        Dictionary<int, StateDetails> details,
        string description)
    {
        _project = project;
        _before = new Snapshot(new(project.MapEdits.NewStates), new(project.MapEdits.ProvinceState), new(project.StateEdits), new(project.StateDetailEdits));
        _after = new Snapshot(states, provinceState, ownership, details);
        Description = description;
    }

    public string Description { get; }

    public void Do() => Apply(_after);

    public void Undo() => Apply(_before);

    private void Apply(Snapshot value)
    {
        Copy(value.States, _project.MapEdits.NewStates);
        Copy(value.Provinces, _project.MapEdits.ProvinceState);
        Copy(value.Ownership, _project.StateEdits);
        Copy(value.Details, _project.StateDetailEdits);
        _project.MapEdits.Revision++;
    }

    private static void Copy<TValue>(Dictionary<int, TValue> from, Dictionary<int, TValue> to)
    {
        to.Clear();
        foreach (var (k, v) in from)
            to[k] = v;
    }
}
