using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// Writes the project's technologies:
//   common/technologies/<mod>_technologies.txt           the mod's own
//   common/technologies/<a file of the game's>           with the game technologies the project changes
//   interface/countrytechtreeview.gui                    the game's research screen, with a tree for each own
//                                                        technology no other leads to
//   localisation/english/<mod>_technologies_l_english.yml <id> and <id>_desc
//   interface/<mod>_technologies.gfx                     GFX_<id>_medium, the icons
public static class TechnologyExporter
{
    public static string FilePath(ModProject project) => $"{GameTechnologies.Folder}/{project.ModId}_technologies.txt";
    public static string LocalisationPath(ModProject project) => LocalisationText.PathFor(project, "technologies");
    public static string GfxPath(ModProject project) => $"interface/{project.ModId}_technologies.gfx";
    public static string SpriteOf(Technology tech) => $"GFX_{tech.Id}_medium";

    // only those carrying the generated marker are ever retired
    public static IEnumerable<string> PossibleFiles(ModProject project) => new[]
        { FilePath(project), GameTechnologies.ScreenPath, LocalisationPath(project), GfxPath(project) }
        .Concat(GameTechnologies.For(project).Files).Distinct();

    // why a technology is not exported, or null
    public static string? Problem(ModProject project, Technology tech)
    {
        if (!GameLists.IsScriptId(tech.Id))
            return $"The technology id '{tech.Id}' should use only letters, digits, underscores, dots and dashes; it is not exported.";
        if (project.Technologies.First(t => t.Id == tech.Id) != tech)
            return $"The technology id {tech.Id} is used more than once; only the first is exported.";
        var game = GameTechnologies.For(project);
        if (tech.IsGame)
            return game.All.ContainsKey(tech.Id) ? null
                : game.IsKnown ? $"The game has no technology {tech.Id}, so the change to it is not exported."
                : $"The game's files were not found, so the change to its technology {tech.Id} is not exported.";
        return game.All.ContainsKey(tech.Id) ? $"The game already has a technology {tech.Id}, so the one with that id is not exported. Give it another id." : null;
    }

    private static List<Technology> Exportable(ModProject project, bool isGame) =>
        project.Technologies.Where(t => t.IsGame == isGame && Problem(project, t) is null).ToList();

    public static TextGroup Texts(ModProject project) =>
        new("technologies", false, Exportable(project, false).SelectMany(ModTexts.Of).ToList());

    public static IReadOnlyList<ExportFile> BuildFiles(ModProject project, List<string> warnings)
    {
        var files = new List<ExportFile>();
        if (project.Technologies.Count == 0)
            return files;

        warnings.AddRange(project.Technologies.Select(t => Problem(project, t)).OfType<string>());
        var own = Exportable(project, false);
        warnings.AddRange(own.Select(ItemExport.ImageProblem).OfType<string>());

        if (own.Count > 0)
        {
            files.Add(new ExportFile(FilePath(project), ItemExport.Document(BuildFile(own)), false));
            if (LocalisationText.English(Texts(project).Texts) is { } localisation)
                files.Add(new ExportFile(LocalisationPath(project), localisation, true));
            if (ItemExport.Gfx(own.Select(t => (SpriteOf(t), Texture(project, t))).Where(x => x.Item2.Length > 0)) is { } gfx)
                files.Add(new ExportFile(GfxPath(project), gfx, false));
        }
        WarnOfTwice(project, own, warnings);

        var game = GameTechnologies.For(project);
        foreach (var group in Exportable(project, true).GroupBy(t => game.FileOf(t.Id)!))
        {
            var path = group.Key;
            if (Original(project, path, out var handMade) is not { } text)
                continue;
            if (handMade)
            {
                warnings.Add($"The mod has its own {path}, which is kept as it is, so changes to the game's technologies in it are not exported ({string.Join(", ", group.Select(t => t.Id))}).");
                continue;
            }
            // an imported mod's own technologies move to the mod's own file
            var changes = own.ToDictionary(t => t.Id, _ => (PdxBlock?)null, StringComparer.Ordinal);
            foreach (var t in group)
                changes[t.Id] = t.Build();
            files.Add(new ExportFile(path, CountryExporter.GeneratedMarker + "\n" + TechnologyText.Replace(text, changes), false));
        }

        var roots = NewTrees(project).Where(r => own.Any(t => t.Id == r.Root)).ToList();
        if (roots.Count > 0)
            AddScreen(project, roots, files, warnings);
        return files;
    }

