using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// What the decision and event exporters share.
internal static class ItemExport
{
    public static string Document(PdxBlock root) => CountryExporter.GeneratedMarker + "\n" + PdxWriter.Write(root);

    public static void AddText(List<string> lines, string key, string text)
    {
        if (!string.IsNullOrWhiteSpace(text))
            lines.Add($" {key}:0 \"{text.Trim().Replace("\r\n", "\n").Replace("\n", "\\n").Replace("\"", "\\\"")}\"");
    }

    public static string? Localisation(List<string> lines) =>
        lines.Count == 0 ? null : "l_english:\n" + string.Join("\n", lines) + "\n";

    // why the image of an item can't be used, or null
    public static string? ImageProblem(ScriptItem item)
    {
        if (item.Image.Length == 0)
            return null;
        if (!File.Exists(item.Image))
            return $"The picture of {item.Id} was not found: {item.Image}";
        return SpiritPictures.Extensions.Contains(Path.GetExtension(item.Image).ToLowerInvariant())
            ? null : $"The picture of {item.Id} is not a .dds, .png or .tga file, which the game can't show.";
    }

    public static bool HasImage(ScriptItem item) => item.Image.Length > 0 && ImageProblem(item) is null;

    public static string? Gfx(IEnumerable<(string Sprite, string Texture)> sprites)
    {
        var root = new PdxBlock();
        var types = root.AddBlock("spriteTypes");
        foreach (var (sprite, texture) in sprites)
            types.AddBlock("spriteType").Add("name", sprite, quoted: true).Add("texturefile", texture, quoted: true);
        return types.Entries.Count == 0 ? null : Document(root);
    }

    // the item's body, with its own image in place of a game sprite
    public static void AddBody(PdxBlock target, ScriptItem item, string sprite)
    {
        var image = HasImage(item);
        if (image)
            target.Add(item.PictureKey, sprite);
        target.Entries.AddRange(item.Body.Entries.Where(e => !image || e.Key != item.PictureKey));
        target.DanglingComments.AddRange(item.Body.DanglingComments);
    }

    public static string Single(string key, PdxBlock block)
    {
        var root = new PdxBlock();
        root.Entries.Add(new PdxEntry(key, block));
        return PdxWriter.Write(root).TrimEnd('\n');
    }
}

// Writes the project's decisions:
//   common/decisions/categories/<mod>_categories.txt    the mod's own categories
//   common/decisions/<mod>_decisions.txt                <category> = { <decision> = { ... } }, the game's categories too
//   localisation/english/<mod>_decisions_l_english.yml  <id> and <id>_desc
//   interface/<mod>_decisions.gfx                       sprites for pictures chosen on this computer
public static class DecisionExporter
{
    public static string CategoriesPath(ModProject project) => $"common/decisions/categories/{project.ModId}_categories.txt";
    public static string DecisionsPath(ModProject project) => $"common/decisions/{project.ModId}_decisions.txt";
    public static string LocalisationPath(ModProject project) => $"localisation/english/{project.ModId}_decisions_l_english.yml";
    public static string GfxPath(ModProject project) => $"interface/{project.ModId}_decisions.gfx";

    public static IEnumerable<string> PossibleFiles(ModProject project) => new[]
    {
        CategoriesPath(project), DecisionsPath(project), LocalisationPath(project), GfxPath(project),
    };

    // why a category is not exported, or null
    public static string? Problem(ModProject project, DecisionCategory category)
    {
        var game = GameScriptLists.For(project.GameInstallFolder).DecisionCategories;
        if (!GameLists.IsScriptId(category.Id))
            return $"The decision category id '{category.Id}' should use only letters, digits, underscores, dots and dashes; it is not exported.";
        if (category.IsGame)
            return game.Count > 0 && !game.Contains(category.Id) ? $"The game has no decision category {category.Id}, so its decisions are not exported." : null;
        if (game.Contains(category.Id))
            return $"The game already has a decision category {category.Id}, so this one is not exported. Give it another id, or add the game's category.";
        return IsRepeat(project, category) ? $"The decision category id {category.Id} is used more than once; only the first is exported." : null;
    }

    // why a decision is not exported, or null
    public static string? Problem(ModProject project, Decision decision)
    {
        if (!GameLists.IsScriptId(decision.Id))
            return $"The decision id '{decision.Id}' should use only letters, digits, underscores, dots and dashes; it is not exported.";
        if (GameScriptLists.For(project.GameInstallFolder).Decisions.ContainsKey(decision.Id))
            return $"The game already has a decision {decision.Id}, so this one is not exported. Give it another id.";
        return IsRepeat(project, decision) ? $"The decision id {decision.Id} is used more than once; only the first is exported." : null;
    }

