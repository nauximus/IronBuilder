using System.Globalization;
using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Projects;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Map;

public sealed record VictoryPoint(int Province, decimal Value);

public sealed record ProvinceBuilding(int Province, string Type, int Level);

// The parts of a state file the editor changes besides ownership: manpower, category,
// resources, and at game start (directly in history) victory points and buildings. Only
// plain "building = level" lines are modelled; scripted buildings (landmarks with
// allowed = { ... }) and dated blocks are left in the file as they are.
//
// Lists are kept sorted and without zero entries, so two values compare equal by content.
public sealed class StateDetails : IEquatable<StateDetails>
{
    public StateDetails(
        long manpower,
        string category,
        IEnumerable<KeyValuePair<string, decimal>> resources,
        IEnumerable<VictoryPoint> victoryPoints,
        IEnumerable<KeyValuePair<string, int>> stateBuildings,
        IEnumerable<ProvinceBuilding> provinceBuildings)
    {
        Manpower = Math.Max(0, manpower);
        Category = category;
        Resources = resources.Where(r => r.Value > 0).GroupBy(r => r.Key).Select(g => g.Last())
            .OrderBy(r => r.Key, StringComparer.Ordinal).ToList();
        VictoryPoints = victoryPoints.Where(v => v.Value > 0 && v.Province > 0).GroupBy(v => v.Province).Select(g => g.Last())
            .OrderBy(v => v.Province).ToList();
        StateBuildings = stateBuildings.Where(b => b.Value > 0).GroupBy(b => b.Key).Select(g => g.Last())
            .OrderBy(b => b.Key, StringComparer.Ordinal).ToList();
        ProvinceBuildings = provinceBuildings.Where(b => b.Level > 0 && b.Province > 0).GroupBy(b => (b.Province, b.Type)).Select(g => g.Last())
            .OrderBy(b => b.Province).ThenBy(b => b.Type, StringComparer.Ordinal).ToList();
    }

    public static readonly StateDetails Empty = new(0, "", [], [], [], []);

    public long Manpower { get; }
    public string Category { get; }
    public IReadOnlyList<KeyValuePair<string, decimal>> Resources { get; }
    public IReadOnlyList<VictoryPoint> VictoryPoints { get; }
    public IReadOnlyList<KeyValuePair<string, int>> StateBuildings { get; }
    public IReadOnlyList<ProvinceBuilding> ProvinceBuildings { get; }

    public StateDetails WithManpower(long manpower) => new(manpower, Category, Resources, VictoryPoints, StateBuildings, ProvinceBuildings);
    public StateDetails WithCategory(string category) => new(Manpower, category, Resources, VictoryPoints, StateBuildings, ProvinceBuildings);

    public StateDetails WithResource(string type, decimal amount) =>
        new(Manpower, Category, Resources.Where(r => r.Key != type).Append(new(type, amount)), VictoryPoints, StateBuildings, ProvinceBuildings);

    public StateDetails WithVictoryPoint(int province, decimal value) =>
        new(Manpower, Category, Resources, VictoryPoints.Where(v => v.Province != province).Append(new(province, value)), StateBuildings, ProvinceBuildings);

    public StateDetails WithStateBuilding(string type, int level) =>
        new(Manpower, Category, Resources, VictoryPoints, StateBuildings.Where(b => b.Key != type).Append(new(type, level)), ProvinceBuildings);

    public StateDetails WithProvinceBuilding(int province, string type, int level) =>
        new(Manpower, Category, Resources, VictoryPoints, StateBuildings,
            ProvinceBuildings.Where(b => b.Province != province || b.Type != type).Append(new(province, type, level)));

    public decimal ResourceOf(string type) => Resources.FirstOrDefault(r => r.Key == type).Value;
    public int LevelOf(string type) => StateBuildings.FirstOrDefault(b => b.Key == type).Value;