    // the project's technologies that need a tree of their own on the research screen
    public static List<(string Folder, string Root)> NewTrees(ModProject project) =>
        ProjectTechnologies.Own(project).SelectMany(t => t.Places).Select(p => p.Folder).Distinct().ToList()
            .SelectMany(f => TechLayout.For(project, f).NewRoots.Select(t => (f, t.Id))).ToList();

    private static void AddScreen(ModProject project, List<(string Folder, string Root)> roots, List<ExportFile> files, List<string> warnings)
    {
        const string path = GameTechnologies.ScreenPath;
        var text = Original(project, path, out var handMade);
        if (text is null)
        {
            warnings.Add($"The game's {path} was not found, so these technologies may not show on the research screen: {string.Join(", ", roots.Select(r => r.Root))}.");
            return;
        }

        var missing = new List<string>();
        var changed = TechnologyText.AddTrees(text, roots, missing);
        if (missing.Count > 0)
            warnings.Add($"The research screen has no folder {string.Join(", ", missing)}, so technologies there don't show.");
        if (changed == text)
            return;
        if (handMade)
        {
            warnings.Add($"The mod has its own {path}, which is kept as it is. These technologies only show on the research screen if it has a tree for them: {string.Join(", ", roots.Select(r => r.Root + "_tree"))}.");
            return;
        }
        files.Add(new ExportFile(path, CountryExporter.GeneratedMarker + "\n" + changed, false));
    }

    // A file of the game's to change: one the mod folder has that this tool didn't write, else the
    // imported mod's, else the game's.
    private static string? Original(ModProject project, string path, out bool handMade)
    {
        string? Read(string? folder) => string.IsNullOrWhiteSpace(folder) ? null
            : GameTechnologies.TryRead(Path.Combine(folder, path)) is { } text
              && !text.StartsWith(CountryExporter.GeneratedMarker, StringComparison.Ordinal) ? text : null;

        var own = string.IsNullOrWhiteSpace(project.ExportFolder) ? null : Read(Path.Combine(project.ExportFolder, project.ModId));
        handMade = own != null;
        return own ?? Read(project.ImportFromFolder) ?? Read(project.GameInstallFolder);
    }

    // exporting over a mod that has the same technologies in files of its own
    private static void WarnOfTwice(ModProject project, List<Technology> own, List<string> warnings)
    {
        var dir = string.IsNullOrWhiteSpace(project.ExportFolder) ? "" : Path.Combine(project.ExportFolder, project.ModId, GameTechnologies.Folder);
        if (own.Count == 0 || !Directory.Exists(dir))
            return;
        var ids = own.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(dir, "*.txt"))
            if (GameTechnologies.TryRead(file) is { } text && !text.StartsWith(CountryExporter.GeneratedMarker, StringComparison.Ordinal)
                && GameTechnologies.ReadFile(text)?.Where(t => ids.Contains(t.Id)).Select(t => t.Id).ToList() is { Count: > 0 } twice)
                warnings.Add($"{GameTechnologies.Folder}/{Path.GetFileName(file)} in the mod folder also has {string.Join(", ", twice.Take(5))}{(twice.Count > 5 ? ", ..." : "")}. " +
                             "Take them out of that file, or delete it, or the game reads them twice.");
    }

    public static IEnumerable<ExportCopy> PictureCopies(ModProject project) =>
        Exportable(project, false).Where(ItemExport.HasImage).Select(t => new ExportCopy(t.Image, ImageTarget(project, t))).ToList();

    private static string Texture(ModProject project, Technology tech) =>
        ItemExport.HasImage(tech) ? ImageTarget(project, tech)
            : ItemScript.GetField(tech, tech.PictureKey) is { Length: > 0 } sprite && sprite != SpriteOf(tech)
                ? GameSprites.All(project.GameInstallFolder).GetValueOrDefault(sprite, "") : "";

    private static string ImageTarget(ModProject project, Technology tech) =>
        $"gfx/interface/technologies/{project.ModId}/{tech.Id}{Path.GetExtension(tech.Image).ToLowerInvariant()}";

    private static PdxBlock BuildFile(IEnumerable<Technology> technologies)
    {
        var root = new PdxBlock();
        var block = root.AddBlock("technologies");
        foreach (var tech in technologies)
            block.Entries.Add(new PdxEntry(tech.Id, Script(tech)));
        return root;
    }

    private static PdxBlock Script(Technology tech)
    {
        var block = tech.Build();
        block.Entries.RemoveAll(e => e.Key == tech.PictureKey && e.Value is PdxScalar);
        return block;
    }

    // as export writes it; also shown on the page
    public static string Preview(Technology tech) => ItemExport.Single(tech.Id, Script(tech));
}