    // categories and decisions share their text keys, so an id of one can't be used by the other
    private static bool IsRepeat(ModProject project, ScriptItem item) =>
        Items(project).First(i => i.Id == item.Id) != item;

    private static IEnumerable<ScriptItem> Items(ModProject project) =>
        project.DecisionCategories.Where(c => !c.IsGame)
            .Concat<ScriptItem>(project.DecisionCategories.SelectMany(c => c.Decisions));

    private static List<(DecisionCategory Category, List<Decision> Decisions)> Exportable(ModProject project) =>
        project.DecisionCategories.Where(c => Problem(project, c) is null)
            .Select(c => (c, c.Decisions.Where(d => Problem(project, d) is null).ToList()))
            .ToList();

    private static IEnumerable<ScriptItem> ExportableItems(ModProject project) => Exportable(project)
        .SelectMany(x => x.Decisions.Concat<ScriptItem>(x.Category.IsGame ? Array.Empty<ScriptItem>() : new ScriptItem[] { x.Category }));

    public static IReadOnlyList<ExportFile> BuildFiles(ModProject project, List<string> warnings)
    {
        foreach (var category in project.DecisionCategories)
        {
            if (Problem(project, category) is { } problem)
                warnings.Add(problem);
            else
                warnings.AddRange(category.Decisions.Select(d => Problem(project, d)).OfType<string>());
        }
        warnings.AddRange(ExportableItems(project).Select(ItemExport.ImageProblem).OfType<string>());

        var files = new List<ExportFile>();
        var exportable = Exportable(project);

        var categories = new PdxBlock();
        foreach (var (category, _) in exportable.Where(x => !x.Category.IsGame))
            categories.Entries.Add(new PdxEntry(category.Id, Build(category)));
        if (categories.Entries.Count > 0)
            files.Add(new ExportFile(CategoriesPath(project), ItemExport.Document(categories), false));

        var decisions = new PdxBlock();
        foreach (var group in exportable.Where(x => x.Decisions.Count > 0).GroupBy(x => x.Category.Id))
        {
            var block = decisions.AddBlock(group.Key);
            foreach (var decision in group.SelectMany(x => x.Decisions))
                block.Entries.Add(new PdxEntry(decision.Id, Build(decision)));
        }
        if (decisions.Entries.Count > 0)
            files.Add(new ExportFile(DecisionsPath(project), ItemExport.Document(decisions), false));

        var texts = new List<string>();
        foreach (var item in ExportableItems(project))
        {
            ItemExport.AddText(texts, item.Id, item.Name);
            ItemExport.AddText(texts, item.Id + "_desc", item.Description);
        }
        if (ItemExport.Localisation(texts) is { } localisation)
            files.Add(new ExportFile(LocalisationPath(project), localisation, true));

        if (ItemExport.Gfx(ExportableItems(project).Where(ItemExport.HasImage).Select(i => (Sprite(i), ImageTarget(project, i)))) is { } gfx)
            files.Add(new ExportFile(GfxPath(project), gfx, false));
        return files;
    }

    public static IEnumerable<ExportCopy> PictureCopies(ModProject project) =>
        ExportableItems(project).Where(ItemExport.HasImage).Select(i => new ExportCopy(i.Image, ImageTarget(project, i))).ToList();

    // the block as export writes it; also shown on the page
    public static string Preview(ScriptItem item) => ItemExport.Single(item.Id, Build(item));

    private static PdxBlock Build(ScriptItem item)
    {
        var block = new PdxBlock();
        ItemExport.AddBody(block, item, Sprite(item));
        return block;
    }

    private static string Sprite(ScriptItem item) =>
        (item is DecisionCategory ? "GFX_decision_category_" : "GFX_decision_") + item.Id;

    private static string ImageTarget(ModProject project, ScriptItem item) =>
        $"gfx/interface/decisions/{project.ModId}/{item.Id}{Path.GetExtension(item.Image).ToLowerInvariant()}";
}

