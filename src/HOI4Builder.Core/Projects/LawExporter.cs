using System.Text.RegularExpressions;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// Writes the project's laws:
//   common/ideas/<mod>_laws.txt                    ideas = { <group> = { law = yes <law> = { ... } } }, the game's groups too
//   common/idea_tags/<mod>_laws.txt                a row of the politics screen with a slot for each of the mod's own groups
//   common/idea_tags/00_idea.txt                   instead of it, the game's own file with those slots in the Government row
//   localisation/english/<mod>_laws_l_english.yml  <group>, <law>, <law>_desc
//   interface/<mod>_laws.gfx                       sprites for pictures chosen on this computer
public static class LawExporter
{
    public static string LawsPath(ModProject project) => $"common/ideas/{project.ModId}_laws.txt";
    public static string RowPath(ModProject project) => $"common/idea_tags/{project.ModId}_laws.txt";
    public static string LocalisationPath(ModProject project) => LocalisationText.PathFor(project, "laws");
    public static string GfxPath(ModProject project) => $"interface/{project.ModId}_laws.gfx";

    // the game's file that says which idea groups the politics screen shows
    public const string GameRowsPath = "common/idea_tags/00_idea.txt";

    // the id of the mod's own row, also the key of its title
    public static string RowId(ModProject project) => project.ModId + "_laws";

    public static IEnumerable<string> PossibleFiles(ModProject project) => new[]
    {
        LawsPath(project), RowPath(project), GameRowsPath, LocalisationPath(project), GfxPath(project),
    };

    // why a group is not exported, or null
    public static string? Problem(ModProject project, LawCategory category)
    {
        var install = project.GameInstallFolder;
        if (!GameLists.IsScriptId(category.Id))
            return $"The law group id '{category.Id}' should use only letters, digits, underscores, dots and dashes; it is not exported.";
        if (category.IsGame)
            return GameSpirits.LawCategories(install) is { Count: > 0 } game && !game.ContainsKey(category.Id)
                ? $"The game has no law group {category.Id}, so its laws are not exported." : null;
        if (GameSpirits.IsIdeaCategory(install, category.Id) || GameSpirits.HasIdea(install, category.Id))
            return $"The game already has an idea or idea group {category.Id}, so this law group is not exported. Give it another id.";
        if (category.Id == RowId(project))
            return $"The law group id {category.Id} is kept for the mod's row on the politics screen. Give it another id.";
        return IsRepeat(project, category) ? $"The law group id {category.Id} is used more than once; only the first is exported." : null;
    }

    // why a law is not exported, or null
    public static string? Problem(ModProject project, Law law)
    {
        if (!GameLists.IsScriptId(law.Id))
            return $"The law id '{law.Id}' should use only letters, digits, underscores, dots and dashes; it is not exported.";
        if (GameSpirits.HasIdea(project.GameInstallFolder, law.Id) || GameSpirits.IsIdeaCategory(project.GameInstallFolder, law.Id))
            return $"The game already has an idea {law.Id}, so the law with that id is not exported. Give it another id.";
        if (project.FindSpirit(law.Id) != null)
            return $"{law.Id} is the id of a national spirit, so the law with that id is not exported. Give it another id.";
        return IsRepeat(project, law) ? $"The law id {law.Id} is used more than once; only the first is exported." : null;
    }

    // groups and laws share their text keys, so an id of one can't be used by the other
    private static bool IsRepeat(ModProject project, ScriptItem item) =>
        project.LawCategories.Where(c => !c.IsGame).Concat<ScriptItem>(ProjectLaws.All(project)).First(i => i.Id == item.Id) != item;

    private static List<(LawCategory Category, List<Law> Laws)> Exportable(ModProject project) =>
        project.LawCategories.Where(c => Problem(project, c) is null)
            .Select(c => (Category: c, Laws: c.Laws.Where(l => Problem(project, l) is null).ToList()))
            .Where(x => x.Laws.Count > 0)
            .ToList();

    private static List<Law> ExportableLaws(ModProject project) => Exportable(project).SelectMany(x => x.Laws).ToList();

    public static TextGroup Texts(ModProject project)
    {
        var exportable = Exportable(project);
        var own = exportable.Where(x => !x.Category.IsGame).ToList();
        return new TextGroup("laws", false,
            (own.Count > 0 ? new[] { ModTexts.LawRow(project) } : Array.Empty<ModText>())
            .Concat(own.SelectMany(x => ModTexts.Of(x.Category)))
            .Concat(exportable.SelectMany(x => x.Laws.SelectMany(l => ModTexts.Of(x.Category, l))))
            .ToList());
    }

