using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// A national spirit the game defines (the "country" category of common/ideas).
public sealed record GameSpirit(string Id, string Name, string Picture, string File, IReadOnlyList<SpiritModifier> Modifiers)
{
    public string Display => Name.Length == 0 || Name == Id ? Id : $"{Name} ({Id})";
}

// A law the game defines, with its script.
public sealed record GameLaw(string Id, string Name, PdxBlock Body);

// A modifier key from the game's documentation/modifiers_documentation.md.
public sealed record GameModifier(string Key, string Categories, string Format);

// What the install folder offers for national spirits: its own spirits (for the starting-spirit
// picker and id clashes), idea sprites (for pictures and their previews) and modifier keys (for
// suggestions and the health check). Cached per install folder.
public static class GameSpirits
{
    private sealed record Catalog(
        IReadOnlyList<GameSpirit> Spirits,
        IReadOnlyDictionary<string, GameSpirit> ById,
        IReadOnlySet<string> AllIdeaIds,
        IReadOnlySet<string> Categories,
        IReadOnlyDictionary<string, IReadOnlyList<GameLaw>> Laws,
        IReadOnlyDictionary<string, string> Sprites,
        IReadOnlyList<GameModifier> Modifiers,
        IReadOnlyDictionary<string, GameModifier> ModifierByKey);

    private static readonly ConcurrentDictionary<string, Catalog> Cache = new();

    public static IReadOnlyList<GameSpirit> All(string? installFolder) =>
        Load(installFolder)?.Spirits ?? Array.Empty<GameSpirit>();

    public static GameSpirit? Find(string? installFolder, string id) =>
        Load(installFolder) is { } c && c.ById.TryGetValue(id, out var s) ? s : null;

    // every idea id the game defines in any category (spirits, advisors, laws, ...), so a mod
    // spirit with the same id would be a duplicate definition
    public static bool HasIdea(string? installFolder, string id) =>
        Load(installFolder) is { } c && c.AllIdeaIds.Contains(id);

    // an idea group the game defines (country, economy, political_advisor, ...)
    public static bool IsIdeaCategory(string? installFolder, string id) =>
        Load(installFolder) is { } c && c.Categories.Contains(id);

    // the game's law groups with their laws
    public static IReadOnlyDictionary<string, IReadOnlyList<GameLaw>> LawCategories(string? installFolder) =>
        Load(installFolder)?.Laws ?? new Dictionary<string, IReadOnlyList<GameLaw>>();

    // sprite key (the value of picture = ...) -> texture file relative to the install
    public static IReadOnlyDictionary<string, string> Sprites(string? installFolder) =>
        Load(installFolder)?.Sprites ?? new Dictionary<string, string>();

    // the full path of a game sprite's texture, or null
    public static string? SpriteFile(string? installFolder, string picture)
    {
        if (Load(installFolder) is not { } c || !c.Sprites.TryGetValue(SpiritPictures.SpriteKey(picture), out var relative))
            return null;
        var path = Path.Combine(installFolder!, relative.Replace('/', Path.DirectorySeparatorChar));
        return File.Exists(path) ? path : null;
    }

    public static IReadOnlyList<GameModifier> Modifiers(string? installFolder) =>
        Load(installFolder)?.Modifiers ?? Array.Empty<GameModifier>();

    public static bool HasModifierList(string? installFolder) => Modifiers(installFolder).Count > 0;

    private static readonly Regex MadeModifier = new("^production_speed_[a-z0-9_]+_factor$", RegexOptions.Compiled);

    // Known when the game documents it, or when it is one of the per-ideology keys
    // (<ideology>_drift, <ideology>_acceptance), per-building or per-idea-group keys that the documentation leaves out.
    public static bool IsKnownModifier(string? installFolder, string key, IEnumerable<string> ideologyIds)
    {
        if (Load(installFolder) is { } c && c.ModifierByKey.ContainsKey(key))
            return true;
        return key == "custom_modifier_tooltip" || MadeModifier.IsMatch(key)
            || key.EndsWith("_cost_factor", StringComparison.Ordinal) && IsIdeaCategory(installFolder, key[..^"_cost_factor".Length])
            || ideologyIds.Any(i => key == i + "_drift" || key == i + "_acceptance");
    }

    public static GameModifier? FindModifier(string? installFolder, string key) =>
        Load(installFolder) is { } c && c.ModifierByKey.TryGetValue(key, out var m) ? m : null;

    private static Catalog? Load(string? installFolder)
    {
        if (string.IsNullOrWhiteSpace(installFolder) || !Directory.Exists(Path.Combine(installFolder, "common", "ideas")))
            return null;
        return Cache.GetOrAdd(Path.GetFullPath(installFolder), Read);
    }

    private static IEnumerable<(string File, PdxEntry Category, PdxEntry Idea)> IdeaBlocks(string folder)
    {
        var dir = Path.Combine(folder, "common", "ideas");
        foreach (var file in Directory.EnumerateFiles(dir, "*.txt").OrderBy(f => f, StringComparer.Ordinal))
        {
            PdxBlock root;
            try
            {
                root = PdxParser.ParseFile(file);
            }
            catch (Exception ex) when (ex is PdxParseException or IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var ideas in root.FindAll("ideas").Select(e => e.Value).OfType<PdxBlock>())
            foreach (var category in ideas.Entries.Where(e => e.Key != null && e.Value is PdxBlock))
            foreach (var idea in ((PdxBlock)category.Value).Entries.Where(e => e.Key != null && e.Value is PdxBlock))
                yield return (Path.GetFileName(file), category, idea);
        }
    }

