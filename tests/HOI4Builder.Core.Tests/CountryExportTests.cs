using HOI4Builder.Core.Projects;
using Xunit;

namespace HOI4Builder.Core.Tests;

public sealed class CountryExportTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "hoi4builder-country-tests-" + Guid.NewGuid().ToString("N"));

    public CountryExportTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private string ModFile(string relative) =>
        Path.Combine(_root, "mod", "test_mod", relative.Replace('/', Path.DirectorySeparatorChar));

    private string Read(string relative) => File.ReadAllText(ModFile(relative));

    // an install folder whose only base-game country is GER
    private ModProject Project()
    {
        var tags = Path.Combine(_root, "hoi4", "common", "country_tags");
        Directory.CreateDirectory(tags);
        File.WriteAllText(Path.Combine(tags, "00_countries.txt"), "GER = \"countries/Germany.txt\"\n");

        var project = ModProject.CreateNew("Test Mod", "test_mod", "1.19.*", Path.Combine(_root, "mod"));
        project.GameInstallFolder = Path.Combine(_root, "hoi4");
        TestGame.WriteNames(project.GameInstallFolder);
        return project;
    }

    private static Country Testland()
    {
        var c = new Country("TST", "Testland")
        {
            DefinitieName = "the Republic of Testland",
            Adjective = "Testlandic",
            CapitalStateId = 64,
            RulingIdeology = "democratic",
            LastElection = new DateOnly(1936, 11, 3),
            ElectionFrequency = 48,
            Stability = 65,
            WarSupport = 20,
            ResearchSlots = 4,
            Convoys = 12,
            MapColor = new Rgb(10, 20, 30),
        };
        c.PartyPopularity["democratic"] = 70;
        c.PartyPopularity["fascism"] = 30;
        c.PartyNames["democratic"] = new PartyName { Name = "TDP", LongName = "Testland Democratic Party" };
        c.IdeologyNames["fascism"] = "Testlandic State";
        return c;
    }

    [Fact]
    public void OwnCountryGetsAllFourFiles()
    {
        var project = Project();
        project.Countries.Add(Testland());

        var result = ModExporter.Export(project);

        Assert.Empty(result.Warnings);
        Assert.Equal("TST = \"countries/TST - Testland.txt\"\n", Read("common/country_tags/test_mod_countries.txt"));
        Assert.True(File.Exists(ModFile("common/countries/TST - Testland.txt")));
        Assert.True(File.Exists(ModFile("history/countries/TST - Testland.txt")));
        Assert.True(File.Exists(ModFile("localisation/english/test_mod_countries_l_english.yml")));
    }

    [Fact]
    public void CommonFileHasCultureAndColour()
    {
        var project = Project();
        project.Countries.Add(Testland());

        ModExporter.Export(project);
        var text = Read("common/countries/TST - Testland.txt");

        Assert.StartsWith(CountryExporter.GeneratedMarker + "\n", text);
        Assert.Contains("graphical_culture = western_european_gfx\n", text);
        Assert.Contains("graphical_culture_2d = western_european_2d\n", text);
        Assert.Contains("color = { 10 20 30 }\n", text);
    }

    [Fact]
    public void HistoryFileHasCapitalStatsAndPolitics()
    {
        var project = Project();
        project.Countries.Add(Testland());

        ModExporter.Export(project);
        var text = Read("history/countries/TST - Testland.txt");

        Assert.Contains("capital = 64\n", text);
        Assert.Contains("set_research_slots = 4\n", text);
        Assert.Contains("set_stability = 0.65\n", text);
        Assert.Contains("set_war_support = 0.2\n", text);
        Assert.Contains("set_convoys = 12\n", text);
        Assert.Contains(
            "set_politics = {\n\truling_party = democratic\n\tlast_election = \"1936.11.3\"\n" +
            "\telection_frequency = 48\n\telections_allowed = yes\n}\n", text);
        Assert.Contains("set_popularities = {\n\tdemocratic = 70\n\tfascism = 30\n}\n", text);
    }

    [Fact]
    public void SubjectsBecomePuppetOrSetAutonomy()
    {
        var project = Project();
        var country = Testland();
        country.Subjects.Add(new SubjectRelation { TargetTag = "AAA" });
        country.Subjects.Add(new SubjectRelation { TargetTag = "BBB", AutonomyType = "autonomy_dominion", FreedomPercent = 40 });
        project.Countries.Add(country);

        ModExporter.Export(project);
        var text = Read("history/countries/TST - Testland.txt");

        Assert.Contains("puppet = AAA\n", text);
        Assert.Contains("set_autonomy = {\n\ttarget = BBB\n\tautonomous_state = autonomy_dominion\n\tfreedom_level = 0.4\n}\n", text);
    }

    [Fact]
    public void ExtraHistoryScriptIsAppendedWhenItParses()
    {
        var project = Project();
        var country = Testland();
        country.HistoryScript = "add_ideas = { tst_spirit }";
        project.Countries.Add(country);

        ModExporter.Export(project);

        Assert.Contains("add_ideas = { tst_spirit }\n", Read("history/countries/TST - Testland.txt"));
    }

    [Fact]
    public void BrokenHistoryScriptIsLeftOutWithAWarning()
    {
        var project = Project();
        var country = Testland();
        country.HistoryScript = "add_ideas = { tst_spirit";
        project.Countries.Add(country);

        var result = ModExporter.Export(project);

        Assert.DoesNotContain("tst_spirit", Read("history/countries/TST - Testland.txt"));
        Assert.Contains(result.Warnings, w => w.Contains("TST's extra history script"));
    }

    [Fact]
    public void LocalisationHasNamesAndParties()
    {
        var project = Project();
        project.Countries.Add(Testland());

        ModExporter.Export(project);
        var bytes = File.ReadAllBytes(ModFile("localisation/english/test_mod_countries_l_english.yml"));
        var text = File.ReadAllText(ModFile("localisation/english/test_mod_countries_l_english.yml"));

        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3).ToArray());
        Assert.StartsWith("l_english:\n", text);
        Assert.Contains(" TST:0 \"Testland\"\n", text);
        Assert.Contains(" TST_DEF:0 \"the Republic of Testland\"\n", text);
        Assert.Contains(" TST_ADJ:0 \"Testlandic\"\n", text);
        Assert.Contains(" TST_democratic_party:0 \"TDP\"\n", text);
        Assert.Contains(" TST_democratic_party_long:0 \"Testland Democratic Party\"\n", text);
        Assert.Contains(" TST_fascism:0 \"Testlandic State\"\n", text);
    }

    [Fact]
    public void BaseGameCountryIsSkipped()
    {
        var project = Project();
        project.Countries.Add(new Country("GER", "GER"));   // e.g. added for a focus tree

        var result = ModExporter.Export(project);

        Assert.Empty(result.Warnings);
        Assert.False(Directory.Exists(ModFile("history/countries")));
        Assert.False(File.Exists(ModFile("common/country_tags/test_mod_countries.txt")));
    }

    [Fact]
    public void EditedBaseGameCountryWarnsThatChangesWereNotExported()
    {
        var project = Project();
        project.Countries.Add(new Country("GER", "GER") { Stability = 40 });

        var result = ModExporter.Export(project);

        Assert.Contains(result.Warnings, w => w.StartsWith("GER already exist"));
        Assert.False(Directory.Exists(ModFile("history/countries")));
    }

    [Fact]
    public void SubmodTreatsTheBaseModsCountriesAsExisting()
    {
        var project = Project();
        var baseMod = Path.Combine(_root, "basemod");
        Directory.CreateDirectory(Path.Combine(baseMod, "common", "country_tags"));
        File.WriteAllText(Path.Combine(baseMod, "common", "country_tags", "mod_countries.txt"), "BAS = \"countries/Base.txt\"\n");
        project.isSubmod = true;
        project.ImportFromFolder = baseMod;
        project.Countries.Add(new Country("BAS", "Base"));

        ModExporter.Export(project);

        Assert.False(File.Exists(ModFile("common/country_tags/test_mod_countries.txt")));
    }

    [Fact]
    public void MissingCapitalAndIdeologyAreWarnings()
    {
        var project = Project();
        project.Countries.Add(new Country("NEW", "Newland"));

        var result = ModExporter.Export(project);

        Assert.Contains(result.Warnings, w => w.Contains("NEW has no capital"));
        Assert.Contains(result.Warnings, w => w.Contains("NEW has no ruling ideology"));
        Assert.DoesNotContain("set_politics", Read("history/countries/NEW - Newland.txt"));
    }

    [Fact]
    public void RenamedCountryRetiresItsOldFiles()
    {
        var project = Project();
        var country = Testland();
        project.Countries.Add(country);
        ModExporter.Export(project);

        country.Name = "Newland";
        var result = ModExporter.Export(project);

        Assert.False(File.Exists(ModFile("history/countries/TST - Testland.txt")));
        Assert.True(File.Exists(ExportBackup.PathFor(ModFile(""), ModFile("history/countries/TST - Testland.txt"))));
        Assert.True(File.Exists(ModFile("history/countries/TST - Newland.txt")));
        Assert.Contains(result.Warnings, w => w.Contains("Retired history/countries/TST - Testland.txt"));
        Assert.Equal("TST = \"countries/TST - Newland.txt\"\n", Read("common/country_tags/test_mod_countries.txt"));
    }

    [Fact]
    public void OldBakFilesAreMovedOutOfTheMod()
    {
        var project = Project();
        project.Countries.Add(Testland());
        var oldBackup = ModFile("common/ideologies/00_ideologies.txt.bak");
        Directory.CreateDirectory(Path.GetDirectoryName(oldBackup)!);
        File.WriteAllText(oldBackup, "ideologies = { }\n");

        var result = ModExporter.Export(project);

        Assert.False(File.Exists(oldBackup));
        Assert.True(File.Exists(Path.Combine(_root, "mod", "test_mod_backup", "common", "ideologies", "00_ideologies.txt")));
        Assert.Contains(result.Warnings, w => w.StartsWith("Moved 1 old .bak file(s)"));
        Assert.Empty(Directory.GetFiles(ModFile(""), "*.bak", SearchOption.AllDirectories));
    }

    [Fact]
    public void ChangedLauncherFileIsBackedUpBesideTheModsOtherFiles()
    {
        var project = Project();
        ModExporter.Export(project);
        File.WriteAllText(Path.Combine(_root, "mod", "test_mod.mod.bak"), "old\n");

        project.GameVersion = "1.20.*";
        var result = ModExporter.Export(project);   // used to copy test_mod.mod onto itself and throw

        Assert.Contains("1.20.*", File.ReadAllText(Path.Combine(_root, "mod", "test_mod.mod")));
        Assert.Contains("1.19.*", File.ReadAllText(Path.Combine(_root, "mod", "test_mod_backup", "test_mod.mod")));
        Assert.False(File.Exists(Path.Combine(_root, "mod", "test_mod.mod.bak")));
        Assert.Contains(result.Warnings, w => w.StartsWith("Moved 1 old .bak file(s)"));
    }

    [Fact]
    public void HandWrittenFilesAreNeverRetired()
    {
        var project = Project();
        project.Countries.Add(Testland());
        var handWritten = ModFile("history/countries/ZZZ - Mine.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(handWritten)!);
        File.WriteAllText(handWritten, "capital = 1\n");

        ModExporter.Export(project);

        Assert.True(File.Exists(handWritten));
    }

    [Fact]
    public void RemovingTheLastCountryRetiresTagsAndLocalisation()
    {
        var project = Project();
        project.Countries.Add(Testland());
        ModExporter.Export(project);

        project.Countries.Clear();
        ModExporter.Export(project);

        Assert.False(File.Exists(ModFile("common/country_tags/test_mod_countries.txt")));
        Assert.False(File.Exists(ModFile("localisation/english/test_mod_countries_l_english.yml")));
        Assert.False(File.Exists(ModFile("common/countries/TST - Testland.txt")));
    }

    [Fact]
    public void SecondExportOfUnchangedProjectWritesNothing()
    {
        var project = Project();
        project.Countries.Add(Testland());
        ModExporter.Export(project);

        var second = ModExporter.Export(project);

        Assert.Empty(second.Written);
        Assert.Empty(second.Warnings);
    }

    // ---- character names ----

    [Fact]
    public void NamesComeFromTheBaseGameCountryThatFitsTheCulture()
    {
        var project = Project();
        project.Countries.Add(Testland());   // western European, so ENG's names

        ModExporter.Export(project);
        var text = Read("common/names/test_mod_names.txt");

        Assert.StartsWith(CountryExporter.GeneratedMarker + "\n", text);
        Assert.Contains("TST = {\n\tmale = {\n\t\tnames = { Arthur George }\n\t}\n", text);
        Assert.Contains("\tfemale = {\n\t\tnames = { Mary }\n\t}\n", text);
        Assert.Contains("\tsurnames = { Smith Brown }\n", text);
        Assert.Contains("\tcallsigns = { \"The King\" Eagle }\n", text);
        Assert.DoesNotContain("o_operation", text);
    }

    [Fact]
    public void OwnNamesReplaceTheGamesListAndNamesFromPicksTheSource()
    {
        var project = Project();
        var country = Testland();
        country.NamesFrom = "chi";
        country.Surnames = new List<string> { "Van Dyke", "Tester" };
        project.Countries.Add(country);

        ModExporter.Export(project);
        var text = Read("common/names/test_mod_names.txt");

        Assert.Contains("names = { Wei }", text);
        Assert.Contains("\tsurnames = { \"Van Dyke\" Tester }\n", text);
        Assert.DoesNotContain("female", text);   // CHI has no female names here
    }

    [Fact]
    public void CountryWithoutAnyNamesIsLeftOutWithAWarning()
    {
        var project = Project();
        var country = Testland();
        country.NamesFrom = "XXX";
        project.Countries.Add(country);

        var result = ModExporter.Export(project);

        Assert.False(File.Exists(ModFile("common/names/test_mod_names.txt")));
        Assert.Contains(result.Warnings, w => w.StartsWith("TST takes its character names from XXX"));
        Assert.Contains(result.Warnings, w => w.StartsWith("TST has no character names"));
    }

    [Fact]
    public void NamesSurviveSavingTheProject()
    {
        var project = Project();
        var country = Testland();
        country.NamesFrom = "ENG";
        country.MaleNames = new List<string> { "Tom" };
        project.Countries.Add(country);
        var path = Path.Combine(_root, "p.hoi4proj");

        ProjectFile.Save(project, path);
        var loaded = ProjectFile.Load(path).Countries[0];

        Assert.Equal("ENG", loaded.NamesFrom);
        Assert.Equal(new[] { "Tom" }, loaded.MaleNames);
        Assert.Empty(loaded.Surnames);
    }

    [Fact]
    public void TypedNamesAreSplitOnLinesAndCommas()
    {
        Assert.Equal(new[] { "Ann", "Mary Jane", "Bo" }, CountryNames.Parse("Ann, Mary Jane\n\n Bo \r\nAnn"));
    }

    [Theory]
    [InlineData("Testland", "TST - Testland.txt")]
    [InlineData("TST", "TST.txt")]
    [InlineData("A/B: C?", "TST - A_B_ C_.txt")]
    public void FileNamesStartWithTheTag(string name, string expected)
    {
        Assert.Equal(expected, CountryExporter.FileNameFor(new Country("TST", name)));
    }
}