    public bool Equals(StateDetails? other) =>
        other is not null && Manpower == other.Manpower && Category == other.Category
        && Resources.SequenceEqual(other.Resources) && VictoryPoints.SequenceEqual(other.VictoryPoints)
        && StateBuildings.SequenceEqual(other.StateBuildings) && ProvinceBuildings.SequenceEqual(other.ProvinceBuildings);

    public override bool Equals(object? obj) => Equals(obj as StateDetails);

    public override int GetHashCode() => HashCode.Combine(Manpower, Category, Resources.Count, VictoryPoints.Count, StateBuildings.Count, ProvinceBuildings.Count);

    // ---- reading and writing the state file ----

    internal static StateDetails Read(PdxBlock state)
    {
        long manpower = long.TryParse(state.GetString("manpower"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var mp) ? mp : 0;
        var resources = new List<KeyValuePair<string, decimal>>();
        if (state.GetBlock("resources") is { } res)
        {
            foreach (var e in res.Entries)
            {
                if (e.Key is { } k && e.Value is PdxScalar s && Decimal(s.Text) is { } amount)
                    resources.Add(new(k, amount));
            }
        }

        var vps = new List<VictoryPoint>();
        var stateBuildings = new List<KeyValuePair<string, int>>();
        var provinceBuildings = new List<ProvinceBuilding>();

        if (state.GetBlock("history") is { } history)
        {
            foreach (var block in history.FindAll("victory_points").Select(e => e.Value).OfType<PdxBlock>())
            {
                var values = block.BareScalars().ToList();
                for (int i = 0; i + 1 < values.Count; i += 2)
                {
                    if (int.TryParse(values[i], out var p) && Decimal(values[i + 1]) is { } v)
                        vps.Add(new VictoryPoint(p, v));
                }
            }

            if (history.GetBlock("buildings") is { } buildings)
            {
                foreach (var e in buildings.Entries)
                {
                    if (e.Key is not { } key)
                        continue;
                    if (int.TryParse(key, out var province) && e.Value is PdxBlock inner)
                    {
                        foreach (var b in inner.Entries)
                        {
                            if (b.Key is { } type && b.Value is PdxScalar s && int.TryParse(s.Text, out var level))
                                provinceBuildings.Add(new ProvinceBuilding(province, type, level));
                        }
                    }
                    else if (e.Value is PdxScalar s && int.TryParse(s.Text, out var level))
                    {
                        stateBuildings.Add(new(key, level));
                    }
                }
            }
        }

        return new StateDetails(manpower, state.GetString("state_category") ?? "", resources, vps, stateBuildings, provinceBuildings);
    }

    private static decimal? Decimal(string text) =>
        decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;

    private static string Text(decimal value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    // Writes these details into a parsed state block in place: changed values are updated
    // where they stand, removed ones deleted and new ones added after their kind, so order,
    // comments and everything not modelled stay as they were.
    internal void WriteTo(PdxBlock state)
    {
        SetScalar(state, "manpower", Manpower.ToString(CultureInfo.InvariantCulture), after: "name");
        if (Category.Length > 0)
            SetScalar(state, "state_category", Category, after: "manpower");

        // resources = { steel = 24 }
        var resources = state.GetBlock("resources");
        if (resources is null && Resources.Count > 0)
        {
            resources = new PdxBlock();
            state.Entries.Insert(IndexAfter(state, "state_category", "manpower"), new PdxEntry("resources", resources));
        }
        if (resources != null)
        {
            bool hadEntries = resources.Entries.Count > 0;
            SyncScalars(resources, e => e.Key is { } k && e.Value is PdxScalar s && Decimal(s.Text) is not null,
                Resources.ToDictionary(r => r.Key, r => Text(r.Value)), atStart: false);
            if (hadEntries && resources.Entries.Count == 0)
                state.Entries.RemoveAll(e => ReferenceEquals(e.Value, resources));
        }

        if (state.GetBlock("history") is not { } history)
        {
            history = new PdxBlock();
            state.Entries.Insert(IndexAfter(state, "resources", "state_category", "manpower"), new PdxEntry("history", history));
        }

        WriteVictoryPoints(history);
        WriteBuildings(history);
    }

    private void WriteVictoryPoints(PdxBlock history)
    {
        var wanted = VictoryPoints.ToDictionary(v => v.Province, v => v.Value);
        int insertAt = -1;

        foreach (var entry in history.Entries.Where(e => e.Key == "victory_points" && e.Value is PdxBlock).ToList())
        {
            var block = (PdxBlock)entry.Value;
            var bare = block.Entries.Where(e => e.IsBare && e.Value is PdxScalar).ToList();
            for (int i = 0; i + 1 < bare.Count; i += 2)
            {
                var province = (PdxScalar)bare[i].Value;
                var value = (PdxScalar)bare[i + 1].Value;
                if (int.TryParse(province.Text, out var p) && wanted.Remove(p, out var v))
                {
                    if (Decimal(value.Text) != v)
                        value.Text = Text(v);
                }
                else if (Decimal(value.Text) != 0)
                {
                    block.Entries.Remove(bare[i]);
                    block.Entries.Remove(bare[i + 1]);
                }
            }

            if (!block.Entries.Any(e => e.IsBare))
                history.Entries.Remove(entry);
            else
                insertAt = history.Entries.IndexOf(entry) + 1;
        }

        if (insertAt < 0)
            insertAt = history.Entries.FindLastIndex(e => e.Key is "owner" or "controller" or "add_core_of" or "add_claim_by") + 1;

        foreach (var (province, value) in wanted.OrderBy(v => v.Key))
        {
            var block = new PdxBlock();
            block.AddBare(province.ToString(CultureInfo.InvariantCulture));
            block.AddBare(Text(value));
            history.Entries.Insert(insertAt++, new PdxEntry("victory_points", block));
        }
    }

    private void WriteBuildings(PdxBlock history)
    {
        var buildings = history.GetBlock("buildings");
        if (buildings is null)
        {
            if (StateBuildings.Count == 0 && ProvinceBuildings.Count == 0)
                return;
            buildings = new PdxBlock();
            int at = history.Entries.FindLastIndex(e => e.Key is "victory_points" or "owner" or "controller" or "add_core_of" or "add_claim_by") + 1;
            history.Entries.Insert(at, new PdxEntry("buildings", buildings));
        }

        bool hadEntries = buildings.Entries.Count > 0;
        static bool IsLevel(PdxEntry e) => e.Key is { } k && e.Value is PdxScalar s && int.TryParse(s.Text, out _);

        // state buildings: plain lines whose key is not a province id
        SyncScalars(buildings, e => IsLevel(e) && !int.TryParse(e.Key, out _),
            StateBuildings.ToDictionary(b => b.Key, b => b.Value.ToString(CultureInfo.InvariantCulture)), atStart: true);

        // province buildings: plain lines inside "<province> = { ... }"; scripted ones are kept
        var byProvince = ProvinceBuildings.GroupBy(b => b.Province)
            .ToDictionary(g => g.Key, g => g.ToDictionary(b => b.Type, b => b.Level.ToString(CultureInfo.InvariantCulture)));
        foreach (var entry in buildings.Entries.Where(e => e.Key is { } k && int.TryParse(k, out _) && e.Value is PdxBlock).ToList())
        {
            var inner = (PdxBlock)entry.Value;
            int province = int.Parse(entry.Key!, CultureInfo.InvariantCulture);
            bool innerHad = inner.Entries.Count > 0;
            SyncScalars(inner, IsLevel, byProvince.Remove(province, out var wanted) ? wanted : new(), atStart: false);
            if (innerHad && inner.Entries.Count == 0)
                buildings.Entries.Remove(entry);
        }
        foreach (var (province, wanted) in byProvince.OrderBy(p => p.Key))
        {
            var inner = new PdxBlock();
            foreach (var (type, level) in wanted)
                inner.Add(type, level);
            buildings.Entries.Add(new PdxEntry(province.ToString(CultureInfo.InvariantCulture), inner));
        }

        if (hadEntries && buildings.Entries.Count == 0)
            history.Entries.RemoveAll(e => ReferenceEquals(e.Value, buildings));
    }

    // Brings the "key = value" lines a block holds (those matching owned) in line with wanted:
    // values updated in place, lines no longer wanted removed, new ones added after the last
    // such line (or at the start / end of the block when there is none).
    private static void SyncScalars(PdxBlock block, Func<PdxEntry, bool> owned, Dictionary<string, string> wanted, bool atStart)
    {
        wanted = new Dictionary<string, string>(wanted);
        int last = -1;
        foreach (var entry in block.Entries.Where(owned).ToList())
        {
            if (wanted.Remove(entry.Key!, out var value))
            {
                if (((PdxScalar)entry.Value).Text != value
                    && !(Decimal(((PdxScalar)entry.Value).Text) is { } a && Decimal(value) is { } b && a == b))
                    entry.Value = new PdxScalar(value);
                last = block.Entries.IndexOf(entry);
            }
            else if (Decimal(((PdxScalar)entry.Value).Text) != 0)
            {
                block.Entries.Remove(entry);     // an explicit "= 0" means the same as no line, so it stays
            }
        }

        int at = last >= 0 ? last + 1 : atStart ? 0 : block.Entries.Count;
        foreach (var (key, value) in wanted.OrderBy(w => w.Key, StringComparer.Ordinal))
            block.Entries.Insert(at++, new PdxEntry(key, new PdxScalar(value)));
    }

    private static void SetScalar(PdxBlock block, string key, string value, string after)
    {
        if (block.Find(key) is { } entry)
        {
            if (entry.Value is not PdxScalar { } old || old.Text != value)
                entry.Value = new PdxScalar(value);
        }
        else
            block.Entries.Insert(IndexAfter(block, after), new PdxEntry(key, new PdxScalar(value)));
    }

    // the index right after the first of the keys found, else the end
    private static int IndexAfter(PdxBlock block, params string[] keys)
    {
        foreach (var key in keys)
        {
            int i = block.Entries.FindIndex(e => e.Key == key);
            if (i >= 0)
                return i + 1;
        }
        return block.Entries.Count;
    }
}

public static class StateDetailsEditing
{
    public static StateDetails Effective(ModProject project, StateInfo state) =>
        project.StateDetailEdits.TryGetValue(state.Id, out var edit) ? edit : state.Details;

    // A command for one change, or null when nothing changes. Back to the game's values
    // removes the edit.
    public static IEditCommand? Change(ModProject project, StateInfo state, Func<StateDetails, StateDetails> change, string description)
    {
        var current = Effective(project, state);
        var next = change(current);
        if (next.Equals(current))
            return null;
        return new SetStateDetailsCommand(project, state.Id, next.Equals(state.Details) ? null : next, description);
    }
}

public sealed class SetStateDetailsCommand : IEditCommand
{
    private readonly ModProject _project;
    private readonly int _stateId;
    private readonly StateDetails? _old;
    private readonly StateDetails? _new;

    public SetStateDetailsCommand(ModProject project, int stateId, StateDetails? value, string description)
    {
        _project = project;
        _stateId = stateId;
        _old = project.StateDetailEdits.GetValueOrDefault(stateId);
        _new = value;
        Description = description;
    }

    public string Description { get; }

    public void Do() => Set(_new);

    public void Undo() => Set(_old);

    private void Set(StateDetails? value)
    {
        if (value is null)
            _project.StateDetailEdits.Remove(_stateId);
        else
            _project.StateDetailEdits[_stateId] = value;
    }
}
