using System.Text.RegularExpressions;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// Reads common/bookmarks into scenarios: a mod's own, or a copy of one of the game's.
public static class ScenarioImporter
{
    private static readonly Regex Tag = new("^([A-Z][A-Z0-9]{2}|---)$", RegexOptions.Compiled);
    private static readonly string[] GameFiles = { "the_gathering_storm.txt", "blitzkrieg.txt" };

    // the bookmark blocks of a file
    public static IEnumerable<PdxBlock> ReadBlocks(string file, List<string>? warnings)
    {
        try
        {
            return PdxParser.ParseFile(file).FindAll("bookmarks").Select(e => e.Value).OfType<PdxBlock>()
                .SelectMany(b => b.FindAll("bookmark")).Select(e => e.Value).OfType<PdxBlock>().ToList();
        }
        catch (Exception ex) when (ex is PdxParseException or IOException or UnauthorizedAccessException)
        {
            warnings?.Add($"common/bookmarks/{Path.GetFileName(file)}: {ex.Message}");
            return Array.Empty<PdxBlock>();
        }
    }

    // GATHERING_STORM from name = "GATHERING_STORM_NAME"
    public static string IdOf(PdxBlock bookmark, string file)
    {
        var id = bookmark.GetString("name") ?? "";
        if (id.EndsWith("_NAME", StringComparison.OrdinalIgnoreCase))
            id = id[..^"_NAME".Length];
        return GameLists.IsScriptId(id) ? id : ModIdRules.FromName(Path.GetFileNameWithoutExtension(file));
    }

    // Text whose key is not in texts stays as a script line. usedKeys gets key -> the scenario's own key.
    public static Scenario Read(PdxBlock block, string id, IReadOnlyDictionary<string, string> texts, List<(string From, Func<string> To)>? usedKeys = null)
    {
        var scenario = new Scenario { Id = id, Date = "" };
        var extra = new PdxBlock();

        bool Text(PdxEntry entry, Action<string> set, Func<string> newKey)
        {
            if (entry.Value is not PdxScalar s || !texts.TryGetValue(s.Text, out var text))
                return false;
            set(text);
            usedKeys?.Add((s.Text, newKey));
            return true;
        }

        foreach (var entry in block.Entries)
        {
            var value = (entry.Value as PdxScalar)?.Text;
            switch (entry.Key)
            {
                case "name" when Text(entry, t => scenario.Name = t, () => scenario.NameKey):
                case "desc" when Text(entry, t => scenario.Description = t, () => scenario.DescriptionKey):
                    break;
                case "date" when value != null:
                    scenario.Date = value;
                    break;
                case "picture" when value != null:
                    scenario.Picture = value;
                    break;
                case "default_country" when value != null:
                    scenario.DefaultCountry = value;
                    break;
                case "default" when value != null:
                    scenario.IsDefault = value == "yes";
                    break;
                // export writes this one itself
                case "effect" when entry.Value is PdxBlock { Entries: [{ Key: "randomize_weather" }] }:
                    break;
                case { } key when entry.Value is PdxBlock country && Tag.IsMatch(key):
                    scenario.Countries.Add(ReadCountry(key, country));
                    break;
                default:
                    extra.Entries.Add(entry);
                    break;
            }
        }
        scenario.ExtraScript = Script(extra);
        return scenario;

        FeaturedCountry ReadCountry(string tag, PdxBlock source)
        {
            var country = new FeaturedCountry { Tag = tag };
            var rest = new PdxBlock();
            foreach (var entry in source.Entries)
            {
                var value = (entry.Value as PdxScalar)?.Text;
                switch (entry.Key)
                {
                    case "history" when Text(entry, t => country.History = t, () => scenario.HistoryKey(country)):
                        break;
                    case "minor" when value != null:
                        country.IsMinor = value == "yes";
                        break;
                    case "ideology" when value != null:
                        country.Ideology = value;
                        break;
                    case "ideas" when entry.Value is PdxBlock ideas:
                        country.Ideas.AddRange(ideas.BareScalars());
                        break;
                    case "focuses" when entry.Value is PdxBlock focuses:
                        country.Focuses.AddRange(focuses.BareScalars());
                        break;
                    default:
                        rest.Entries.Add(entry);
                        break;
                }
            }
            country.ExtraScript = Script(rest);
            return country;
        }
    }

    private static string Script(PdxBlock block) => block.Entries.Count == 0 ? "" : PdxWriter.Write(block).TrimEnd('\n');

    // a new scenario made from one of the game's, with the game's English texts to edit
    public static Scenario FromGame(ModProject project, GameScenario game, string id)
    {
        var scenario = Read(game.Block, id, GameLocalisation.English(project.GameInstallFolder!));
        scenario.IsDefault = false;
        return scenario;
    }

    // a mod's own scenarios; the result is the text keys they had there and have now
    public static List<(string From, Func<string> To)> Import(string folder, ModProject project, bool hidesGame, List<string> warnings)
    {
        var keys = new List<(string, Func<string>)>();
        var dir = Path.Combine(folder, "common", "bookmarks");
        if (!Directory.Exists(dir))
            return keys;

        var files = Directory.EnumerateFiles(dir, "*.txt").OrderBy(f => f, StringComparer.Ordinal).ToList();
        var texts = LocalisationReader.ReadFolder(folder, GameLanguages.English, new List<string>());
        foreach (var file in files)
        {
            foreach (var block in ReadBlocks(file, warnings))
            {
                // the game's own ids would share its text keys
                var id = IdOf(block, file);
                if (id is "GATHERING_STORM" or "BLITZKRIEG")
                    id = $"{project.ModId}_{id}";
                var scenario = Read(block, project.MakeUniqueScenarioId(id), texts, keys);

                // a picture of the mod's own becomes an image to copy
                if (scenario.Picture.Length > 0 && GameSprites.FileOf(folder, scenario.Picture) is { } image)
                    scenario.Picture = Path.GetFullPath(image);
                project.Scenarios.Add(scenario);
            }
        }

        var replaced = files.Select(f => Path.GetFileName(f)!).Intersect(GameFiles).ToList();
        project.HideGameScenarios = project.Scenarios.Count > 0 && (hidesGame || replaced.Count == GameFiles.Length);
        if (replaced.Count > 0 && !project.HideGameScenarios && project.Scenarios.Count > 0)
            warnings.Add($"The mod replaced the game's {string.Join(", ", replaced)}. Its scenario was imported, but the game's shows beside it " +
                         "unless the game's scenarios are hidden on World Setup > Game setup.");
        return keys;
    }

    // after the texts were imported: translations follow to the new keys, and the old keys are not kept as custom ones
    public static void MoveTexts(ModProject project, List<(string From, Func<string> To)> keys)
    {
        var wanted = keys.Select(k => k.To()).ToHashSet(StringComparer.Ordinal);
        foreach (var (from, makeTo) in keys)
        {
            var to = makeTo();
            if (to != from)
                foreach (var texts in project.Translations.Values)
                    if (texts.TryGetValue(from, out var text))
                        texts.TryAdd(to, text);
        }
        foreach (var from in keys.Select(k => k.From).Where(k => !wanted.Contains(k)))
            if (project.CustomTexts.Remove(from))
                foreach (var texts in project.Translations.Values)
                    texts.Remove(from);
    }
}
