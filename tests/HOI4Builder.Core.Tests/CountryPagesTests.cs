using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Projects;
using Xunit;

namespace HOI4Builder.Core.Tests;

// Setup, Names & identities, History and Appearance: export, health checks, saving and undo.
public sealed class CountryPagesTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "hoi4builder-country-pages-" + Guid.NewGuid().ToString("N"));

    public CountryPagesTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private string ModFile(string relative) =>
        Path.Combine(_root, "mod", "test_mod", relative.Replace('/', Path.DirectorySeparatorChar));

    private ModProject Project(Country country)
    {
        var tags = Path.Combine(_root, "hoi4", "common", "country_tags");
        Directory.CreateDirectory(tags);
        File.WriteAllText(Path.Combine(tags, "00_countries.txt"), "GER = \"countries/Germany.txt\"\n");

        var project = ModProject.CreateNew("Test Mod", "test_mod", "1.19.*", Path.Combine(_root, "mod"));
        project.GameInstallFolder = Path.Combine(_root, "hoi4");
        project.Countries.Add(country);
        return project;
    }

    private static Country Testland() => new("TST", "Testland")
    {
        CapitalStateId = 64,
        RulingIdeology = "democratic",
    };

    // a minimal .tga: an 18-byte header with the size, then black pixels
    private string Tga(string name, int width, int height)
    {
        var bytes = new byte[18 + width * height * 4];
        bytes[2] = 2;   // uncompressed true-colour
        bytes[12] = (byte)width; bytes[13] = (byte)(width >> 8);
        bytes[14] = (byte)height; bytes[15] = (byte)(height >> 8);
        bytes[16] = 32;
        var path = Path.Combine(_root, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static IEnumerable<string> Warnings(ModProject project) =>
        ProjectHealth.Evaluate(project).Warnings.Select(w => w.Message);

    // ---- Setup ----

    [Fact]
    public void SetupIsWrittenToHistory()
    {
        var c = Testland();
        c.StartingTechnologies.AddRange(new[] { "infantry_weapons", "tech_support" });
        c.StartingLaws.AddRange(new[] { "limited_conscription", "tst_spirit" });
        c.Stockpile["infantry_equipment_1"] = 1000;

        var history = CountryExporter.PreviewHistory(Project(c), c);

        Assert.Contains("set_technology = {\n\tinfantry_weapons = 1\n\ttech_support = 1\n}\n", history);
        Assert.Contains("add_ideas = {\n\tlimited_conscription\n\ttst_spirit\n}\n", history);
        Assert.Contains("add_equipment_to_stockpile = { type = infantry_equipment_1 amount = 1000 producer = TST }\n", history);
    }

    [Fact]
    public void EmptySetupWritesNoBlocks()
    {
        var c = Testland();
        var history = CountryExporter.PreviewHistory(Project(c), c);

        Assert.DoesNotContain("set_technology", history);
        Assert.DoesNotContain("add_ideas", history);
        Assert.DoesNotContain("add_equipment_to_stockpile", history);
    }

    [Fact]
    public void TwoLawsFromOneGroupAreAWarning()
    {
        var c = Testland();
        c.StartingLaws.AddRange(new[] { "volunteer_only", "limited_conscription", "civilian_economy" });

        Assert.Contains(Warnings(Project(c)), w => w.Contains("2 conscription laws"));
        Assert.DoesNotContain(Warnings(Project(c)), w => w.Contains("economy laws"));
    }

    [Fact]
    public void BadSetupIdsAndAmountsAreWarnings()
    {
        var c = Testland();
        c.StartingTechnologies.Add("not valid");
        c.StartingLaws.AddRange(new[] { "tst_spirit", "tst_spirit" });
        c.Stockpile["infantry_equipment_1"] = 0;
        var warnings = Warnings(Project(c)).ToList();

        Assert.Contains(warnings, w => w.Contains("\"not valid\" that is not a valid id"));
        Assert.Contains(warnings, w => w.Contains("tst_spirit more than once"));
        Assert.Contains(warnings, w => w.Contains("stockpile of infantry_equipment_1 is 0"));
    }

    // ---- Names & identities ----

    [Fact]
    public void IdeologyNamesAndIdentitiesAreLocalised()
    {
        var c = Testland();
        c.IdeologyNames["fascism"] = "Testlandic State";
        c.IdeologyDefiniteNames["fascism"] = "the Testlandic State";
        c.IdeologyAdjectives["fascism"] = "Testlandic";
        c.CosmeticIdentities.Add(new CosmeticIdentity
        {
            Id = "TST_kingdom", DisplayName = "Kingdom of Testland",
            DefiniteName = "the Kingdom of Testland", Adjective = "Royal Testlandic",
        });

        ModExporter.Export(Project(c));
        var loc = File.ReadAllText(ModFile("localisation/english/test_mod_countries_l_english.yml"));

        Assert.Contains(" TST_fascism:0 \"Testlandic State\"\n", loc);
        Assert.Contains(" TST_fascism_DEF:0 \"the Testlandic State\"\n", loc);
        Assert.Contains(" TST_fascism_ADJ:0 \"Testlandic\"\n", loc);
        Assert.Contains(" TST_kingdom:0 \"Kingdom of Testland\"\n", loc);
        Assert.Contains(" TST_kingdom_DEF:0 \"the Kingdom of Testland\"\n", loc);
        Assert.Contains(" TST_kingdom_ADJ:0 \"Royal Testlandic\"\n", loc);
    }

    [Fact]
    public void StartingIdentityIsSetInHistory()
    {
        var c = Testland();
        c.CosmeticIdentities.Add(new CosmeticIdentity { Id = "TST_kingdom", DisplayName = "Kingdom" });
        c.StartingCosmeticTag = "TST_kingdom";

        Assert.Contains("set_cosmetic_tag = TST_kingdom\n", CountryExporter.PreviewHistory(Project(c), c));
    }

    [Fact]
    public void IdentityProblemsAreReported()
    {
        var c = Testland();
        c.CosmeticIdentities.Add(new CosmeticIdentity { Id = "TST kingdom" });
        c.CosmeticIdentities.Add(new CosmeticIdentity { Id = "TST_a", DisplayName = "A" });
        c.CosmeticIdentities.Add(new CosmeticIdentity { Id = "TST_a", DisplayName = "A again" });
        c.StartingCosmeticTag = "TST_gone";
        var report = ProjectHealth.Evaluate(Project(c));

        Assert.Contains(report.Errors, e => e.Message.Contains("invalid id \"TST kingdom\""));
        Assert.Contains(report.Errors, e => e.Message.Contains("more than one cosmetic identity with the id TST_a"));
        Assert.Contains(report.Warnings, w => w.Message.Contains("TST_gone, which is not in its identity list"));
    }

    // ---- History ----

    [Fact]
    public void BrokenHistoryScriptShowsInHealth()
    {
        var c = Testland();
        c.HistoryScript = "add_ideas = {";

        Assert.Contains(Warnings(Project(c)), w => w.Contains("extra history script does not parse"));
    }

    [Fact]
    public void PreviewMatchesTheExportedFile()
    {
        var c = Testland();
        c.HistoryScript = "add_political_power = 50";
        var project = Project(c);

        ModExporter.Export(project);

        Assert.Equal(CountryExporter.PreviewHistory(project, c),
            File.ReadAllText(ModFile("history/countries/TST - Testland.txt")));
    }

    // ---- Appearance ----

    [Fact]
    public void ChosenCulturesAreWritten()
    {
        var c = Testland();
        c.GraphicalCulture = "asian_gfx";
        c.GraphicalCulture2d = "asian_2d";

        ModExporter.Export(Project(c));
        var text = File.ReadAllText(ModFile("common/countries/TST - Testland.txt"));

        Assert.Contains("graphical_culture = asian_gfx\n", text);
        Assert.Contains("graphical_culture_2d = asian_2d\n", text);
    }

    [Fact]
    public void FlagsAreCopiedToTheThreeFolders()
    {
        var c = Testland();
        c.Flags["TST"] = new FlagFiles { Large = Tga("l.tga", 82, 52), Medium = Tga("m.tga", 41, 26), Small = Tga("s.tga", 10, 7) };
        c.Flags["TST_fascism"] = new FlagFiles { Large = Tga("f.tga", 82, 52) };
        var project = Project(c);

        var result = ModExporter.Export(project);

        Assert.Equal(File.ReadAllBytes(Path.Combine(_root, "l.tga")), File.ReadAllBytes(ModFile("gfx/flags/TST.tga")));
        Assert.True(File.Exists(ModFile("gfx/flags/medium/TST.tga")));
        Assert.True(File.Exists(ModFile("gfx/flags/small/TST.tga")));
        Assert.True(File.Exists(ModFile("gfx/flags/TST_fascism.tga")));
        Assert.Contains("test_mod/gfx/flags/TST.tga", result.Written);

        var again = ModExporter.Export(project);
        Assert.DoesNotContain(again.Written, w => w.Contains("gfx/flags"));
    }

    [Fact]
    public void MissingFlagFileIsAnExportWarning()
    {
        var c = Testland();
        c.Flags["TST"] = new FlagFiles { Large = Path.Combine(_root, "gone.tga") };

        var result = ModExporter.Export(Project(c));

        Assert.Contains(result.Warnings, w => w.Contains("gone.tga was not found"));
        Assert.False(File.Exists(ModFile("gfx/flags/TST.tga")));
    }

    [Fact]
    public void FlagProblemsAreHealthWarnings()
    {
        var c = Testland();
        c.Flags["TST"] = new FlagFiles { Large = Tga("big.tga", 100, 60), Medium = Path.Combine(_root, "flag.png") };
        File.WriteAllText(Path.Combine(_root, "flag.png"), "not a tga");
        var warnings = Warnings(Project(c)).ToList();

        Assert.Contains(warnings, w => w.Contains("large TST flag is 100x60 pixels; the game expects 82x52"));
        Assert.Contains(warnings, w => w.Contains("medium TST flag is not a .tga file"));
        Assert.Contains(warnings, w => w.Contains("TST flag has no small image"));
    }

    [Fact]
    public void TgaSizeIsReadFromTheHeader()
    {
        Assert.True(TgaFile.TryReadSize(Tga("x.tga", 41, 26), out var w, out var h));
        Assert.Equal((41, 26), (w, h));
        Assert.False(TgaFile.TryReadSize(Path.Combine(_root, "none.tga"), out _, out _));
    }

    // ---- saving and undo ----

    [Fact]
    public void NewFieldsSurviveSaveAndLoad()
    {
        var c = Testland();
        c.IdeologyDefiniteNames["fascism"] = "the State";
        c.IdeologyAdjectives["fascism"] = "Statist";
        c.CosmeticIdentities.Add(new CosmeticIdentity { Id = "TST_k", DisplayName = "K", DefiniteName = "the K", Adjective = "Kish" });
        c.StartingCosmeticTag = "TST_k";
        c.Flags["TST"] = new FlagFiles { Large = "/a/l.tga", Medium = "/a/m.tga", Small = "/a/s.tga" };
        var project = Project(c);
        var path = Path.Combine(_root, "p.modpr");

        ProjectFile.Save(project, path);
        var loaded = ProjectFile.Load(path).Countries.Single();

        Assert.Equal("the State", loaded.IdeologyDefiniteNames["fascism"]);
        Assert.Equal("Statist", loaded.IdeologyAdjectives["fascism"]);
        Assert.Equal("Kish", loaded.CosmeticIdentities.Single().Adjective);
        Assert.Equal("TST_k", loaded.StartingCosmeticTag);
        Assert.Equal("/a/s.tga", loaded.Flags["TST"].Small);
    }

    [Fact]
    public void ListContentsCommandUndoes()
    {
        var list = new List<string> { "a", "b" };
        var stack = new UndoStack();

        stack.Execute(new ListContentsCommand<string>("x", list, new[] { "c" }));
        Assert.Equal(new[] { "c" }, list);

        stack.Undo();
        Assert.Equal(new[] { "a", "b" }, list);
    }

    [Fact]
    public void DictionaryEntryCommandSetsAndRemoves()
    {
        var dict = new Dictionary<string, int> { ["a"] = 1 };
        var stack = new UndoStack();

        stack.Execute(DictionaryEntryCommand<string, int>.Remove("x", dict, "a"));
        Assert.Empty(dict);
        stack.Undo();
        Assert.Equal(1, dict["a"]);

        stack.Execute(DictionaryEntryCommand<string, int>.Set("y", dict, "b", 2));
        Assert.Equal(2, dict["b"]);
        stack.Undo();
        Assert.False(dict.ContainsKey("b"));
    }
}
