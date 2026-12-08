using HOI4Builder.Core.Projects;
using Xunit;

namespace HOI4Builder.Core.Tests;

public sealed class CountryImportTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "hoi4builder-country-import-" + Guid.NewGuid().ToString("N"));

    public CountryImportTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    // a hand-made mod folder
    private string Mod => Path.Combine(_root, "handmade");

    private void Write(string relative, string text)
    {
        var path = Path.Combine(Mod, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private ImportResult Import(string? folder = null) => ModImporter.ImportFolder(folder ?? Mod);

    private string InstallFolder()
    {
        var tags = Path.Combine(_root, "hoi4", "common", "country_tags");
        Directory.CreateDirectory(tags);
        File.WriteAllText(Path.Combine(tags, "00_countries.txt"), "GER = \"countries/Germany.txt\"\n");
        TestGame.WriteNames(Path.Combine(_root, "hoi4"));
        return Path.Combine(_root, "hoi4");
    }

    private string Tga(string name)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllBytes(path, new byte[] { 0, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 82, 0, 52, 0, 32, 0 });
        return path;
    }

    // a country with something in every field export writes
    private Country Full()
    {
        var c = new Country("TST", "Testland")
        {
            DefinitieName = "the Republic of Testland",
            Adjective = "Testlandic",
            CapitalStateId = 64,
            RulingIdeology = "democratic",
            ElectionsAllowed = false,
            ElectionFrequency = 60,
            LastElection = new DateOnly(1936, 11, 3),
            Stability = 65,
            WarSupport = 20,
            ResearchSlots = 4,
            Convoys = 12,
            StartingCosmeticTag = "TST_kingdom",
            GraphicalCulture = "asian_gfx",
            GraphicalCulture2d = "asian_2d",
            MapColor = new Rgb(10, 20, 30),
            HistoryScript = "recruit_character = TST_leader\n1939.1.1 = {\n\tadd_political_power = 100\n}",
        };
        c.PartyPopularity["democratic"] = 70;
        c.PartyPopularity["fascism"] = 30;
        c.PartyNames["democratic"] = new PartyName { Name = "TDP", LongName = "Testland Democratic Party" };
        c.IdeologyNames["fascism"] = "Testlandic State";
        c.IdeologyDefiniteNames["fascism"] = "the Testlandic State";
        c.IdeologyAdjectives["fascism"] = "Statist";
        c.Subjects.Add(new SubjectRelation { TargetTag = "AAA" });
        c.Subjects.Add(new SubjectRelation { TargetTag = "BBB", AutonomyType = "autonomy_dominion", FreedomPercent = 40 });
        c.StartingTechnologies.AddRange(new[] { "infantry_weapons", "tech_support" });
        c.StartingLaws.AddRange(new[] { "limited_conscription", "tst_spirit" });
        c.Stockpile["infantry_equipment_1"] = 1000;
        c.CosmeticIdentities.Add(new CosmeticIdentity { Id = "TST_kingdom", DisplayName = "Kingdom of Testland", DefiniteName = "the Kingdom", Adjective = "Royal" });
        c.Flags["TST"] = new FlagFiles { Large = Tga("l.tga"), Medium = Tga("m.tga"), Small = Tga("s.tga") };
        c.Flags["TST_fascism"] = new FlagFiles { Large = Tga("f.tga") };
        return c;
    }

    private string ExportFull(string exportName, out ModProject project)
    {
        project = ModProject.CreateNew("Test Mod", "test_mod", "1.19.*", Path.Combine(_root, exportName));
        project.GameInstallFolder = InstallFolder();
        project.Countries.Add(Full());
        var result = ModExporter.Export(project);
        Assert.Empty(result.Warnings);
        return result.ModFolder;
    }

    // ---- round trip ----

    [Fact]
    public void ExportThenImportGivesTheSameCountry()
    {
        var folder = ExportFull("export", out _);
        var result = Import(folder);
        var c = Assert.Single(result.Project.Countries);
        var expected = Full();

        Assert.DoesNotContain(result.Warnings, w => !w.Contains("descriptor"));
        Assert.Equal(expected.Name, c.Name);
        Assert.Equal(expected.DefinitieName, c.DefinitieName);
        Assert.Equal(expected.Adjective, c.Adjective);
        Assert.Equal(expected.CapitalStateId, c.CapitalStateId);
        Assert.Equal(expected.RulingIdeology, c.RulingIdeology);
        Assert.Equal(expected.ElectionsAllowed, c.ElectionsAllowed);
        Assert.Equal(expected.ElectionFrequency, c.ElectionFrequency);
        Assert.Equal(expected.LastElection, c.LastElection);
        Assert.Equal(expected.Stability, c.Stability);
        Assert.Equal(expected.WarSupport, c.WarSupport);
        Assert.Equal(expected.ResearchSlots, c.ResearchSlots);
        Assert.Equal(expected.Convoys, c.Convoys);
        Assert.Equal(expected.StartingCosmeticTag, c.StartingCosmeticTag);
        Assert.Equal(expected.GraphicalCulture, c.GraphicalCulture);
        Assert.Equal(expected.GraphicalCulture2d, c.GraphicalCulture2d);
        Assert.Equal(expected.MapColor, c.MapColor);
        Assert.Equal(expected.PartyPopularity, c.PartyPopularity);
        Assert.Equal("Testland Democratic Party", c.PartyNames["democratic"].LongName);
        Assert.Equal("TDP", c.PartyNames["democratic"].Name);
        Assert.Equal(expected.IdeologyNames, c.IdeologyNames);
        Assert.Equal(expected.IdeologyDefiniteNames, c.IdeologyDefiniteNames);
        Assert.Equal(expected.IdeologyAdjectives, c.IdeologyAdjectives);
        Assert.Equal(expected.StartingTechnologies, c.StartingTechnologies);
        Assert.Equal(expected.StartingLaws, c.StartingLaws);
        Assert.Equal(expected.Stockpile, c.Stockpile);
        Assert.Equal(new[] { ("AAA", "", 50.0), ("BBB", "autonomy_dominion", 40.0) },
            c.Subjects.Select(s => (s.TargetTag, s.AutonomyType, s.FreedomPercent)));
        var identity = Assert.Single(c.CosmeticIdentities);
        Assert.Equal(("TST_kingdom", "Kingdom of Testland", "the Kingdom", "Royal"),
            (identity.Id, identity.DisplayName, identity.DefiniteName, identity.Adjective));
        Assert.Equal(expected.HistoryScript, c.HistoryScript);
        Assert.Equal(Path.Combine(folder, "gfx", "flags", "small", "TST.tga"), c.Flags["TST"].Small);
        Assert.NotNull(c.Flags["TST_fascism"].Large);
    }

    [Fact]
    public void ReExportingAnImportGivesIdenticalFiles()
    {
        var first = ExportFull("first", out _);
        var imported = Import(first).Project;
        imported.ExportFolder = Path.Combine(_root, "second");
        imported.ModId = "test_mod";
        imported.GameInstallFolder = InstallFolder();

        var second = ModExporter.Export(imported).ModFolder;

        foreach (var relative in new[]
                 {
                     "common/country_tags/test_mod_countries.txt",
                     "common/countries/TST - Testland.txt",
                     "history/countries/TST - Testland.txt",
                     "localisation/english/test_mod_countries_l_english.yml",
                     "gfx/flags/TST.tga",
                 })
        {
            Assert.Equal(File.ReadAllBytes(Path.Combine(first, relative)), File.ReadAllBytes(Path.Combine(second, relative)));
        }
    }

    // ---- hand-written mods ----

    [Fact]
    public void VanillaStyleHistoryIsReadAndTheRestKept()
    {
        Write("common/country_tags/my_tags.txt", "TST = \"countries/Testland.txt\"\n");
        Write("common/countries/Testland.txt", "graphical_culture = eastern_european_gfx\ncolor = rgb { 200 100 50 }\n");
        Write("history/countries/TST - Testland.txt", """
            capital = 12 # the capital
            oob = "TST_1936"
            set_research_slots = 3
            set_technology = {
                infantry_weapons = 1
                popup = no
            }
            add_ideas = tst_spirit
            set_politics = {
                ruling_party = fascism
                last_election = "1934.3.1"
                election_frequency = 48
                elections_allowed = no
            }
            set_popularities = { fascism = 60 neutrality = 40 }
            # starting leader
            recruit_character = TST_leader
            1939.1.1 = {
                add_political_power = 1200
            }
            """);

        var c = Assert.Single(Import().Project.Countries);

        Assert.Equal(12, c.CapitalStateId);
        Assert.Equal("eastern_european_gfx", c.GraphicalCulture);
        Assert.Equal(new Rgb(200, 100, 50), c.MapColor);
        Assert.Equal(new[] { "infantry_weapons" }, c.StartingTechnologies);
        Assert.Equal(new[] { "tst_spirit" }, c.StartingLaws);
        Assert.Equal("fascism", c.RulingIdeology);
        Assert.False(c.ElectionsAllowed);
        Assert.Equal(new DateOnly(1934, 3, 1), c.LastElection);
        Assert.Equal(60, c.PartyPopularity["fascism"]);

        // everything the forms don't cover stays, comments included
        Assert.Contains("oob = \"TST_1936\"", c.HistoryScript);
        Assert.Contains("# starting leader", c.HistoryScript);
        Assert.Contains("recruit_character = TST_leader", c.HistoryScript);
        Assert.Contains("1939.1.1 = {", c.HistoryScript);
        Assert.DoesNotContain("capital", c.HistoryScript);
        Assert.DoesNotContain("set_politics", c.HistoryScript);
    }

    [Fact]
    public void OldPartiesFormatGivesPopularity()
    {
        Write("common/country_tags/t.txt", "TST = \"countries/T.txt\"\n");
        Write("history/countries/TST.txt",
            "set_politics = { parties = { democratic = { popularity = 55 } communism = { popularity = 45 } } ruling_party = democratic }\n");

        var c = Assert.Single(Import().Project.Countries);

        Assert.Equal(55, c.PartyPopularity["democratic"]);
        Assert.Equal(45, c.PartyPopularity["communism"]);
        Assert.Equal("", c.HistoryScript);
    }

    [Fact]
    public void BlocksWithUnknownPartsAreKeptWhole()
    {
        Write("common/country_tags/t.txt", "TST = \"countries/T.txt\"\n");
        Write("history/countries/TST.txt", """
            set_politics = { ruling_party = democratic some_new_key = yes }
            add_equipment_to_stockpile = { type = infantry_equipment_1 amount = 500 producer = GER }
            set_autonomy = { target = AAA autonomous_state = autonomy_puppet end_wars = no }
            """);

        var c = Assert.Single(Import().Project.Countries);

        Assert.Equal("", c.RulingIdeology);
        Assert.Empty(c.Stockpile);
        Assert.Empty(c.Subjects);
        Assert.Contains("some_new_key", c.HistoryScript);
        Assert.Contains("producer = GER", c.HistoryScript);
        Assert.Contains("end_wars", c.HistoryScript);
    }

    [Theory]
    [InlineData("color = { 1 2 3 }", 1, 2, 3)]
    [InlineData("color = rgb { 255 0 128 }", 255, 0, 128)]
    [InlineData("color = hsv { 0 1 1 }", 255, 0, 0)]
    [InlineData("color = HSV { 0.3333333 1 0.5 }", 0, 128, 0)]
    public void ColoursInEveryFormat(string line, int r, int g, int b)
    {
        Write("common/country_tags/t.txt", "TST = \"countries/T.txt\"\n");
        Write("common/countries/T.txt", line + "\n");

        Assert.Equal(new Rgb((byte)r, (byte)g, (byte)b), Assert.Single(Import().Project.Countries).MapColor);
    }

    [Fact]
    public void LocalisationIncludingReplaceFolderAndEscapes()
    {
        Write("common/country_tags/t.txt", "TST = \"countries/T.txt\"\n");
        Write("localisation/english/a_l_english.yml", "﻿l_english:\n TST:0 \"Old name\"\n TST_ADJ: \"The \\\"Best\\\"\" # note\n");
        Write("localisation/english/replace/b_l_english.yml", "l_english:\n TST:1 \"New name\"\n");

        var c = Assert.Single(Import().Project.Countries);

        Assert.Equal("New name", c.Name);
        Assert.Equal("The \"Best\"", c.Adjective);
    }

    [Fact]
    public void IdentitiesComeFromCosmeticFileAndStartingTag()
    {
        Write("common/country_tags/t.txt", "TST = \"countries/T.txt\"\n");
        Write("common/countries/cosmetic.txt", "TST_empire = { color = rgb { 1 2 3 } }\nGER_reich = { color = rgb { 1 2 3 } }\n");
        Write("history/countries/TST.txt", "set_cosmetic_tag = TST_kingdom\n");
        Write("localisation/english/t_l_english.yml", "l_english:\n TST_empire:0 \"Empire\"\n TST_kingdom:0 \"Kingdom\"\n");

        var c = Assert.Single(Import().Project.Countries);

        Assert.Equal(new[] { "TST_kingdom", "TST_empire" }, c.CosmeticIdentities.Select(i => i.Id));
        Assert.Equal("Kingdom", c.CosmeticIdentities[0].DisplayName);
        Assert.Equal("TST_kingdom", c.StartingCosmeticTag);
    }

    [Fact]
    public void BaseGameHistoryOverridesAreReportedNotImported()
    {
        Write("common/country_tags/t.txt", "TST = \"countries/T.txt\"\n");
        Write("history/countries/GER - Germany.txt", "capital = 64\n");

        var result = Import();

        Assert.DoesNotContain(result.Project.Countries, c => c.Tag == "GER");
        Assert.Contains(result.Warnings, w => w.Contains("History files for GER"));
    }

    [Fact]
    public void SecondHistoryFileForATagIsReported()
    {
        Write("common/country_tags/t.txt", "TST = \"countries/T.txt\"\n");
        Write("history/countries/TST - A.txt", "capital = 1\n");
        Write("history/countries/TST - B.txt", "capital = 2\n");

        var result = Import();

        Assert.Equal(1, Assert.Single(result.Project.Countries).CapitalStateId);
        Assert.Contains(result.Warnings, w => w.Contains("TST has more than one history file"));
    }

    [Fact]
    public void MissingCommonFilesAreReportedTogether()
    {
        Write("common/country_tags/t.txt", "TST = \"countries/Missing.txt\"\nTSU = \"countries/Gone.txt\"\n");

        var warning = Assert.Single(Import().Warnings, w => w.Contains("were not found for"));
        Assert.Contains("TST, TSU", warning);
    }

    [Fact]
    public void DynamicTagsAreSkipped()
    {
        Write("common/country_tags/zz_dynamic.txt", "dynamic_tags = yes\nD01 = \"countries/D01.txt\"\nD02 = \"countries/D02.txt\"\n");
        Write("common/country_tags/t.txt", "TST = \"countries/T.txt\"\n");

        Assert.Equal("TST", Assert.Single(Import().Project.Countries).Tag);
    }

    [Fact]
    public void ColorsFileOverridesTheCountryFile()
    {
        Write("common/country_tags/t.txt", "TST = \"countries/T.txt\"\n");
        Write("common/countries/T.txt", "color = rgb { 1 1 1 }\n");
        Write("common/countries/colors.txt", "TST = {\n\tcolor = rgb { 9 8 7 }\n\tcolor_ui = rgb { 0 0 0 }\n}\n");

        Assert.Equal(new Rgb(9, 8, 7), Assert.Single(Import().Project.Countries).MapColor);
    }

    [Fact]
    public void LocalisationFileNamesWithASpaceAreRead()
    {
        Write("common/country_tags/t.txt", "TST = \"countries/T.txt\"\n");
        Write("localisation/english/TST - Testland l_english.yml", "l_english:\n TST: \"Testland\"\n");

        Assert.Equal("Testland", Assert.Single(Import().Project.Countries).Name);
    }
}
