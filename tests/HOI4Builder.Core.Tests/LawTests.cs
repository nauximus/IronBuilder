using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Projects;
using HOI4Builder.Core.Script;
using Xunit;

namespace HOI4Builder.Core.Tests;

public sealed class LawTests : IDisposable
{
    private const string Rows = "idea_categories = {\n\tcountry = {\n\t\ttype = national_spirit\n\t}\n\tgovernment = {\n\t\tslot = mobilization_laws\n\t\tslot = trade_laws\n\t\tslot = economy\n\t\tcharacter_slot = political_advisor\n\t\tcost = 150\n\t}\n\tother = {\n\t\tslot = concern\n\t}\n}\n";

    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "hoi4builder-law-tests-" + Guid.NewGuid().ToString("N"));

    public LawTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string ModFolder => Path.Combine(_root, "mod", "test_mod");
    private string ModFile(string relative) => Path.Combine(ModFolder, relative);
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
        Put("hoi4/common/ideas/a.txt", "ideas = { country = { game_idea = { } }\n economy = { law = yes use_list_view = yes war_economy = { cost = 150 default = yes } }\n mobilization_laws = { law = yes volunteer_only = { } } }\n");
        Put("hoi4/common/ideas/b.txt", "ideas = { economy = { law = yes SPR_law = { } } }\n");
        Put("hoi4/common/idea_tags/00_idea.txt", Rows);
        Put("hoi4/documentation/modifiers_documentation.md", "## stability_factor\n* Number with 2 decimal places\n* **Categories**: country\n");
        Put("hoi4/interface/a.gfx", "spriteTypes = { spriteType = { name = \"GFX_idea_known\" texturefile = \"gfx/a.dds\" } }\n");
        TestGame.WriteNames(Path.Combine(_root, "hoi4"));
        var project = ModProject.CreateNew("Test Mod", "test_mod", "1.20.*", Path.Combine(_root, "mod"));
        project.GameInstallFolder = Path.Combine(_root, "hoi4");
        return project;
    }

    private static Law Law(string id, string script = "") => new() { Id = id, Name = "The " + id, Body = PdxParser.Parse(script) };

    private static LawCategory Press(ModProject project)
    {
        var group = new LawCategory { Id = "press_laws", Name = "Press" };
        group.Body.Add("use_list_view", "yes");
        group.Laws.Add(Law("free_press", "default = yes cost = 150 modifier = { stability_factor = 0.1 }"));
        group.Laws.Add(Law("censored_press", "cost = 100 removal_cost = -1 available = { has_war = yes }"));
        project.LawCategories.Add(group);
        return group;
    }

    private static LawCategory Economy(ModProject project)
    {
        var group = new LawCategory { Id = "economy", IsGame = true };
        group.Laws.Add(Law("planned_economy", "cost = 50"));
        project.LawCategories.Add(group);
        return group;
    }

    private static List<string> Issues(ModProject project) => ProjectHealth.Evaluate(project).Issues
        .Where(i => i.Target.Area == HealthArea.Law).Select(i => i.Message).ToList();

    [Fact]
    public void The_game_s_law_groups_are_read()
    {
        var install = Project().GameInstallFolder;
        Assert.Equal(new[] { "war_economy", "SPR_law" }, GameSpirits.LawCategories(install)["economy"].Select(l => l.Id));
        Assert.False(GameSpirits.LawCategories(install).ContainsKey("country"));
        Assert.True(GameSpirits.IsIdeaCategory(install, "government"));
        Assert.True(GameSpirits.IsIdeaCategory(install, "concern"));
        Assert.False(GameSpirits.IsIdeaCategory(install, "press_laws"));
    }

    [Fact]
    public void Export_writes_groups_row_and_texts()
    {
        var project = Project();
        Press(project);
        Economy(project);
        var result = ModExporter.Export(project);
        Assert.Empty(result.Warnings);

        var root = PdxParser.Parse(Read("common/ideas/test_mod_laws.txt")).GetBlock("ideas")!;
        var press = root.GetBlock("press_laws")!;
        Assert.Equal("yes", press.GetString("law"));
        Assert.Equal("yes", press.GetString("use_list_view"));
        Assert.Equal("0.1", press.GetBlock("free_press")!.GetBlock("modifier")!.GetString("stability_factor"));
        Assert.Equal(new[] { "law", "planned_economy" }, root.GetBlock("economy")!.Entries.Select(e => e.Key));
        Assert.StartsWith(CountryExporter.GeneratedMarker, Read("common/ideas/test_mod_laws.txt"));

        var row = PdxParser.Parse(Read("common/idea_tags/test_mod_laws.txt")).GetBlock("idea_categories")!.GetBlock("test_mod_laws")!;
        Assert.Equal(new[] { "press_laws" }, row.FindAll("slot").Select(e => e.Value.ToString()));
        Assert.False(File.Exists(ModFile("common/idea_tags/00_idea.txt")));

        var texts = Read("localisation/english/test_mod_laws_l_english.yml");
        Assert.Contains(" test_mod_laws:0 \"Laws\"", texts);
        Assert.Contains(" press_laws:0 \"Press\"", texts);
        Assert.Contains(" EFFECT_CHANGE_LAW_press_laws:0 \"Change Press to '$NAME|Y$' which grants ($DESC$).\"", texts);
        Assert.Contains(" free_press:0 \"The free_press\"", texts);
        Assert.Contains(" planned_economy:0 ", texts);
        Assert.DoesNotContain(" economy:0 ", texts);
    }

    [Fact]
    public void A_project_without_laws_exports_none_of_it()
    {
        var project = Project();
        project.LawsInGovernmentRow = true;
        Economy(project).Laws.Clear();
        project.LawCategories.Add(new LawCategory { Id = "empty_group", Name = "Empty" });
        ModExporter.Export(project);
        Assert.DoesNotContain(Directory.EnumerateFiles(ModFolder, "*", SearchOption.AllDirectories), f => f.Contains("laws") || f.Contains("idea"));
    }

    [Fact]
    public void Laws_only_in_the_game_s_groups_need_no_row()
    {
        var project = Project();
        Economy(project);
        ModExporter.Export(project);
        Assert.False(Directory.Exists(ModFile("common/idea_tags")));
        Assert.DoesNotContain("test_mod_laws:", Read("localisation/english/test_mod_laws_l_english.yml"));
    }

    [Fact]
    public void The_government_row_is_the_game_s_file_with_the_slots_added()
    {
        var project = Project();
        Press(project);
        project.LawsInGovernmentRow = true;
        ModExporter.Export(project);

        Assert.Equal(CountryExporter.GeneratedMarker + "\n" + Rows.Replace("\t\tslot = economy\n", "\t\tslot = economy\n\t\tslot = press_laws\n"),
            Read(LawExporter.GameRowsPath));
        Assert.False(File.Exists(ModFile("common/idea_tags/test_mod_laws.txt")));

        // the same again, and taken away when no longer wanted
        ModExporter.Export(project);
        Assert.Equal(2, Read(LawExporter.GameRowsPath).Split("press_laws").Length);
        project.LawCategories.Clear();
        ModExporter.Export(project);
        Assert.False(File.Exists(ModFile(LawExporter.GameRowsPath)));
        Assert.False(File.Exists(ModFile("common/ideas/test_mod_laws.txt")));
        Assert.False(File.Exists(ModFile("localisation/english/test_mod_laws_l_english.yml")));
    }

    [Fact]
    public void A_government_row_without_an_economy_slot_gets_them_after_the_last_one()
    {
        var project = Project();
        Put("hoi4/common/idea_tags/00_idea.txt", "idea_categories = {\n\tgovernment = {\n\t\tslot = one\n\t\tslot = two\n\t\tcost = 1\n\t}\n}\n");
        Press(project);
        project.LawsInGovernmentRow = true;
        ModExporter.Export(project);
        Assert.Contains("slot = two\n\t\tslot = press_laws\n\t\tcost", Read(LawExporter.GameRowsPath));
    }

    [Fact]
    public void The_mod_s_own_rows_file_is_never_replaced()
    {
        var project = Project();
        Press(project);
        project.LawsInGovernmentRow = true;
        Put("mod/test_mod/" + LawExporter.GameRowsPath, "idea_categories = { }\n");

        Assert.Contains(ModExporter.Export(project).Warnings, w => w.Contains("kept as it is"));
        Assert.Equal("idea_categories = { }\n", Read(LawExporter.GameRowsPath));
        Assert.True(File.Exists(ModFile("common/idea_tags/test_mod_laws.txt")));

        // one that already has the slots needs nothing more
        Put("mod/test_mod/" + LawExporter.GameRowsPath, "idea_categories = {\n government = {\n slot = press_laws\n }\n}\n");
        Assert.DoesNotContain(ModExporter.Export(project).Warnings, w => w.Contains("kept as it is"));
        Assert.False(File.Exists(ModFile("common/idea_tags/test_mod_laws.txt")));
    }

    [Fact]
    public void An_imported_mod_s_rows_file_stands_in_for_the_game_s()
    {
        var project = Project();
        Press(project);
        project.LawsInGovernmentRow = true;
        project.isSubmod = true;
        project.ImportFromFolder = Path.Combine(_root, "base");
        Put("base/" + LawExporter.GameRowsPath, "idea_categories = {\n\tgovernment = {\n\t\tslot = economy\n\t\tslot = base_laws\n\t}\n}\n");
        ModExporter.Export(project);
        Assert.Contains("slot = economy\n\t\tslot = press_laws\n\t\tslot = base_laws", Read(LawExporter.GameRowsPath));
    }

    [Fact]
    public void Pictures_are_copied_with_a_sprite()
    {
        var project = Project();
        Put("pictures/p.png", "x");
        var law = Press(project).Laws[0];
        law.Body.Add("picture", "known");
        law.Image = Path.Combine(_root, "pictures", "p.png");
        ModExporter.Export(project);

        Assert.True(File.Exists(ModFile("gfx/interface/ideas/test_mod/free_press.png")));
        Assert.Contains("GFX_idea_free_press", Read("interface/test_mod_laws.gfx"));
        Assert.Contains("picture = free_press", Read("common/ideas/test_mod_laws.txt"));
        Assert.DoesNotContain("picture = known", Read("common/ideas/test_mod_laws.txt"));
    }

    [Fact]
    public void Clashing_ids_are_reported_and_left_out()
    {
        var project = Project();
        var press = Press(project);
        press.Laws.Add(Law("war_economy"));
        press.Laws.Add(Law("a_spirit"));
        press.Laws.Add(Law("free_press"));
        press.Laws.Add(Law("bad id"));
        project.Spirits.Add(new NationalSpirit { Id = "a_spirit", Name = "x" });
        project.LawCategories.Add(new LawCategory { Id = "economy", Name = "Mine", Laws = { Law("law_x") } });
        project.LawCategories.Add(new LawCategory { Id = "nothing", IsGame = true, Laws = { Law("law_y") } });

        var warnings = ModExporter.Export(project).Warnings;
        Assert.Equal(6, warnings.Count);
        var ideas = PdxParser.Parse(Read("common/ideas/test_mod_laws.txt")).GetBlock("ideas")!;
        Assert.Equal(new[] { "press_laws" }, ideas.Entries.Select(e => e.Key));
        Assert.Equal(new[] { "law", "use_list_view", "free_press", "censored_press" }, ideas.GetBlock("press_laws")!.Entries.Select(e => e.Key));
        foreach (var warning in warnings)
            Assert.Contains(warning, Issues(project));
    }

    [Fact]
    public void Health_is_quiet_about_good_laws_and_names_bad_ones()
    {
        var project = Project();
        var press = Press(project);
        Economy(project);
        Assert.Empty(Issues(project));

        var law = press.Laws[1];
        law.Name = "";
        law.Body = PdxParser.Parse("default = yes cost = lots picture = missing modifier = { made_up = 1 press_laws_cost_factor = 1 economy_cost_factor = 1 production_speed_dockyard_factor = 1 stability_factor = 1 stability_factor = 2 }");
        law.ScriptDrafts["available"] = "has_war = {";
        project.LawCategories.Add(new LawCategory { Id = "empty_laws", Name = "Empty" });
        project.LawsInGovernmentRow = true;

        var issues = Issues(project);
        Assert.Equal(9, issues.Count);
        Assert.Contains(issues, i => i.Contains("no name"));
        Assert.Contains(issues, i => i.Contains("2 default laws"));
        Assert.Contains(issues, i => i.Contains("'lots'") || i.Contains("lots"));
        Assert.Contains(issues, i => i.Contains("picture missing"));
        Assert.Contains(issues, i => i.Contains("made_up"));
        Assert.Contains(issues, i => i.Contains("stability_factor 2 times"));
        Assert.Contains(issues, i => i.Contains("does not parse"));
        Assert.Contains(issues, i => i.Contains("has no laws"));
        Assert.Contains(issues, i => i.Contains("room for 1"));
        var target = ProjectHealth.Evaluate(project).Issues.First(i => i.Message.Contains("made_up")).Target;
        Assert.Equal(("press_laws", "censored_press"), (target.CategoryId, target.LawId));
    }

    [Fact]
    public void The_default_law_is_one_per_group()
    {
        var project = Project();
        var press = Press(project);
        project.History.Execute(ProjectLaws.SetDefault(press, press.Laws[1], true));
        Assert.Equal(new[] { false, true }, press.Laws.Select(l => l.IsDefault));
        project.History.Undo();
        Assert.Equal(new[] { true, false }, press.Laws.Select(l => l.IsDefault));
        project.History.Execute(ProjectLaws.SetDefault(press, press.Laws[0], false));
        Assert.DoesNotContain(press.Laws, l => l.IsDefault);
    }

    [Fact]
    public void Countries_can_start_with_the_project_s_laws()
    {
        var project = Project();
        Press(project);
        Economy(project);
        var groups = ProjectLaws.Groups(project);
        Assert.Equal(new[] { "mobilization_laws", "economy", "trade_laws", "press_laws" }, groups.Select(g => g.Id));
        Assert.Contains("planned_economy", groups[1].Laws);
        Assert.Contains("war_economy", groups[1].Laws);
        Assert.Equal(("Press", "free_press"), (groups[3].Title, groups[3].DefaultLaw));

        var country = new Country("TST", "Test");
        country.StartingLaws.AddRange(new[] { "free_press", "censored_press" });
        project.Countries.Add(country);
        Assert.Contains(ProjectHealth.Evaluate(project).Issues, i => i.Message.Contains("2 press laws"));
        ModExporter.Export(project);
        Assert.Contains(Directory.EnumerateFiles(ModFile("history/countries")), f => File.ReadAllText(f).Contains("free_press"));
    }

    [Fact]
    public void A_renamed_law_is_followed()
    {
        var project = Project();
        var press = Press(project);
        press.Laws[1].Body = PdxParser.Parse("available = { NOT = { has_idea = free_press } }");
        var country = new Country("TST", "Test");
        country.StartingLaws.Add("free_press");
        project.Countries.Add(country);
        var scenario = new Scenario { Id = "S", Date = "1936.1.1" };
        scenario.Countries.Add(new FeaturedCountry { Tag = "TST", Ideas = { "free_press" } });
        project.Scenarios.Add(scenario);
        project.Events.Add(new ModEvent { Id = "t.1", Body = PdxParser.Parse("immediate = { add_ideas = { free_press other } }") });

        foreach (var command in ScriptReferences.RenameCommands(project, ScriptFieldKind.Spirit, "free_press", "open_press"))
            project.History.Execute(command);

        Assert.Contains("open_press", PdxWriter.Write(press.Laws[1].Body));
        Assert.Equal(new[] { "open_press" }, country.StartingLaws);
        Assert.Equal(new[] { "open_press" }, scenario.Countries[0].Ideas);
        Assert.Contains("open_press", PdxWriter.Write(project.Events[0].Body));
    }

    [Fact]
    public void Other_checks_know_the_project_s_laws()
    {
        var project = Project();
        Press(project);
        project.Events.Add(new ModEvent { Id = "t.1", Name = "x", Description = "x", Body = PdxParser.Parse("immediate = { add_ideas = censored_press add_ideas = no_such_law }") });
        var messages = ProjectHealth.Evaluate(project).Issues.Select(i => i.Message).ToList();
        Assert.Contains(messages, m => m.Contains("no_such_law"));
        Assert.DoesNotContain(messages, m => m.Contains("censored_press"));
    }

    [Fact]
    public void Laws_are_saved_with_the_project()
    {
        var project = Project();
        var press = Press(project);
        press.Laws[0].Description = "Free.";
        press.Laws[0].ScriptDrafts["available"] = "x = {";
        Economy(project);
        project.LawRowName = "Society";
        project.LawsInGovernmentRow = true;

        var loaded = ProjectFile.Deserialize(ProjectFile.Serialize(project));
        Assert.Equal(new[] { false, true }, loaded.LawCategories.Select(c => c.IsGame));
        var law = loaded.LawCategories[0].Laws[0];
        Assert.Equal(("free_press", "The free_press", "Free.", true), (law.Id, law.Name, law.Description, law.IsDefault));
        Assert.Equal("x = {", law.ScriptDrafts["available"]);
        Assert.Equal(("Society", true), (loaded.LawRowName, loaded.LawsInGovernmentRow));

        var old = ProjectFile.Deserialize(ProjectFile.Serialize(Project()));
        Assert.Empty(old.LawCategories);
        Assert.Equal(("Laws", false), (old.LawRowName, old.LawsInGovernmentRow));
    }

    [Fact]
    public void An_exported_mod_s_laws_import_again()
    {
        var project = Project();
        Put("pictures/p.png", "x");
        var press = Press(project);
        press.Laws[0].Image = Path.Combine(_root, "pictures", "p.png");
        press.Laws[0].Description = "Free.";
        Economy(project);
        project.LawsInGovernmentRow = true;
        project.LawRowName = "Society";
        ModExporter.Export(project);
        File.WriteAllText(ModFile("common/ideas/z.txt"), "ideas = { economy = { law = yes war_economy = { } } country = { a = { } } }");

        var imported = ModImporter.ImportFolder(ModFolder).Project;
        Assert.Equal(new[] { ("press_laws", false), ("economy", true) }, imported.LawCategories.Select(c => (c.Id, c.IsGame)));
        Assert.Equal("Press", imported.LawCategories[0].Name);
        Assert.Equal("yes", ItemScript.GetField(imported.LawCategories[0], "use_list_view"));
        Assert.Equal(new[] { "planned_economy" }, imported.LawCategories[1].Laws.Select(l => l.Id));
        var law = imported.LawCategories[0].Laws[0];
        Assert.Equal(("The free_press", "Free.", true), (law.Name, law.Description, law.IsDefault));
        Assert.EndsWith("free_press.png", law.Image);
        Assert.Equal("", ItemScript.GetField(law, "picture"));
        Assert.True(imported.LawsInGovernmentRow);
    }
}
