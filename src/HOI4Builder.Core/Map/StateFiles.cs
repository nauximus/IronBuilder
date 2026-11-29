using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Map;

// A state as the game (or a base mod) defines it in history/states. Ownership fields are
// the values at game start: entries directly in the state's history block. Dated blocks
// (1939.1.1 = { ... }) and conditional blocks are not read here and are never touched.
public sealed class StateInfo
{
    public int Id { get; init; }
    public string FileName { get; init; } = "";     // e.g. "64-Brandenburg.txt"
    public string SourceFolder { get; set; } = "";  // the game or mod folder the file came from
    public string NameKey { get; init; } = "";      // e.g. STATE_64
    public string Name { get; set; } = "";          // localised, falls back to the key
    public long Manpower { get; init; }
    public string Category { get; init; } = "";
    public bool Impassable { get; init; }
    public List<int> Provinces { get; } = new();

    public string? Owner { get; init; }
    public List<string> Cores { get; } = new();
    public List<string> Claims { get; } = new();
    public string? Controller { get; init; }

    // a state the project adds (MapEdits.NewStates); it has no file in the game
    public bool IsNew { get; init; }

    // manpower, category, resources, victory points and buildings as the file has them
    public StateDetails Details { get; set; } = StateDetails.Empty;

    public override string ToString() => $"{Id} {Name}";
}

public static class StateFiles
{
    public static StateInfo? Parse(string fileName, string text, List<string> warnings)
    {
        PdxBlock root;
        try
        {
            root = PdxParser.Parse(text);
        }
        catch (PdxParseException ex)
        {
            warnings.Add($"history/states/{fileName}: {ex.Message}");
            return null;
        }

        if (root.GetBlock("state") is not { } state || state.GetInt("id") is not { } id)
        {
            warnings.Add($"history/states/{fileName} has no state block with an id.");
            return null;
        }

        var history = state.GetBlock("history");

        var info = new StateInfo
        {
            Id = id,
            FileName = fileName,
            NameKey = state.GetString("name") ?? "",
            Manpower = long.TryParse(state.GetString("manpower"), out var mp) ? mp : 0,
            Category = state.GetString("state_category") ?? "",
            Impassable = state.Find("impassable")?.Value is PdxScalar { IsYes: true },
            Owner = history?.GetString("owner"),
            Controller = history?.GetString("controller"),
        };
        info.Name = info.NameKey;
        info.Details = StateDetails.Read(state);

        if (state.GetBlock("provinces") is { } provinces)
        {
            foreach (var p in provinces.BareScalars())
            {
                if (int.TryParse(p, out var pid))
                    info.Provinces.Add(pid);
            }
        }

        if (history != null)
        {
            info.Cores.AddRange(Strings(history, "add_core_of"));
            info.Claims.AddRange(Strings(history, "add_claim_by"));
        }

        return info;
    }

    private static IEnumerable<string> Strings(PdxBlock block, string key) =>
        block.FindAll(key).Select(e => e.Value).OfType<PdxScalar>().Select(s => s.Text).Distinct();

    // Reads every state file in <folder>/history/states, keyed by file name so that a mod's
    // file can replace the game's file of the same name.
    public static Dictionary<string, StateInfo> ReadFolder(string folder, List<string> warnings)
    {
        var result = new Dictionary<string, StateInfo>(StringComparer.Ordinal);
        var dir = Path.Combine(folder, "history", "states");
        if (!Directory.Exists(dir))
            return result;

        foreach (var file in Directory.EnumerateFiles(dir, "*.txt"))
        {
            var name = Path.GetFileName(file);
            try
            {
                if (Parse(name, File.ReadAllText(file), warnings) is { } state)
                {
                    state.SourceFolder = folder;
                    result[name] = state;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                warnings.Add($"history/states/{name} could not be read: {ex.Message}");
            }
        }

        return result;
    }
}
