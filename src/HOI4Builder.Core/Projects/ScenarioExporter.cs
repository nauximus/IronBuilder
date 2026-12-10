using System.Text.RegularExpressions;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Map;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// Writes the project's scenarios:
//   common/bookmarks/<mod>_bookmarks.txt                bookmarks = { bookmark = { ... } }
//   localisation/english/<mod>_scenarios_l_english.yml  names, descriptions and the featured countries' history
//   interface/<mod>_bookmarks.gfx                       sprites for pictures chosen on this computer
// Hiding the game's scenarios is replace_path="common/bookmarks" in the descriptor, which makes the
// game skip that folder of its own.
public static class ScenarioExporter
{
    public const string BookmarkFolder = "common/bookmarks";
    public const string DefaultPicture = "GFX_select_date_1936";

    private static readonly Regex Tag = new("^[A-Z][A-Z0-9]{2}$", RegexOptions.Compiled);

    public static string BookmarksPath(ModProject project) => $"{BookmarkFolder}/{project.ModId}_bookmarks.txt";
    public static string LocalisationPath(ModProject project) => LocalisationText.PathFor(project, "scenarios");
    public static string GfxPath(ModProject project) => $"interface/{project.ModId}_bookmarks.gfx";

    public static IEnumerable<string> PossibleFiles(ModProject project) => new[]
    {
        BookmarksPath(project), LocalisationPath(project), GfxPath(project),
    };

    // why a scenario is not exported, or null
    public static string? Problem(ModProject project, Scenario scenario)
    {
        if (!GameLists.IsScriptId(scenario.Id))
            return $"The scenario id '{scenario.Id}' should use only letters, digits, underscores, dots and dashes; it is not exported.";
        if (project.Scenarios.First(s => s.Id == scenario.Id) != scenario)
            return $"The scenario id {scenario.Id} is used more than once; only the first is exported.";
        if (GameScenarios.All(project).Any(s => s.Id == scenario.Id))
            return $"The game already has a scenario {scenario.Id}, so this one is not exported. Give it another id.";
        return ScenarioDates.Problem(scenario.Date) is { } problem ? $"The scenario {scenario.Id} is not exported: {problem}." : null;
    }

    public static List<Scenario> Exportable(ModProject project) =>
        project.Scenarios.Where(s => Problem(project, s) is null).ToList();

    // with no scenario of its own, the mod would leave the game none to start
    public static bool HidesGame(ModProject project) => project.HideGameScenarios && Exportable(project).Count > 0;

    public static string? PictureProblem(Scenario scenario)
    {
        if (!scenario.HasLocalPicture)
            return null;
        var file = scenario.Picture.Trim();
        if (!File.Exists(file))
            return $"The picture of {scenario.Id} was not found: {file}";
        return SpiritPictures.Extensions.Contains(Path.GetExtension(file).ToLowerInvariant())
            ? null : $"The picture of {scenario.Id} is not a .dds, .png or .tga file, which the game can't show.";
    }

    private static bool CopiesPicture(Scenario s) => s.HasLocalPicture && PictureProblem(s) is null;

    private static string Sprite(Scenario s) => "GFX_select_date_" + s.Id;

    private static string PictureTarget(ModProject project, Scenario s) =>
        $"gfx/interface/bookmarks/{project.ModId}/{s.Id}{Path.GetExtension(s.Picture.Trim()).ToLowerInvariant()}";

    public static bool IsKnownTag(ModProject project, string tag, BaseGameIndex? index = null)
    {
        if (tag == FeaturedCountry.OtherTag || project.FindCountry(tag) != null)
            return true;
        if (!Tag.IsMatch(tag))
            return false;
        var tags = (index ?? BaseGameIndex.For(project)).Tags;
        return tags.Count == 0 || tags.Contains(tag);
    }

    public static TextGroup Texts(ModProject project) => new("scenarios", false, Exportable(project)
        .SelectMany(s => ModTexts.Of(s)).DistinctBy(t => t.Key).ToList());

