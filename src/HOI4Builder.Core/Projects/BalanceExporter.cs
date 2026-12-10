using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// Writes the project's balances of power:
//   common/bop/<mod>_bop.txt                      <id> = { initial_value ... range = { } side = { range = { } } }
//   localisation/english/<mod>_bop_l_english.yml  the names of the balances, their sides and ranges
//   interface/<mod>_bop.gfx                       sprites for icons chosen on this computer
//   common/on_actions/<mod>_bop.txt               set_power_balance for base-game countries at game start
// The mod's own countries get set_power_balance in their history file (CountryExporter).
public static class BalanceExporter
{
    public static string BalancesPath(ModProject project) => $"common/bop/{project.ModId}_bop.txt";
    public static string LocalisationPath(ModProject project) => LocalisationText.PathFor(project, "bop");
    public static string GfxPath(ModProject project) => $"interface/{project.ModId}_bop.gfx";
    public static string OnActionsPath(ModProject project) => $"common/on_actions/{project.ModId}_bop.txt";

    public static IEnumerable<string> PossibleFiles(ModProject project) => new[]
    {
        BalancesPath(project), LocalisationPath(project), GfxPath(project), OnActionsPath(project),
    };

    // why a balance is not exported, or null
    public static string? Problem(ModProject project, BalanceOfPower balance)
    {
        if (balance.Items.FirstOrDefault(i => !GameLists.IsScriptId(i.Id)) is { } bad)
            return $"The id '{bad.Id}' should use only letters, digits, underscores, dots and dashes; the balance of power {balance.Id} is not exported.";
        if (GameScriptLists.For(project.GameInstallFolder).Balances.ContainsKey(balance.Id))
            return $"The game already has a balance of power {balance.Id}, so this one is not exported. Give it another id.";
        return project.Balances.First(b => b.Id == balance.Id) != balance
            ? $"The balance of power id {balance.Id} is used more than once; only the first is exported." : null;
    }

    private static List<BalanceOfPower> Exportable(ModProject project) =>
        project.Balances.Where(b => Problem(project, b) is null).ToList();

    private static IEnumerable<BalanceSide> SidesWithImage(ModProject project) =>
        Exportable(project).SelectMany(b => b.Sides).Where(ItemExport.HasImage).DistinctBy(s => s.Id);

    // the balance a country has from the start, or null
    public static string? StartingId(ModProject project, string tag) =>
        Exportable(project).FirstOrDefault(b => b.StartsActive && b.CountryTag == tag)?.Id;

    // sides and ranges of two balances may share an id, and with it their text
    public static TextGroup Texts(ModProject project) =>
        new("bop", false, Exportable(project).SelectMany(ModTexts.Of).DistinctBy(t => t.Key).ToList());

    public static IReadOnlyList<ExportFile> BuildFiles(ModProject project, IReadOnlySet<string> existingTags, List<string> warnings)
    {
        warnings.AddRange(project.Balances.Select(b => Problem(project, b)).OfType<string>());

        var files = new List<ExportFile>();
        var balances = Exportable(project);
        if (balances.Count == 0)
            return files;

        warnings.AddRange(balances.SelectMany(b => b.Sides).Select(ItemExport.ImageProblem).OfType<string>());
        foreach (var other in DefinedElsewhere(project, balances))
            warnings.Add(other);

        var root = new PdxBlock();
        foreach (var balance in balances)
            root.Entries.Add(new PdxEntry(balance.Id, Build(balance)));
        files.Add(new ExportFile(BalancesPath(project), ItemExport.Document(root), false));

        if (LocalisationText.English(Texts(project).Texts) is { } localisation)
            files.Add(new ExportFile(LocalisationPath(project), localisation, true));

        if (ItemExport.Gfx(SidesWithImage(project).Select(s => (Sprite(s), ImageTarget(project, s)))) is { } gfx)
            files.Add(new ExportFile(GfxPath(project), gfx, false));

        var own = CountryExporter.OwnCountries(project, existingTags).Select(c => c.Tag).ToHashSet(StringComparer.Ordinal);
        var later = new PdxBlock();
        foreach (var group in balances.Where(b => b.StartsActive).GroupBy(b => b.CountryTag).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            if (group.Count() > 1)
                warnings.Add($"{group.Key} starts with {group.Count()} balances of power but a country can have only one, so it gets {group.First().Id}.");
            if (existingTags.Contains(group.Key))
                later.AddBlock(group.Key).Entries.Add(StartEntry(group.First().Id));
            else if (!own.Contains(group.Key))
                warnings.Add($"The balance of power {group.First().Id} should start with the country '{group.Key}', which neither the project nor the game defines.");
        }
        if (later.Entries.Count > 0)
        {
            var actions = new PdxBlock();
            actions.AddBlock("on_actions").AddBlock("on_startup").Entries.Add(new PdxEntry("effect", later));
            files.Add(new ExportFile(OnActionsPath(project), ItemExport.Document(actions), false));
        }
        return files;
    }