// Writes the project's events:
//   events/<mod>_events.txt                          add_namespace = ... and the events
//   localisation/english/<mod>_events_l_english.yml  <id>.t, <id>.d and the options' <id>.a, <id>.b, ...
//   interface/<mod>_events.gfx                       sprites for pictures chosen on this computer
public static class EventExporter
{
    public static string EventsPath(ModProject project) => $"events/{project.ModId}_events.txt";
    public static string LocalisationPath(ModProject project) => $"localisation/english/{project.ModId}_events_l_english.yml";
    public static string GfxPath(ModProject project) => $"interface/{project.ModId}_events.gfx";

    public static IEnumerable<string> PossibleFiles(ModProject project) => new[]
    {
        EventsPath(project), LocalisationPath(project), GfxPath(project),
    };

    // why an event is not exported, or null
    public static string? Problem(ModProject project, ModEvent e)
    {
        if (!ModEvent.IsValidId(e.Id))
            return $"The event id '{e.Id}' should be a namespace, a dot and a number, like my_mod.1; it is not exported.";
        if (GameScriptLists.For(project.GameInstallFolder).Events.ContainsKey(e.Id))
            return $"The game already has an event {e.Id}, so this one is not exported. Give it another id.";
        return project.Events.First(x => x.Id == e.Id) != e ? $"The event id {e.Id} is used more than once; only the first is exported." : null;
    }

    private static List<ModEvent> Exportable(ModProject project) =>
        project.Events.Where(e => Problem(project, e) is null).ToList();

    public static IReadOnlyList<ExportFile> BuildFiles(ModProject project, List<string> warnings)
    {
        warnings.AddRange(project.Events.Select(e => Problem(project, e)).OfType<string>());
        var events = Exportable(project);
        warnings.AddRange(events.Select(ItemExport.ImageProblem).OfType<string>());

        var files = new List<ExportFile>();
        if (events.Count == 0)
            return files;

        var root = new PdxBlock();
        foreach (var ns in events.Select(e => e.Namespace).Distinct())
            root.Add("add_namespace", ns);
        foreach (var e in events)
            root.Entries.Add(new PdxEntry(e.Kind, Build(e)));
        files.Add(new ExportFile(EventsPath(project), ItemExport.Document(root), false));

        var texts = new List<string>();
        foreach (var e in events)
        {
            ItemExport.AddText(texts, e.Id + ".t", e.Name);
            ItemExport.AddText(texts, e.Id + ".d", e.Description);
            for (int i = 0; i < e.Options.Count; i++)
                ItemExport.AddText(texts, e.OptionKey(i), e.Options[i].Name);
        }
        if (ItemExport.Localisation(texts) is { } localisation)
            files.Add(new ExportFile(LocalisationPath(project), localisation, true));

        if (ItemExport.Gfx(events.Where(ItemExport.HasImage).Select(e => (Sprite(e), ImageTarget(project, e)))) is { } gfx)
            files.Add(new ExportFile(GfxPath(project), gfx, false));
        return files;
    }

    public static IEnumerable<ExportCopy> PictureCopies(ModProject project) =>
        Exportable(project).Where(ItemExport.HasImage).Select(e => new ExportCopy(e.Image, ImageTarget(project, e))).ToList();

    public static string Preview(ModEvent e) => ItemExport.Single(e.Kind, Build(e));

    private static PdxBlock Build(ModEvent e)
    {
        var block = new PdxBlock();
        block.Add("id", e.Id);

        // a title, description or option name written in script wins over the one typed in a box
        void Text(PdxBlock target, ScriptItem item, string key, string text, string typed)
        {
            if (item.Body.Find(key) is null && (typed.Length > 0 || !e.IsHidden))
                target.Add(key, text);
        }
        Text(block, e, "title", e.Id + ".t", e.Name);
        Text(block, e, "desc", e.Id + ".d", e.Description);
        ItemExport.AddBody(block, e, Sprite(e));

        for (int i = 0; i < e.Options.Count; i++)
        {
            var option = block.AddBlock("option");
            Text(option, e.Options[i], "name", e.OptionKey(i), e.Options[i].Name);
            ItemExport.AddBody(option, e.Options[i], "");
        }
        return block;
    }

    private static string Sprite(ModEvent e) =>
        (e.Kind == ModEvent.News ? "GFX_news_event_" : "GFX_report_event_") + e.Id.Replace('.', '_');

    private static string ImageTarget(ModProject project, ModEvent e) =>
        $"gfx/event_pictures/{project.ModId}/{e.Id.Replace('.', '_')}{Path.GetExtension(e.Image).ToLowerInvariant()}";
}