    public static IReadOnlyList<ExportFile> BuildFiles(ModProject project, List<string> warnings)
    {
        foreach (var category in project.LawCategories)
        {
            if (Problem(project, category) is { } problem)
                warnings.Add(problem);
            else
                warnings.AddRange(category.Laws.Select(l => Problem(project, l)).OfType<string>());
        }

        var files = new List<ExportFile>();
        var exportable = Exportable(project);
        if (exportable.Count == 0)
            return files;

        var laws = ExportableLaws(project);
        warnings.AddRange(laws.Select(ItemExport.ImageProblem).OfType<string>());

        files.Add(new ExportFile(LawsPath(project), ItemExport.Document(BuildIdeas(exportable)), false));

        if (LocalisationText.English(Texts(project).Texts) is { } localisation)
            files.Add(new ExportFile(LocalisationPath(project), localisation, true));

        if (ItemExport.Gfx(laws.Where(ItemExport.HasImage).Select(l => ("GFX_idea_" + l.Id, ImageTarget(project, l)))) is { } gfx)
            files.Add(new ExportFile(GfxPath(project), gfx, false));

        var slots = exportable.Where(x => !x.Category.IsGame).Select(x => x.Category.Id).ToList();
        if (slots.Count == 0)
            return files;
        if (project.LawsInGovernmentRow && BuildGovernmentRow(project, slots, warnings, out var text))
        {
            if (text != null)
                files.Add(new ExportFile(GameRowsPath, text, false));
        }
        else
            files.Add(new ExportFile(RowPath(project), BuildRow(project, slots), false));
        return files;
    }

    public static IEnumerable<ExportCopy> PictureCopies(ModProject project) =>
        ExportableLaws(project).Where(ItemExport.HasImage).Select(l => new ExportCopy(l.Image, ImageTarget(project, l))).ToList();

    // as export writes them; also shown on the page
    public static string Preview(Law law) => ItemExport.Single(law.Id, Build(law));
    public static string Preview(LawCategory category) => PdxWriter.Write(BuildIdeas(new[] { (category, category.Laws) })).TrimEnd('\n');

    private static PdxBlock BuildIdeas(IEnumerable<(LawCategory Category, List<Law> Laws)> groups)
    {
        var root = new PdxBlock();
        var ideas = root.AddBlock("ideas");
        foreach (var group in groups.GroupBy(x => x.Category.Id))
        {
            var block = ideas.AddBlock(group.Key);
            block.Add("law", "yes");
            foreach (var (category, laws) in group)
            {
                if (!category.IsGame)
                    ItemExport.AddBody(block, category, "");
                foreach (var law in laws)
                    block.Entries.Add(new PdxEntry(law.Id, Build(law)));
            }
        }
        return root;
    }

    private static PdxBlock Build(Law law)
    {
        var block = new PdxBlock();
        ItemExport.AddBody(block, law, law.Id);   // picture = x shows the sprite GFX_idea_x
        return block;
    }

    private static string BuildRow(ModProject project, IEnumerable<string> slots)
    {
        var root = new PdxBlock();
        var row = root.AddBlock("idea_categories").AddBlock(RowId(project));
        foreach (var slot in slots)
            row.Add("slot", slot);
        row.Add("ledger", "civilian").Add("cost", "150").Add("removal_cost", "-1");
        return ItemExport.Document(root);
    }

    private static readonly Regex GovernmentBlock = new(@"^[ \t]*government[ \t]*=[ \t]*\{[^}]*\}", RegexOptions.Compiled | RegexOptions.Multiline);
    private static readonly Regex LastSlot = new(@"^([ \t]*)slot[ \t]*=[ \t]*economy\b.*\n|^([ \t]*)slot[ \t]*=.*\n(?![\s\S]*^[ \t]*slot[ \t]*=)", RegexOptions.Compiled | RegexOptions.Multiline);

    // The file that lists the game's rows, with the mod's slots after the economy law's. text is null
    // when the mod already has a file of its own with all of them.
    private static bool BuildGovernmentRow(ModProject project, List<string> slots, List<string> warnings, out string? text)
    {
        text = null;
        string? Read(string? folder)
        {
            if (string.IsNullOrWhiteSpace(folder))
                return null;
            var path = Path.Combine(folder, GameRowsPath);
            if (!File.Exists(path))
                return null;
            var content = File.ReadAllText(path).Replace("\r\n", "\n");
            return content.StartsWith(CountryExporter.GeneratedMarker, StringComparison.Ordinal) ? null : content;
        }

        static bool HasSlot(string content, string slot) => Regex.IsMatch(content, $@"^[ \t]*slot[ \t]*=[ \t]*{Regex.Escape(slot)}\b", RegexOptions.Multiline);

        var handMade = string.IsNullOrWhiteSpace(project.ExportFolder) ? null : Read(Path.Combine(project.ExportFolder, project.ModId));
        if (handMade != null)
        {
            if (slots.All(s => HasSlot(handMade, s)))
                return true;
            warnings.Add($"The mod has its own {GameRowsPath}, which is kept as it is, so the law groups get a row of their own on the politics screen.");
            return false;
        }

        // an imported mod's file stands in for the game's
        var original = Read(project.ImportFromFolder) ?? Read(project.GameInstallFolder);
        var government = original is null ? Match.Empty : GovernmentBlock.Match(original);
        var last = LastSlot.Match(government.Value);
        if (original is null || !last.Success)
        {
            warnings.Add($"The game's {GameRowsPath} was not found or has no Government row, so the law groups get a row of their own on the politics screen.");
            return false;
        }

        var indent = last.Groups[1].Success ? last.Groups[1].Value : last.Groups[2].Value;
        var added = string.Concat(slots.Where(s => !HasSlot(original, s)).Select(s => $"{indent}slot = {s}\n"));
        text = CountryExporter.GeneratedMarker + "\n" + original.Insert(government.Index + last.Index + last.Length, added);
        return true;
    }

    private static string ImageTarget(ModProject project, Law law) =>
        $"gfx/interface/ideas/{project.ModId}/{law.Id}{Path.GetExtension(law.Image).ToLowerInvariant()}";
}