    private static Catalog Read(string folder)
    {
        var names = GameLocalisation.English(folder);
        var spirits = new List<GameSpirit>();
        var categories = ReadIdeaTags(folder);
        var laws = new Dictionary<string, List<GameLaw>>(StringComparer.Ordinal);
        var allIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (file, category, idea) in IdeaBlocks(folder))
        {
            allIds.Add(idea.Key!);
            categories.Add(category.Key!);
            if (((PdxBlock)category.Value).GetString("law") == "yes")
            {
                if (!laws.TryGetValue(category.Key!, out var group))
                    laws[category.Key!] = group = new List<GameLaw>();
                group.Add(new GameLaw(idea.Key!, names.GetValueOrDefault(idea.Key!, ""), (PdxBlock)idea.Value));
            }
            if (category.Key != "country")
                continue;

            var block = (PdxBlock)idea.Value;
            var modifiers = block.GetBlock("modifier")?.Entries
                .Where(e => e.Key != null && e.Value is PdxScalar)
                .Select(e => new SpiritModifier(e.Key!, ((PdxScalar)e.Value).Text))
                .ToList() ?? new List<SpiritModifier>();

            spirits.Add(new GameSpirit(
                idea.Key!,
                names.GetValueOrDefault(idea.Key!, ""),
                block.GetString("picture") ?? "",
                file,
                modifiers));
        }

        var byId = new Dictionary<string, GameSpirit>(StringComparer.Ordinal);
        foreach (var s in spirits)
            byId.TryAdd(s.Id, s);

        var modifierList = ReadModifierDocs(folder);
        var modifierByKey = new Dictionary<string, GameModifier>(StringComparer.Ordinal);
        foreach (var m in modifierList)
            modifierByKey.TryAdd(m.Key, m);

        return new Catalog(
            byId.Values.OrderBy(s => s.Id, StringComparer.Ordinal).ToList(),
            byId,
            allIds,
            categories,
            laws.ToDictionary(g => g.Key, g => (IReadOnlyList<GameLaw>)g.Value, StringComparer.Ordinal),
            ReadIdeaSprites(folder),
            modifierList,
            modifierByKey);
    }

    // the rows and slots of common/idea_tags
    private static HashSet<string> ReadIdeaTags(string folder)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var dir = Path.Combine(folder, "common", "idea_tags");
        if (!Directory.Exists(dir))
            return ids;
        foreach (var file in Directory.EnumerateFiles(dir, "*.txt"))
        {
            try
            {
                foreach (var row in PdxParser.ParseFile(file).GetBlock("idea_categories")?.Entries.Where(e => e.Key != null && e.Value is PdxBlock) ?? Array.Empty<PdxEntry>())
                {
                    ids.Add(row.Key!);
                    ids.UnionWith(((PdxBlock)row.Value).Entries.Where(e => e.Key is "slot" or "character_slot").Select(e => e.Value).OfType<PdxScalar>().Select(s => s.Text));
                }
            }
            catch (Exception ex) when (ex is PdxParseException or IOException or UnauthorizedAccessException)
            {
            }
        }
        return ids;
    }

    private static readonly Regex SpriteName = new("name\\s*=\\s*\"?GFX_idea_([^\"\\s}]+)\"?", RegexOptions.Compiled);
    private static readonly Regex TextureFile = new("texturefile\\s*=\\s*\"([^\"]+)\"", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // GFX_idea_<key> sprites from interface/*.gfx. A plain scan of spriteType blocks: the .gfx
    // files are too irregular for the script parser to be worth it.
    private static IReadOnlyDictionary<string, string> ReadIdeaSprites(string folder)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var dir = Path.Combine(folder, "interface");
        if (!Directory.Exists(dir))
            return result;

        foreach (var file in Directory.EnumerateFiles(dir, "*.gfx").OrderBy(f => f, StringComparer.Ordinal))
        {
            string text;
            try
            {
                text = File.ReadAllText(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (Match name in SpriteName.Matches(text))
            {
                // the texture belongs to the same spriteType block: the next texturefile before the block ends
                var end = text.IndexOf('}', name.Index);
                var texture = TextureFile.Match(text, name.Index, (end < 0 ? text.Length : end) - name.Index);
                if (texture.Success)
                    result.TryAdd(name.Groups[1].Value, texture.Groups[1].Value);
            }
        }

        return result;
    }

    // "## key", then "* Number with 2 decimal places" (or similar), then "* **Categories**: country, ..."
    private static IReadOnlyList<GameModifier> ReadModifierDocs(string folder)
    {
        var file = Path.Combine(folder, "documentation", "modifiers_documentation.md");
        if (!File.Exists(file))
            return Array.Empty<GameModifier>();

        var result = new List<GameModifier>();
        string? key = null, format = "", categories = "";

        void Flush()
        {
            if (key != null)
                result.Add(new GameModifier(key, categories ?? "", format ?? ""));
        }

        foreach (var raw in File.ReadLines(file))
        {
            var line = raw.Trim();
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                Flush();
                var heading = line[3..].Trim();
                key = GameLists.IsScriptId(heading) ? heading : null;
                format = categories = "";
            }
            else if (key != null && line.StartsWith("* **Categories**:", StringComparison.Ordinal))
                categories = line["* **Categories**:".Length..].Trim();
            else if (key != null && line.StartsWith("* ", StringComparison.Ordinal) && format == "")
                format = line[2..].Trim();
        }
        Flush();

        return result.OrderBy(m => m.Key, StringComparer.Ordinal).ToList();
    }
}
