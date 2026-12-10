using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// Reads a mod's own law groups, and the laws it adds to the game's.
public static class LawImporter
{
    public static void Import(string folder, ModProject project, List<string> warnings)
    {
        var dir = Path.Combine(folder, "common", "ideas");
        if (!Directory.Exists(dir))
            return;

        // the game's own laws; a mod that changes them replaces the game's file
        var gameLaws = GameLists.LawGroups.SelectMany(g => g.Laws).ToHashSet(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var blocks = new List<(string Id, PdxBlock Block)>();

        foreach (var file in Directory.EnumerateFiles(dir, "*.txt").OrderBy(f => f, StringComparer.Ordinal))
        {
            try
            {
                blocks.AddRange(PdxParser.ParseFile(file).FindAll("ideas").Select(e => e.Value).OfType<PdxBlock>()
                    .SelectMany(b => b.Entries).Where(e => e.Key != null && e.Value is PdxBlock)
                    .Select(e => (e.Key!, (PdxBlock)e.Value)));
            }
            catch (Exception ex) when (ex is PdxParseException or IOException or UnauthorizedAccessException)
            {
                warnings.Add($"common/ideas/{Path.GetFileName(file)}: {ex.Message}");
            }
        }

        // a group can be written in several files, and only one of them has to say law = yes
        bool IsGame(string id) => GameLists.LawGroups.Any(g => g.Id == id);
        var lawGroups = blocks.Where(b => b.Block.GetString("law") == "yes").Select(b => b.Id).ToHashSet(StringComparer.Ordinal);
        var sprites = new Lazy<IReadOnlyDictionary<string, string>>(() => GameSprites.ReadFresh(folder));

        foreach (var (id, block) in blocks.Where(b => GameLists.IsScriptId(b.Id) && (IsGame(b.Id) || lawGroups.Contains(b.Id))))
        {
            var laws = block.Entries.Where(e => e.Value is PdxBlock && GameLists.IsScriptId(e.Key) && !gameLaws.Contains(e.Key!) && seen.Add(e.Key!)).ToList();
            if (laws.Count == 0)
                continue;

            var category = project.LawCategories.FirstOrDefault(c => c.Id == id);
            if (category is null)
                project.LawCategories.Add(category = new LawCategory { Id = id, IsGame = IsGame(id) });
            if (!category.IsGame)
                category.Body.Entries.AddRange(block.Entries.Where(e => e.Value is PdxScalar && e.Key is { } key && key != "law" && category.Body.Find(key) is null));
            category.Laws.AddRange(laws.Select(e => ReadLaw(e, folder, sprites.Value)));
        }

        // are the groups on the Government row?
        var rows = Path.Combine(folder, LawExporter.GameRowsPath);
        if (!File.Exists(rows) || !PdxParser.TryParse(File.ReadAllText(rows), out var root, out _))
            return;
        var slots = root.GetBlock("idea_categories")?.GetBlock("government")?.FindAll("slot").Select(e => (e.Value as PdxScalar)?.Text).ToHashSet();
        project.LawsInGovernmentRow = slots != null && project.LawCategories.Any(c => !c.IsGame && slots.Contains(c.Id));
    }

    private static Law ReadLaw(PdxEntry entry, string folder, IReadOnlyDictionary<string, string> sprites)
    {
        var law = new Law { Id = entry.Key!, Body = (PdxBlock)entry.Value };

        // a picture of the mod's own is no sprite of the game
        var picture = ItemScript.GetField(law, "picture");
        if (!sprites.TryGetValue("GFX_idea_" + (picture.Length > 0 ? picture : law.Id), out var texture))
            return law;
        var file = Path.GetFullPath(Path.Combine(folder, texture.Replace('\\', '/')));
        if (File.Exists(file) && SpiritPictures.Extensions.Contains(Path.GetExtension(file).ToLowerInvariant()))
        {
            law.Image = file;
            law.Body.Entries.RemoveAll(e => e.Key == "picture" && e.Value is PdxScalar);
        }
        return law;
    }
}
