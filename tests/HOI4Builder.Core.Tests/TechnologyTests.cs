using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Projects;
using HOI4Builder.Core.Script;
using Xunit;

namespace HOI4Builder.Core.Tests;

public sealed class TechnologyTests : IDisposable
{
    private const string GameTechs = """
        technologies = {
        	@1936 = 2
        	# the first one
        	rifles = {
        		enable_equipments = { rifle_1 }
        		path = { leads_to_tech = rifles_2 research_cost_coeff = 1 }
        		start_year = 1918
        		research_cost = 1
        		folder = { name = infantry_folder position = { x = 0 y = 0 } }
        		categories = { infantry_weapons }
        	}
        	rifles_2 = {	# keep me
        		path = { leads_to_tech = rifles_3 research_cost_coeff = 0.5 ignore_for_layout = yes }
        		start_year = 1936
        		research_cost = 1.5
        		folder = { name = infantry_folder position = { x = 0 y = @1936 } }
        		army_org = 0.05
        		category_infantry = { soft_attack = 0.1 }
        	}
        }
        """;

    private const string Screen = """
        guiTypes = {
        	containerWindowType = {
        		name = "countrytechtreeview"
        		containerWindowType = {
        			name = "infantry_folder" # } not the end
        			gridboxtype = {
        				name = "rifles_tree"
        				position = { x = 140 y = 210 }
        				slotsize = { width = 70 height = 70 }
        				format = "LEFT"
        			}
        		}
        		containerWindowType = {
        			name = "industry_folder"
        			gridboxtype = { name = "tools_tree" position = { x = 0 y = 172 } size = { width = 520 height = 800 } slotsize = { width = 70 height = 70 } format = "UP" }
        		}
        	}
        }
        """;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "hoi4builder-tech-tests-" + Guid.NewGuid().ToString("N"));

    public TechnologyTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Game => Path.Combine(_root, "hoi4");
    private string ModFile(string relative) => Path.Combine(_root, "mod", "test_mod", relative);
    private string Read(string relative) => File.ReadAllText(ModFile(relative)).Replace("\r\n", "\n");

    private void Put(string relative, string text)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private ModProject Project()
    {
        Put("hoi4/common/country_tags/00_countries.txt", "GER = \"countries/Germany.txt\"\n");
        Put("hoi4/common/ideologies/00_ideologies.txt", "ideologies = {\n democratic = { types = { conservatism = { } } }\n}\n");
        Put("hoi4/common/ideas/a.txt", "ideas = { country = { game_idea = { } } }\n");
        Put("hoi4/documentation/modifiers_documentation.md", "## stability_factor\n* Number with 2 decimal places\n* **Categories**: country\n");
        Put("hoi4/common/technologies/infantry.txt", GameTechs);
        Put("hoi4/common/technology_tags/00.txt", "technology_categories = { infantry_weapons industry }\ntechnology_folders = {\n infantry_folder = { ledger = army }\n industry_folder = { ledger = civilian }\n land_doctrine_folder = { doctrine = yes }\n}\n");
        Put("hoi4/interface/countrytechtreeview.gui", Screen);
        Put("hoi4/interface/a.gfx", "spriteTypes = { spriteType = { name = \"GFX_rifles_medium\" texturefile = \"gfx/rifles.dds\" } }\n");
        Put("hoi4/common/units/equipment/a.txt", "equipments = { rifle_1 = { archetype = rifle } }\n");
        Put("hoi4/localisation/english/a_l_english.yml", "l_english:\n rifle_1:0 \"Old Rifle\"\n infantry_folder:0 \"Infantry\"\n");
        TestGame.WriteNames(Game);
        var project = ModProject.CreateNew("Test Mod", "test_mod", "1.20.*", Path.Combine(_root, "mod"));
        project.GameInstallFolder = Game;
        return project;
    }

    private static Technology Tech(string id, int x = 4, int y = 4, string folder = "infantry_folder", string script = "start_year = 1936 research_cost = 1")
    {
        var tech = Technology.Read(id, PdxParser.Parse(script));
        tech.Name = "The " + id;
        tech.Places.Add(new TechPlace(folder, x, y));
        return tech;
    }

    private static List<string> Problems(ModProject project) =>
        ProjectHealth.Evaluate(project).Issues.Where(i => i.Target.Area == HealthArea.Technology).Select(i => i.Message).ToList();

    private Technology ChangedGame(ModProject project, string id)
    {
        var commands = new List<IEditCommand>();
        var tech = ProjectTechnologies.ForChange(project, id, commands)!;
        commands.ForEach(c => c.Do());
        return tech;
    }

    // ---------------- Model ----------------

    [Fact]
    public void Script_SplitsIntoPartsAndBack()
    {
        const string script = "enable_equipments = { a b } enable_subunits = { u } enable_building = { building = bunker level = 3 } " +
            "path = { leads_to_tech = x research_cost_coeff = 0.5 } path = { leads_to_tech = y ignore_for_layout = yes } XOR = { z } dependencies = { d = 1 } " +
            "folder = { name = f position = { x = -1 y = 2 } } folder = { name = odd position = { x = @a y = 2 } } " +
            "research_cost = 2 army_org = 0.1 category_x = { soft_attack = 1 } categories = { c }";
        var tech = Technology.Read("t", PdxParser.Parse(script));

        Assert.Equal(new[] { "a", "b" }, tech.Equipment);
        Assert.Equal(new[] { "u" }, tech.Units);
        Assert.Equal(new TechEntry("bunker", "3"), Assert.Single(tech.Buildings));
        Assert.Equal(new TechEntry("x", "0.5"), Assert.Single(tech.Paths));
        Assert.Equal(new[] { "z" }, tech.Exclusives);
        Assert.Equal(new[] { "d" }, tech.Requires);
        Assert.Equal(new[] { "c" }, tech.Categories);
        Assert.Equal(new TechPlace("f", -1, 2), Assert.Single(tech.Places));
        Assert.Equal(new[] { "path", "folder", "research_cost", "army_org", "category_x" }, tech.Body.Entries.Select(e => e.Key));

        var again = Technology.Read("t", tech.Build());
        Assert.Equal(PdxWriter.Write(tech.Build()), PdxWriter.Write(again.Build()));
    }

    [Fact]
    public void ProjectFile_KeepsTechnologies_AndOlderFilesHaveNone()
    {
        var project = Project();
        var tech = Tech("my_tech", script: "start_year = 1940 research_cost = 2 army_org = 0.1 on_research_complete = { add_stability = 0.1 }");
        tech.Description = "About it";
        tech.Paths.Add(new TechEntry("rifles_2", "1"));
        tech.ScriptDrafts["allow"] = "broken = {";
        project.Technologies.Add(tech);
        ChangedGame(project, "rifles").Paths.Add(new TechEntry("my_tech", "1"));

        var loaded = ProjectFile.Deserialize(ProjectFile.Serialize(project)).Technologies;
        Assert.Equal(2, loaded.Count);
        Assert.Equal(("my_tech", "The my_tech", "About it", false), (loaded[0].Id, loaded[0].Name, loaded[0].Description, loaded[0].IsGame));
        Assert.Equal("broken = {", loaded[0].ScriptDrafts["allow"]);
        Assert.Equal(PdxWriter.Write(tech.Build()), PdxWriter.Write(loaded[0].Build()));
        Assert.Equal(tech.Places, loaded[0].Places);
        Assert.True(loaded[1].IsGame);
        Assert.Equal(new[] { "rifles_2", "my_tech" }, loaded[1].Paths.Select(p => p.Id));

        var bare = ProjectFile.Serialize(Project());
        Assert.Contains("\"Technologies\": null", bare);
        Assert.Empty(ProjectFile.Deserialize(bare).Technologies);
    }

    // ---------------- Game ----------------

    [Fact]
    public void Game_IsReadWithItsNumbersNamesAndTrees()
    {
        var game = GameTechnologies.For(Project());
        Assert.Equal(new[] { "rifles", "rifles_2" }, game.All.Keys);
        Assert.Equal(new TechPlace("infantry_folder", 0, 2), Assert.Single(game.All["rifles_2"].Places));
        Assert.Equal("common/technologies/infantry.txt", game.FileOf("rifles"));
        Assert.Equal("Old Rifle", game.NameOf(game.All["rifles"]));
        Assert.Equal("rifles_2", game.NameOf(game.All["rifles_2"]));
        Assert.Equal(new[] { ("infantry_folder", "Infantry"), ("industry_folder", "industry_folder") }, game.Tabs);

        var tree = game.Trees.Single(t => t.Root == "rifles");
        Assert.True(tree.Sideways);
        Assert.Equal((280.0, 420.0), tree.At(new TechPlace("infantry_folder", 3, 2)));
        Assert.Equal((3, 2), tree.PlaceAt(283, 415));
        Assert.Equal(260, game.Trees.Single(t => t.Root == "tools").X);
    }

    [Fact]
    public void Layout_FollowsPaths_AndFindsNewTrees()
    {
        var project = Project();
        project.Technologies.AddRange(new[] { Tech("root", 5, 0), Tech("child", 5, 2), Tech("after_game", 1, 2) });
        project.Technologies[0].Paths.Add(new TechEntry("child"));
        ChangedGame(project, "rifles").Paths.Add(new TechEntry("after_game"));

        var layout = TechLayout.For(project, "infantry_folder");
        Assert.Equal("root", Assert.Single(layout.NewRoots).Id);
        Assert.Equal("root", layout.Find("child")!.Tree!.Root);
        Assert.Equal("rifles", layout.Find("after_game")!.Tree!.Root);
        Assert.True(layout.Find("rifles")!.IsProject);
        // the path that only says ignore_for_layout is not followed
        Assert.Null(layout.Find("rifles_2") is { Tree.Root: not "rifles" } ? "x" : null);
    }

    [Fact]
    public void Layout_OfALoopEnds()
    {
        var project = Project();
        project.Technologies.AddRange(new[] { Tech("a", 5, 0), Tech("b", 5, 2) });
        project.Technologies[0].Paths.Add(new TechEntry("b"));
        project.Technologies[1].Paths.Add(new TechEntry("a"));
        Assert.Single(TechLayout.For(project, "infantry_folder").NewRoots);
        Assert.Single(Problems(project), m => m.Contains("circle"));
    }

    // ---------------- Export ----------------

    [Fact]
    public void Export_WithoutTechnologies_WritesNoneOfItsFiles()
    {
        var project = Project();
        ModExporter.Export(project);
        Assert.False(Directory.Exists(ModFile("common/technologies")));
        Assert.False(Directory.Exists(ModFile("interface")));
    }

    [Fact]
    public void Export_WritesOwnTechnologies_TextsIconsAndTree()
    {
        var project = Project();
        var tech = Tech("my_tech", 3, 0, script: "icon = GFX_rifles_medium start_year = 1936 research_cost = 1");
        tech.Description = "About it";
        var picture = Tech("other", 5, 0);
        Put("pic.png", "x");
        picture.Image = Path.Combine(_root, "pic.png");
        tech.Paths.Add(new TechEntry("other"));
        project.Technologies.AddRange(new[] { tech, picture });

        var result = ModExporter.Export(project);
        Assert.Empty(result.Warnings);

        var file = Read("common/technologies/test_mod_technologies.txt");
        Assert.StartsWith(CountryExporter.GeneratedMarker, file);
        var block = PdxParser.Parse(file).GetBlock("technologies")!.GetBlock("my_tech")!;
        Assert.Null(block.Find("icon"));
        Assert.Equal("other", block.GetBlock("path")!.GetString("leads_to_tech"));
        Assert.Contains(" my_tech:0 \"The my_tech\"", Read("localisation/english/test_mod_technologies_l_english.yml"));
        Assert.Contains("About it", Read("localisation/english/test_mod_technologies_l_english.yml"));
        var gfx = Read("interface/test_mod_technologies.gfx");
        Assert.Contains("\"GFX_my_tech_medium\"", gfx);
        Assert.Contains("\"gfx/rifles.dds\"", gfx);
        Assert.Contains("\"gfx/interface/technologies/test_mod/other.png\"", gfx);
        Assert.True(File.Exists(ModFile("gfx/interface/technologies/test_mod/other.png")));

        var gui = Read("interface/countrytechtreeview.gui");
        Assert.StartsWith(CountryExporter.GeneratedMarker, gui);
        var grids = TechnologyText.Grids(gui, TechnologyText.Folders(gui).Single(f => f.Folder == "infantry_folder").Block);
        Assert.Equal(new[] { "rifles_tree", "my_tech_tree" }, grids.Select(g => TechnologyText.NameOf(gui, g)));
        Assert.Contains("position = { x = 140 y = 210 }", gui[grids[1].Start..grids[1].Close]);

        // with them gone, the files go too
        project.Technologies.Clear();
        result = ModExporter.Export(project);
        Assert.False(File.Exists(ModFile("common/technologies/test_mod_technologies.txt")));
        Assert.False(File.Exists(ModFile("interface/countrytechtreeview.gui")));
        Assert.True(File.Exists(Path.Combine(_root, "mod", "test_mod_backup", "interface", "countrytechtreeview.gui")));
        Assert.Contains(result.Warnings, w => w.Contains("no technologies need it"));
    }

    [Fact]
    public void Export_ChangedGameTechnology_ReplacesOnlyItInTheGamesFile()
    {
        var project = Project();
        project.Technologies.Add(Tech("my_tech"));
        ChangedGame(project, "rifles").Paths.Add(new TechEntry("my_tech", "1"));
        Assert.Empty(ModExporter.Export(project).Warnings);

        var file = Read("common/technologies/infantry.txt");
        Assert.StartsWith(CountryExporter.GeneratedMarker, file);
        Assert.Contains("# the first one", file);
        Assert.Contains("y = @1936", file);
        Assert.Contains("# keep me", file);
        var techs = PdxParser.Parse(file).GetBlock("technologies")!;
        Assert.Equal(new[] { "@1936", "rifles", "rifles_2" }, techs.Entries.Select(e => e.Key));
        Assert.Equal(2, techs.GetBlock("rifles")!.FindAll("path").Count());
        // reached from the game's, so the screen needs no change
        Assert.False(File.Exists(ModFile("interface/countrytechtreeview.gui")));
    }

    [Fact]
    public void Export_KeepsHandMadeFiles_AndSaysSo()
    {
        var project = Project();
        project.Technologies.Add(Tech("my_tech"));
        ChangedGame(project, "rifles");
        Put("mod/test_mod/common/technologies/infantry.txt", "technologies = { my_tech = { } }\n");
        Put("mod/test_mod/interface/countrytechtreeview.gui", Screen);

        var warnings = ModExporter.Export(project).Warnings;
        Assert.Equal("technologies = { my_tech = { } }\n", Read("common/technologies/infantry.txt"));
        Assert.Equal(Screen.Replace("\r\n", "\n"), Read("interface/countrytechtreeview.gui"));
        Assert.Contains(warnings, w => w.Contains("changes to the game's technologies"));
        Assert.Contains(warnings, w => w.Contains("also has my_tech"));
        Assert.Contains(warnings, w => w.Contains("my_tech_tree"));
    }

    [Fact]
    public void Export_LeavesOutBadIds()
    {
        var project = Project();
        project.Technologies.AddRange(new[] { Tech("bad id"), Tech("rifles"), Tech("twice", 6), Tech("twice", 8) });
        var warnings = ModExporter.Export(project).Warnings;
        Assert.Equal(3, warnings.Count(w => w.Contains("not exported") || w.Contains("only the first")));
        Assert.Equal(new[] { "twice" }, PdxParser.Parse(Read("common/technologies/test_mod_technologies.txt")).GetBlock("technologies")!.Entries.Select(e => e.Key));
    }

    // ---------------- Import ----------------

    [Fact]
    public void Import_ReadsOwnAndChangedTechnologies_AndExportsThemAgain()
    {
        var project = Project();
        Put("source/descriptor.mod", "name=\"Source\"\n");
        Put("source/common/technologies/infantry.txt", GameTechs.Replace("army_org = 0.05", "army_org = 0.2").Replace("@1936 = 2", "@1936 = 2\n\tmod_tech = { path = { leads_to_tech = rifles } start_year = 1930 strange = { a = b } }"));
        Put("source/interface/x.gfx", "spriteTypes = { spriteType = { name = \"GFX_mod_tech_medium\" texturefile = \"gfx//t.dds\" } }");
        Put("source/gfx/t.dds", "x");
        Put("source/localisation/english/x_l_english.yml", "l_english:\n mod_tech:0 \"Mod Tech\"\n mod_tech_desc:0 \"Text\"\n");

        var imported = ModImporter.ImportFolder(Path.Combine(_root, "source"), Game).Project;
        Assert.Equal(new[] { ("mod_tech", false), ("rifles_2", true) }, imported.Technologies.Select(t => (t.Id, t.IsGame)));
        var tech = imported.Technologies[0];
        Assert.Equal(("Mod Tech", "Text"), (tech.Name, tech.Description));
        Assert.EndsWith("t.dds", tech.Image);
        Assert.NotNull(tech.Body.Find("strange"));
        Assert.DoesNotContain("mod_tech", imported.CustomTexts.Keys);

        imported.GameInstallFolder = Game;
        imported.ExportFolder = Path.Combine(_root, "mod");
        imported.ModId = "test_mod";
        ModExporter.Export(imported);
        var game = PdxParser.Parse(Read("common/technologies/infantry.txt")).GetBlock("technologies")!;
        Assert.Null(game.Find("mod_tech"));
        Assert.Equal("0.2", game.GetBlock("rifles_2")!.GetString("army_org"));
        Assert.NotNull(PdxParser.Parse(Read("common/technologies/test_mod_technologies.txt")).GetBlock("technologies")!.Find("mod_tech"));
    }

    [Fact]
    public void Import_WithoutAnInstall_LeavesTheGamesFiles()
    {
        Project();
        Put("source/common/technologies/infantry.txt", GameTechs);
        Put("source/common/technologies/mine.txt", "technologies = { mod_tech = { } }");
        var result = ModImporter.ImportFolder(Path.Combine(_root, "source"));
        Assert.Equal("mod_tech", Assert.Single(result.Project.Technologies).Id);
        Assert.Contains(result.Warnings, w => w.Contains("infantry.txt replaces"));
    }

    // ---------------- Checks and links ----------------

    [Fact]
    public void Health_OfGoodTechnologies_IsClean()
    {
        var project = Project();
        var tech = Tech("my_tech", 3, 3, script: "start_year = 1936 research_cost = 1 stability_factor = 0.1");
        tech.Categories.Add("industry");
        tech.Equipment.Add("rifle_1");
        tech.Paths.Add(new TechEntry("rifles"));
        project.Technologies.Add(tech);
        ChangedGame(project, "rifles_2");
        Assert.Empty(Problems(project));
    }

    [Fact]
    public void Health_ReportsProblems()
    {
        var project = Project();
        var tech = Tech("a", 0, 0, script: "stabilty_factor = 0.1 icon = GFX_nope start_year = soon");
        tech.Name = "";
        tech.Paths.Add(new TechEntry("ghost"));
        tech.Requires.Add("ghost2");
        tech.Exclusives.Add("b");
        tech.Equipment.Clear();
        tech.Categories.Add("ghost_category");
        var b = Tech("b", 1, 1, "lost_folder");
        b.Equipment.Add("ghost_equipment");
        var c = Tech("c");
        c.Places.Clear();
        c.Paths.Add(new TechEntry("c"));
        project.Technologies.AddRange(new[] { tech, b, c });

        var problems = Problems(project);
        foreach (var part in new[] { "leads to ghost", "requires ghost2", "b doesn't exclude a", "ghost_category", "a has no name", "stabilty_factor", "GFX_nope",
                     "start_year of a", "a has no research cost", "drawn over rifles", "'lost_folder'", "ghost_equipment", "c is in no folder", "c leads to, requires or excludes itself" })
            Assert.Contains(problems, p => p.Contains(part));
        Assert.All(ProjectHealth.Evaluate(project).Issues.Where(i => i.Target.Area == HealthArea.Technology), i => Assert.NotNull(i.Target.TechnologyId));
    }

    [Fact]
    public void Health_ChecksStartingTechnologies_AndScript()
    {
        var project = Project();
        var country = new Country("ZZZ", "Z");
        country.StartingTechnologies.AddRange(new[] { "rifles", "my_tech", "ghost" });
        project.Countries.Add(country);
        project.Technologies.Add(Tech("my_tech", script: "start_year = 1936 research_cost = 1 allow = { has_tech = ghost2 has_tech = my_tech has_tech = rifles }"));
        var issues = ProjectHealth.Evaluate(project).Issues.Select(i => i.Message).ToList();
        Assert.Single(issues, m => m.Contains("starts with the technology"));
        Assert.Single(issues, m => m.Contains("the technology ghost2"));
    }

    [Fact]
    public void Rename_IsFollowedEverywhere()
    {
        var project = Project();
        var a = Tech("a", script: "allow = { has_tech = b }");
        a.Paths.Add(new TechEntry("b", "2"));
        a.Requires.Add("b");
        project.Technologies.AddRange(new[] { a, Tech("b") });
        var country = new Country("ZZZ", "Z");
        country.StartingTechnologies.Add("b");
        project.Countries.Add(country);

        foreach (var command in ScriptReferences.RenameCommands(project, ScriptFieldKind.Technology, "b", "c"))
            project.History.Execute(command);
        Assert.Equal(new TechEntry("c", "2"), a.Paths[0]);
        Assert.Equal("c", a.Requires[0]);
        Assert.Equal("c", country.StartingTechnologies[0]);
        Assert.Equal("c", ItemScript.GetBlock(a, "allow")!.GetString("has_tech"));
    }

    [Fact]
    public void Unlocking_IncludesTheProjects()
    {
        var project = Project();
        Assert.Equal(new[] { "rifles" }, ProjectTechnologies.Unlocking(project, "rifle_1"));
        var tech = Tech("my_tech");
        tech.Equipment.Add("rifle_1");
        project.Technologies.Add(tech);
        ChangedGame(project, "rifles").Equipment.Clear();
        Assert.Equal(new[] { "my_tech" }, ProjectTechnologies.Unlocking(project, "rifle_1"));
    }
}
