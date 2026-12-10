using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Projects;
using HOI4Builder.Core.Script;
using Xunit;

namespace HOI4Builder.Core.Tests;

public sealed class ScenarioTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "hoi4builder-scenario-tests-" + Guid.NewGuid().ToString("N"));

    public ScenarioTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Game => Path.Combine(_root, "hoi4");
    private string ModFile(string relative) => Path.Combine(_root, "mod", "test_mod", relative);
    private string Read(string relative) => File.ReadAllText(ModFile(relative)).Replace("\r\n", "\n");

    private void Put(string folder, string relative, string text)
    {
        var path = Path.Combine(_root, folder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private ModProject Project()
    {
        Put("hoi4", "common/country_tags/00_countries.txt", "GER = \"countries/Germany.txt\"\n");
        Put("hoi4", "common/ideologies/00_ideologies.txt", "ideologies = {\n democratic = { types = { conservatism = { } } }\n}\n");
        Put("hoi4", "common/ideas/a.txt", "ideas = { country = { game_idea = { } } }\n");
        Put("hoi4", "common/national_focus/a.txt", "focus_tree = { id = t focus = { id = game_focus } }\n");
        Put("hoi4", "common/defines/00_defines.lua",
            "NDefines = { NGame = {\n\tSTART_DATE = \"1936.1.1.12\",\n\tEND_DATE = \"1949.1.1.1\",\n\tTENSION_TIME_SCALE_START_DATE = \"1900.1.1.12\",\n} }\n");
        Put("hoi4", "common/bookmarks/the_gathering_storm.txt", """
            bookmarks = {
                bookmark = {
                    name = "GATHERING_STORM_NAME"
                    desc = "GATHERING_STORM_DESC"
                    date = 1936.1.1.12
                    picture = "GFX_select_date_1936"
                    default_country = "GER"
                    default = yes
                    filters = { new_content continent }
                    "GER" = { history = "GER_GATHERING_STORM_DESC" ideology = fascism version = base_game ideas = { game_idea } focuses = { game_focus } }
                    "GER" = { minor = yes history = NOT_IN_THE_FILES required_dlc = { "Some DLC" } }
                    "---" = { history = "OTHER_GATHERING_STORM_DESC" }
                    effect = { randomize_weather = 22345 }
                }
            }
            """);
        Put("hoi4", "interface/a.gfx", "spriteTypes = { spriteType = { name = \"GFX_select_date_1936\" texturefile = \"gfx/a.dds\" } }\n");
        Put("hoi4", "localisation/english/a_l_english.yml",
            "l_english:\n GATHERING_STORM_NAME: \"Gathering Storm\"\n GATHERING_STORM_DESC: \"Dark times\"\n GER_GATHERING_STORM_DESC: \"Germany\"\n OTHER_GATHERING_STORM_DESC: \"The rest\"\n");
        TestGame.WriteNames(Game);

        var project = ModProject.CreateNew("Test Mod", "test_mod", "1.20.*", Path.Combine(_root, "mod"));
        project.GameInstallFolder = Game;
        project.Countries.Add(new Country("TST", "Testland") { RulingIdeology = "democratic", CapitalStateId = 64 });
        return project;
    }

    private static Scenario Add(ModProject project, string id = "winter", string date = "1936.1.1.12")
    {
        var s = new Scenario { Id = id, Name = "Winter", Description = "Cold", Date = date };
        s.Countries.Add(new FeaturedCountry { Tag = "TST", Ideology = "democratic", History = "Testland is cold" });
        project.Scenarios.Add(s);
        return s;
    }

    private static List<string> Messages(ModProject project) => ProjectHealth.Evaluate(project).Issues
        .Where(i => i.Target.Area == HealthArea.Scenario).Select(i => i.Message).ToList();

    // ---------------- Model ----------------

    [Theory]
    [InlineData("1936.1.1.12", true)]
    [InlineData("1936.1.1", true)]
    [InlineData("936.12.31.24", true)]
    [InlineData("1936.2.29", false)]
    [InlineData("1936.13.1", false)]
    [InlineData("1936.1.1.25", false)]
    [InlineData("0.1.1", false)]
    [InlineData("1936-1-1", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void KnowsDates(string? date, bool good) => Assert.Equal(good, ScenarioDates.Problem(date) is null);

    [Fact]
    public void DatesSort()
    {
        var sorted = new[] { "936.1.1", "1936.1.1.1", "1936.1.1.12", "1936.1.2", "1936.2.1", "1937.1.1" };
        Assert.Equal(sorted, sorted.Reverse().OrderBy(d => ScenarioDates.Order(d)));
    }

    [Fact]
    public void IsSavedAndLoaded()
    {
        var project = Project();
        var s = Add(project);
        s.Picture = "GFX_select_date_1936";
        s.IsDefault = true;
        s.ExtraScript = "filters = { label }";
        s.Countries[0].IsMinor = true;
        s.Countries[0].Ideas.Add("game_idea");
        s.Countries[0].Focuses.Add("game_focus");
        project.HideGameScenarios = true;

        var json = ProjectFile.Serialize(project);
        var loaded = ProjectFile.Deserialize(json);

        Assert.True(loaded.HideGameScenarios);
        var l = Assert.Single(loaded.Scenarios);
        Assert.Equal(("winter", "Winter", "Cold", "1936.1.1.12", "GFX_select_date_1936", true, "filters = { label }"),
            (l.Id, l.Name, l.Description, l.Date, l.Picture, l.IsDefault, l.ExtraScript));
        var c = Assert.Single(l.Countries);
        Assert.Equal(("TST", true, "democratic", "Testland is cold"), (c.Tag, c.IsMinor, c.Ideology, c.History));
        Assert.Equal(new[] { "game_idea" }, c.Ideas);
        Assert.Equal(new[] { "game_focus" }, c.Focuses);
        Assert.DoesNotContain("NameKey", json);
        Assert.Equal(json, ProjectFile.Serialize(loaded));
    }

    [Fact]
    public void AnOlderProjectFileOpens()
    {
        var json = string.Join("\n", ProjectFile.Serialize(Project()).Split('\n').Where(l => !l.Contains("Scenario")));
        var loaded = ProjectFile.Deserialize(json);
        Assert.Empty(loaded.Scenarios);
        Assert.False(loaded.HideGameScenarios);
    }

    [Fact]
    public void ACopySharesNothing()
    {
        var s = Add(Project());
        s.IsDefault = true;
        var copy = s.Copy("other");
        copy.Countries[0].Ideas.Add("x");
        Assert.Empty(s.Countries[0].Ideas);
        Assert.False(copy.IsDefault);
    }

    [Fact]
    public void ANewIdAvoidsTheGames()
    {
        var project = Project();
        Add(project);
        Assert.Equal("winter_2", project.MakeUniqueScenarioId("winter"));
        Assert.Equal("GATHERING_STORM_2", project.MakeUniqueScenarioId("GATHERING_STORM"));
    }

    [Fact]
    public void FollowsTheRenameOfSpiritsAndFocuses()
    {
        var project = Project();
        var c = Add(project).Countries[0];
        c.Ideas.AddRange(new[] { "a", "old" });
        c.Focuses.Add("old");

        project.History.Execute(new CompositeCommand("Rename", ScriptReferences.RenameCommands(project, ScriptFieldKind.Spirit, "old", "new")));
        Assert.Equal(new[] { "a", "new" }, c.Ideas);
        Assert.Equal(new[] { "old" }, c.Focuses);

        project.History.Execute(new CompositeCommand("Rename", ScriptReferences.RenameCommands(project, ScriptFieldKind.Focus, "old", "newer")));
        Assert.Equal(new[] { "newer" }, c.Focuses);
        project.History.Undo();
        project.History.Undo();
        Assert.Equal(new[] { "a", "old" }, c.Ideas);
    }

    [Fact]
    public void TranslationsFollowARename()
    {
        var project = Project();
        var s = Add(project);
        project.TranslationsTo("german")["TST_winter_DESC"] = "Kalt";
        project.History.Execute(new PropertyChangeCommand<string>("Rename", () => s.Id, x => s.Id = x, "frost"));
        Assert.Equal("Kalt", project.TranslationsTo("german")["TST_frost_DESC"]);
        project.History.Undo();
        Assert.Equal("Kalt", project.TranslationsTo("german")["TST_winter_DESC"]);
    }

    // ---------------- Export ----------------

    [Fact]
    public void WritesNothingWithoutScenarios()
    {
        var project = Project();
        project.HideGameScenarios = true;
        var result = ModExporter.Export(project);

        Assert.False(Directory.Exists(ModFile("common/bookmarks")));
        Assert.DoesNotContain(result.Written, f => f.Contains("scenario"));
        Assert.DoesNotContain("replace_path", Read("descriptor.mod"));
        Assert.Contains(result.Warnings, w => w.Contains("not hidden"));
    }

    [Fact]
    public void WritesTheBookmark()
    {
        var project = Project();
        var s = Add(project);
        s.IsDefault = true;
        s.Countries[0].Ideas.Add("game_idea");
        s.Countries[0].Focuses.Add("game_focus");
        s.Countries[0].ExtraScript = "version = base_game";
        s.Countries.Add(new FeaturedCountry { Tag = "GER", IsMinor = true });
        s.Countries.Add(new FeaturedCountry { Tag = FeaturedCountry.OtherTag, History = "The rest" });
        s.ExtraScript = "filters = { label }\neffect = { randomize_weather = 5 set_global_flag = x }";
        ModExporter.Export(project);

        Assert.Equal("""
            # Generated by IronBuilder - edits here are replaced on the next export.
            bookmarks = {
            	bookmark = {
            		name = "winter_NAME"
            		desc = "winter_DESC"
            		date = 1936.1.1.12
            		picture = "GFX_select_date_1936"
            		default_country = "TST"
            		default = yes
            		filters = { label }
            		"TST" = {
            			history = "TST_winter_DESC"
            			ideology = democratic
            			version = base_game
            			ideas = { game_idea }
            			focuses = { game_focus }
            		}
            		"GER" = {
            			minor = yes
            			history = "GER_winter_DESC"
            		}
            		"---" = {
            			history = "OTHER_winter_DESC"
            		}
            		effect = {
            			randomize_weather = 5
            			set_global_flag = x
            		}
            	}
            }

            """.Replace("\r\n", "\n"), Read("common/bookmarks/test_mod_bookmarks.txt"));

        var text = Read("localisation/english/test_mod_scenarios_l_english.yml");
        Assert.Contains(" winter_NAME:0 \"Winter\"\n", text);
        Assert.Contains(" TST_winter_DESC:0 \"Testland is cold\"\n", text);
        Assert.Contains(" OTHER_winter_DESC:0 \"The rest\"\n", text);
        Assert.DoesNotContain("replace_path", Read("descriptor.mod"));
        Assert.Equal((byte)'#', File.ReadAllBytes(ModFile("common/bookmarks/test_mod_bookmarks.txt"))[0]);
    }

    [Fact]
    public void WeatherIsAlwaysRandomized()
    {
        var project = Project();
        var s = Add(project);
        s.ExtraScript = "effect = { set_global_flag = x }";
        Assert.Contains("randomize_weather = 12345", ScenarioExporter.Preview(project, s));
        Assert.Contains("set_global_flag = x", ScenarioExporter.Preview(project, s));
    }

    [Fact]
    public void HidesTheGamesScenarios()
    {
        var project = Project();
        Add(project, "a");
        Add(project, "b");
        project.HideGameScenarios = true;
        ModExporter.Export(project);

        Assert.Contains("replace_path=\"common/bookmarks\"\n", Read("descriptor.mod"));
        Assert.Contains("replace_path=\"common/bookmarks\"\n", File.ReadAllText(Path.Combine(_root, "mod", "test_mod.mod")));
        // something has to be picked at first
        Assert.Single(Read("common/bookmarks/test_mod_bookmarks.txt").Split('\n'), l => l.Trim() == "default = yes");

        project.Scenarios.ForEach(s => s.Date = "");
        ModExporter.Export(project);
        Assert.DoesNotContain("replace_path", Read("descriptor.mod"));
    }

    [Fact]
    public void RetiresStaleFilesOutsideTheMod()
    {
        var project = Project();
        Add(project);
        ModExporter.Export(project);
        project.Scenarios.Clear();
        var result = ModExporter.Export(project);

        Assert.Empty(Directory.GetFiles(ModFile("common/bookmarks")));
        Assert.False(File.Exists(ModFile("localisation/english/test_mod_scenarios_l_english.yml")));
        Assert.True(File.Exists(Path.Combine(_root, "mod", "test_mod_backup", "common", "bookmarks", "test_mod_bookmarks.txt")));
        Assert.Contains(result.Warnings, w => w.Contains("no scenarios need it"));
    }

    [Fact]
    public void CopiesAPicture()
    {
        var project = Project();
        Put("pics", "cold.png", "png");
        var s = Add(project);
        s.Picture = Path.Combine(_root, "pics", "cold.png");
        ModExporter.Export(project);

        Assert.Equal("png", Read("gfx/interface/bookmarks/test_mod/winter.png"));
        var gfx = Read("interface/test_mod_bookmarks.gfx");
        Assert.Contains("name = \"GFX_select_date_winter\"", gfx);
        Assert.Contains("texturefile = \"gfx/interface/bookmarks/test_mod/winter.png\"", gfx);
        Assert.Contains("picture = \"GFX_select_date_winter\"", Read("common/bookmarks/test_mod_bookmarks.txt"));

        s.Picture = Path.Combine(_root, "pics", "gone.png");
        var result = ModExporter.Export(project);
        Assert.Contains("picture = \"GFX_select_date_1936\"", Read("common/bookmarks/test_mod_bookmarks.txt"));
        Assert.False(File.Exists(ModFile("interface/test_mod_bookmarks.gfx")));
        Assert.Contains(result.Warnings, w => w.Contains("was not found"));
    }

    [Fact]
    public void LeavesOutWhatTheGameCantUse()
    {
        var project = Project();
        Add(project, "good").Countries.Add(new FeaturedCountry { Tag = "XYZ" });
        Add(project, "good");
        Add(project, "undated", "soon");
        Add(project, "GATHERING_STORM");
        project.Scenarios[0].ExtraScript = "filters = {";
        var result = ModExporter.Export(project);

        var root = PdxParser.Parse(Read("common/bookmarks/test_mod_bookmarks.txt"));
        Assert.Single(root.GetBlock("bookmarks")!.Entries);
        Assert.DoesNotContain("XYZ", Read("common/bookmarks/test_mod_bookmarks.txt"));
        foreach (var part in new[] { "'XYZ'", "more than once", "'soon' is not a date", "already has a scenario GATHERING_STORM", "does not parse" })
            Assert.Contains(result.Warnings, w => w.Contains(part));
    }

    [Fact]
    public void TranslationsAreExported()
    {
        var project = Project();
        Add(project);
        project.Languages.Add("german");
        project.TranslationsTo("german")["winter_NAME"] = "Frost";
        ModExporter.Export(project);

        var text = Read("localisation/german/test_mod_scenarios_l_german.yml");
        Assert.Contains("winter_NAME:0 \"Frost\"", text);
        Assert.Contains("winter_DESC:0 \"Cold\"", text);
    }

    // ---------------- Import ----------------

    [Fact]
    public void CopiesAScenarioOfTheGames()
    {
        var project = Project();
        var game = Assert.Single(GameScenarios.All(project));
        Assert.Equal("GATHERING_STORM", game.Id);
        var s = ScenarioImporter.FromGame(project, game, "mine");

        Assert.Equal(("mine", "Gathering Storm", "Dark times", "1936.1.1.12", "GER", false),
            (s.Id, s.Name, s.Description, s.Date, s.DefaultCountry, s.IsDefault));
        Assert.Equal("filters = { new_content continent }", s.ExtraScript);
        Assert.Equal(new[] { "GER", "GER", "---" }, s.Countries.Select(c => c.Tag));
        Assert.Equal(("Germany", "fascism", "version = base_game"), (s.Countries[0].History, s.Countries[0].Ideology, s.Countries[0].ExtraScript));
        Assert.Equal(new[] { "game_idea" }, s.Countries[0].Ideas);
        Assert.Equal(new[] { "game_focus" }, s.Countries[0].Focuses);
        Assert.True(s.Countries[1].IsMinor);

        // a key with no text is kept, and used instead of the scenario's own
        Assert.Contains("history = NOT_IN_THE_FILES", s.Countries[1].ExtraScript);
        Assert.Equal("GER_mine_DESC_2", s.HistoryKey(s.Countries[1]));
        Assert.DoesNotContain("GER_mine_DESC_2", ScenarioExporter.Preview(project, s));
    }

    [Fact]
    public void ImportsAModsScenarios()
    {
        Put("their_mod", "descriptor.mod", "name=\"Theirs\"\nreplace_path=\"common/bookmarks\"\n");
        Put("their_mod", "common/bookmarks/x.txt",
            "bookmarks = { bookmark = { name = their_title desc = WAR_DESC date = 1950.1.1 picture = GFX_mine default = yes GER = { history = ger_text } } }\n");
        Put("their_mod", "interface/x.gfx", "spriteTypes = { spriteType = { name = \"GFX_mine\" texturefile = \"gfx/mine.dds\" } }\n");
        Put("their_mod", "gfx/mine.dds", "dds");
        Put("their_mod", "localisation/english/x_l_english.yml", "l_english:\n their_title:0 \"War\"\n WAR_DESC:0 \"Bad\"\n ger_text:0 \"Germany\"\n unrelated:0 \"x\"\n");
        Put("their_mod", "localisation/german/x_l_german.yml", "l_german:\n their_title:0 \"Krieg\"\n");

        var project = ModImporter.ImportFolder(Path.Combine(_root, "their_mod")).Project;
        var s = Assert.Single(project.Scenarios);
        Assert.Equal(("their_title", "War", "Bad", "1950.1.1", true), (s.Id, s.Name, s.Description, s.Date, s.IsDefault));
        Assert.Equal("Germany", s.Countries[0].History);
        Assert.Equal(Path.Combine(_root, "their_mod", "gfx", "mine.dds"), s.Picture);
        Assert.True(project.HideGameScenarios);
        Assert.Equal(new[] { "unrelated" }, project.CustomTexts.Keys);
        Assert.Equal("Krieg", project.TranslationsTo("german")["their_title_NAME"]);
    }

    [Fact]
    public void AnExportedModImportsTheSame()
    {
        var project = Project();
        Add(project).Countries[0].Ideas.Add("game_idea");
        ModExporter.Export(project);

        var again = ModImporter.ImportFolder(Path.Combine(_root, "mod", "test_mod")).Project;
        again.GameInstallFolder = Game;
        Assert.False(again.HideGameScenarios);
        Assert.Equal(ScenarioExporter.Preview(project, project.Scenarios[0]), ScenarioExporter.Preview(again, Assert.Single(again.Scenarios)));
        Assert.Null(ScenarioExporter.Problem(again, again.Scenarios[0]));
        Assert.Equal("Testland is cold", again.Scenarios[0].Countries[0].History);
        Assert.Empty(again.CustomTexts);
    }

    // ---------------- Health ----------------

    [Fact]
    public void AGoodScenarioHasNoIssues()
    {
        var project = Project();
        var s = Add(project);
        s.Picture = "GFX_select_date_1936";
        s.DefaultCountry = "GER";
        s.Countries[0].Ideas.Add("game_idea");
        s.Countries[0].Focuses.Add("game_focus");
        s.Countries.Add(new FeaturedCountry { Tag = FeaturedCountry.OtherTag, History = "Rest" });
        Assert.Empty(Messages(project));
    }

    [Fact]
    public void ReportsProblems()
    {
        var project = Project();
        var s = Add(project);
        s.Name = "";
        s.IsDefault = true;
        s.Picture = "GFX_nope";
        s.DefaultCountry = "QQQ";
        s.Countries[0].Ideology = "nopeism";
        s.Countries[0].Ideas.Add("no_idea");
        s.Countries[0].Focuses.Add("no_focus");
        s.Countries.Add(new FeaturedCountry { Tag = "XYZ" });
        var bare = Add(project, "bare", "1930.1.1");
        bare.IsDefault = true;
        bare.Countries.Clear();
        Add(project, "late", "1949.1.1.1");
        Add(project, "undated", "");
        Add(project, "undated", "");

        var messages = Messages(project);
        foreach (var part in new[]
                 {
                     "winter has no name", "'XYZ'", "ideology nopeism", "no_idea, the focus no_focus", "GFX_nope", "country QQQ", "XYZ in winter has no history",
                     "bare has no featured countries", "bare is marked as the default", "before the game's calendar", "late starts on 1949.1.1.1, after",
                     "undated is not exported: it has no date", "undated is used more than once",
                 })
            Assert.Contains(messages, m => m.Contains(part));
        Assert.All(ProjectHealth.Evaluate(project).Issues.Where(i => i.Target.Area == HealthArea.Scenario), i => Assert.NotNull(i.Target.ScenarioId));
    }

    [Fact]
    public void ReportsHidingWithoutAReplacement()
    {
        var project = Project();
        project.HideGameScenarios = true;
        Assert.Contains("none of its own", Assert.Single(Messages(project)));
    }
}