    public static IReadOnlyList<ExportFile> BuildFiles(ModProject project, List<string> warnings)
    {
        var files = new List<ExportFile>();
        if (project.Scenarios.Count == 0)
        {
            if (project.HideGameScenarios)
                warnings.Add("The game's scenarios were not hidden, because the project has none to take their place.");
            return files;
        }

        warnings.AddRange(project.Scenarios.Select(s => Problem(project, s)).OfType<string>());
        var scenarios = Exportable(project);
        if (scenarios.Count == 0)
        {
            if (project.HideGameScenarios)
                warnings.Add("The game's scenarios were not hidden, because none of the project's was exported.");
            return files;
        }
        warnings.AddRange(scenarios.Select(PictureProblem).OfType<string>().Select(p => p.TrimEnd('.') + "; the game's 1936 picture is used."));

        // one of them should be picked at first when the game's are gone
        var byDefault = scenarios.FirstOrDefault(s => s.IsDefault) ?? (HidesGame(project) ? scenarios[0] : null);
        var root = new PdxBlock();
        var bookmarks = root.AddBlock("bookmarks");
        foreach (var s in scenarios)
            bookmarks.Entries.Add(new PdxEntry("bookmark", Build(project, s, s == byDefault, warnings)));
        files.Add(new ExportFile(BookmarksPath(project), ItemExport.Document(root), false));

        if (LocalisationText.English(Texts(project).Texts) is { } localisation)
            files.Add(new ExportFile(LocalisationPath(project), localisation, true));
        if (ItemExport.Gfx(scenarios.Where(CopiesPicture).Select(s => (Sprite(s), PictureTarget(project, s)))) is { } gfx)
            files.Add(new ExportFile(GfxPath(project), gfx, false));
        return files;
    }

    public static IEnumerable<ExportCopy> PictureCopies(ModProject project) =>
        Exportable(project).Where(CopiesPicture).Select(s => new ExportCopy(s.Picture.Trim(), PictureTarget(project, s))).ToList();

    // the block as export writes it; also shown on the page
    public static string Preview(ModProject project, Scenario scenario) =>
        ItemExport.Single("bookmark", Build(project, scenario, scenario.IsDefault, new List<string>()));

    private static PdxBlock Build(ModProject project, Scenario s, bool isDefault, List<string> warnings)
    {
        var block = new PdxBlock();
        var extra = Extra(s.ExtraScript, $"The advanced script of {s.Id}", warnings);
        var countries = new List<FeaturedCountry>();
        foreach (var country in s.Countries)
        {
            if (IsKnownTag(project, country.Tag))
                countries.Add(country);
            else
                warnings.Add($"The scenario {s.Id} features '{country.Tag}', which is not a country of the project or the game; it was left out.");
        }

        if (extra.Find("name") is null)
            block.Add("name", s.NameKey, quoted: true);
        if (extra.Find("desc") is null)
            block.Add("desc", s.DescriptionKey, quoted: true);
        block.Add("date", s.Date.Trim());

        var picture = CopiesPicture(s) ? Sprite(s) : s.HasLocalPicture || string.IsNullOrWhiteSpace(s.Picture) ? DefaultPicture : s.Picture.Trim();
        block.Add("picture", picture, quoted: true);

        var first = string.IsNullOrWhiteSpace(s.DefaultCountry) || !IsKnownTag(project, s.DefaultCountry)
            ? countries.FirstOrDefault(c => !c.IsOther)?.Tag : s.DefaultCountry;
        if (first != null)
            block.Add("default_country", first, quoted: true);
        if (isDefault)
            block.Add("default", "yes");

        block.Entries.AddRange(extra.Entries.Where(e => e.Key != "effect"));
        foreach (var country in countries)
            block.Entries.Add(new PdxEntry(country.Tag, Build(s, country, warnings)) { KeyQuoted = true });

        // the game's files call randomize_weather obligatory in every bookmark
        var effect = new PdxBlock();
        foreach (var e in extra.FindAll("effect").Select(e => e.Value).OfType<PdxBlock>())
            effect.Entries.AddRange(e.Entries);
        if (effect.Find("randomize_weather") is null)
            effect.Entries.Insert(0, new PdxEntry("randomize_weather", new PdxScalar("12345")));
        block.Entries.Add(new PdxEntry("effect", effect));
        return block;
    }

    private static PdxBlock Build(Scenario s, FeaturedCountry country, List<string> warnings)
    {
        var block = new PdxBlock();
        var extra = Extra(country.ExtraScript, $"The advanced script of {country.Tag} in {s.Id}", warnings);
        if (country.IsMinor)
            block.Add("minor", "yes");
        if (extra.Find("history") is null)
            block.Add("history", s.HistoryKey(country), quoted: true);
        if (!string.IsNullOrWhiteSpace(country.Ideology))
            block.Add("ideology", country.Ideology.Trim());
        block.Entries.AddRange(extra.Entries);
        foreach (var (key, ids) in new[] { ("ideas", country.Ideas), ("focuses", country.Focuses) })
        {
            var good = ids.Where(GameLists.IsGameId).ToList();
            if (good.Count == 0)
                continue;
            var list = block.AddBlock(key);
            foreach (var id in good)
                list.AddBare(id);
        }
        return block;
    }

    private static PdxBlock Extra(string script, string what, List<string> warnings)
    {
        if (string.IsNullOrWhiteSpace(script))
            return new PdxBlock();
        if (PdxParser.TryParse(script, out var block, out var error))
            return block!;
        warnings.Add($"{what} was left out because it does not parse: {error!.Message}");
        return new PdxBlock();
    }
}