    public static IEnumerable<ExportCopy> PictureCopies(ModProject project) =>
        SidesWithImage(project).Select(s => new ExportCopy(s.Image, ImageTarget(project, s))).ToList();

    // the line that gives a country its balance when the game starts
    public static PdxEntry StartEntry(string id)
    {
        var block = new PdxBlock();
        block.Add("id", id).Add("set_default", "yes");
        return new PdxEntry("set_power_balance", block);
    }

    // as export writes it; also shown on the page
    public static string Preview(BalanceOfPower balance) => ItemExport.Single(balance.Id, Build(balance));
    public static string Preview(BalanceSide side) => ItemExport.Single("side", Build(side));
    public static string Preview(BalanceRange range) => ItemExport.Single("range", Build(range));

    private static PdxBlock Build(BalanceOfPower balance)
    {
        var block = new PdxBlock();
        ItemExport.AddBody(block, balance, "");
        foreach (var range in balance.Middle)
            block.Entries.Add(new PdxEntry("range", Build(range)));
        foreach (var side in balance.Sides)
            block.Entries.Add(new PdxEntry("side", Build(side)));
        return block;
    }

    private static PdxBlock Build(BalanceSide side)
    {
        var block = new PdxBlock();
        block.Add("id", side.Id);
        ItemExport.AddBody(block, side, Sprite(side));
        foreach (var range in side.Ranges)
            block.Entries.Add(new PdxEntry("range", Build(range)));
        return block;
    }

    private static PdxBlock Build(BalanceRange range)
    {
        var block = new PdxBlock();
        block.Add("id", range.Id);
        ItemExport.AddBody(block, range, "");
        return block;
    }

    private static string Sprite(BalanceSide side) => "GFX_bop_" + side.Id;

    private static string ImageTarget(ModProject project, BalanceSide side) =>
        $"gfx/interface/bop/{project.ModId}/{side.Id}{Path.GetExtension(side.Image).ToLowerInvariant()}";

    // a file of the mod's own that already defines one of the balances, e.g. after importing it in place
    private static IEnumerable<string> DefinedElsewhere(ModProject project, List<BalanceOfPower> balances)
    {
        if (string.IsNullOrWhiteSpace(project.ExportFolder))
            yield break;
        var dir = Path.Combine(project.ExportFolder, project.ModId, "common", "bop");
        if (!Directory.Exists(dir))
            yield break;
        foreach (var file in Directory.EnumerateFiles(dir).Where(f => Path.GetFileName(f) != Path.GetFileName(BalancesPath(project))).OrderBy(f => f, StringComparer.Ordinal))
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
            var keys = ScriptScanner.Scan(text).Where(l => l.Depth == 0).Select(l => l.Key).ToHashSet(StringComparer.Ordinal);
            foreach (var balance in balances.Where(b => keys.Contains(b.Id)))
                yield return $"common/bop/{Path.GetFileName(file)} in the mod folder already defines the balance of power {balance.Id}. Remove it there, or the game loads it twice.";
        }
    }
}
