using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Projects;
using HOI4Builder.Core.Script;
using Xunit;

namespace HOI4Builder.Core.Tests;

public sealed class DecisionEventTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "hoi4builder-decision-tests-" + Guid.NewGuid().ToString("N"));

    public DecisionEventTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Game => Path.Combine(_root, "hoi4");

    private string ModFile(string relative) =>
        Path.Combine(_root, "mod", "test_mod", relative.Replace('/', Path.DirectorySeparatorChar));

    private string Read(string relative) => File.ReadAllText(ModFile(relative)).Replace("\r\n", "\n");

    private void WriteGame(string relative, string text)
    {
        var path = Path.Combine(Game, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private ModProject Project()
    {
        WriteGame("common/country_tags/00_countries.txt", "GER = \"countries/Germany.txt\"\n");
        WriteGame("common/ideologies/00_ideologies.txt", "ideologies = {\n democratic = { types = { conservatism = { } } }\n}\n");
        WriteGame("common/decisions/categories/00_categories.txt", "game_category = {\n\ticon = generic\n}\nother_category = { priority = 1 }\n");
        WriteGame("common/decisions/game.txt",
            "# comment = { not_a = key }\ngame_category = {\n\tgame_decision = {\n\t\tcost = 25\n\t\tavailable = { days_mission_timeout = 1 }\n\t}\n" +
            "\tgame_mission = { days_mission_timeout = 30 }\n}\n");
        WriteGame("events/game.txt",
            "add_namespace = ger\ncountry_event = {\n\tid = ger.1\n\ttitle = ger.1.t\n\toption = { name = ger.1.a country_event = { id = ger.9 } }\n}\n" +
            "news_event = { id = ger.2 title = { text = x trigger = { } } }\n");
        WriteGame("localisation/english/a_l_english.yml", "﻿l_english:\n ger.1.t:0 \"The Title\"\n game_decision:0 \"Game Decision\"\n");
        WriteGame("common/ideas/a.txt", "ideas = { country = { game_idea = { } } }\n");
        WriteGame("common/national_focus/a.txt", "focus_tree = { id = t focus = { id = game_focus } }\n");
        WriteGame("interface/a.gfx",
            "spriteTypes = {\n\tspriteType = { name = \"GFX_decision_known\" texturefile = \"gfx/a.dds\" }\n" +
            "\tspriteType = { name = \"GFX_report_event_known\" texturefile = \"gfx/b.dds\" }\n}\n");
        TestGame.WriteNames(Game);

        var project = ModProject.CreateNew("Test Mod", "test_mod", "1.19.*", Path.Combine(_root, "mod"));
        project.GameInstallFolder = Game;
        project.Countries.Add(new Country("TST", "Testland") { RulingIdeology = "democratic", CapitalStateId = 64 });
        return project;
    }

    private static T Make<T>(string id, string script, string name = "Name") where T : ScriptItem, new() =>
        new() { Id = id, Name = name, Body = PdxParser.Parse(script) };

    private static DecisionCategory Category(ModProject project, string id = "tst_category", bool game = false, params Decision[] decisions)
    {
        var c = new DecisionCategory { Id = id, IsGame = game, Name = game ? "" : "Category" };
        c.Decisions.AddRange(decisions);
        project.DecisionCategories.Add(c);
        return c;
    }

    private static ModEvent Event(ModProject project, string id, string script = "is_triggered_only = yes")
    {
        var e = Make<ModEvent>(id, script);
        e.Options.Add(Make<EventOption>("", "", "OK"));
        project.Events.Add(e);
        return e;
    }

    private static List<string> Messages(ModProject project) => ProjectHealth.Evaluate(project).Issues
        .Where(i => i.Target.Area is HealthArea.Decision or HealthArea.Event).Select(i => i.Message).ToList();

    // ---------------- Game lists ----------------

    [Fact]
    public void ListsTheGamesEventsDecisionsAndCategories()
    {
        Project();
        var lists = GameScriptLists.For(Game);

        Assert.Equal(new[] { "ger.1", "ger.2" }, lists.Events.Keys);
        Assert.Equal("The Title", lists.Events["ger.1"]);
        Assert.Equal(new[] { "game_decision", "game_mission" }, lists.Decisions.Keys);
        Assert.Equal("Game Decision", lists.Decisions["game_decision"].Name);
        Assert.False(lists.Decisions["game_decision"].IsMission);
        Assert.True(lists.Decisions["game_mission"].IsMission);
        Assert.Equal(new[] { "game_category", "other_category" }, lists.DecisionCategories);
        Assert.Contains("GFX_decision_known", GameSprites.All(Game).Keys);
    }

    [Fact]
    public void ScannerSurvivesUnbalancedScript()
    {
        var lines = ScriptScanner.Scan("} a = { b = \"x y\" c > 3 d = e } } f = { \"open").ToList();
        Assert.Equal(new ScannedLine[] { new(0, "a", null), new(1, "b", "x y"), new(1, "d", "e"), new(0, "f", null) }, lines);
    }

    // ---------------- Editing ----------------

    [Fact]
    public void BoxesAndSectionsEditTheBodyAndLeaveTheRest()
    {
        var project = Project();
        var d = Make<Decision>("d", "cost = 10\nhighlight_states = { state = 1 }\nvisible = { a = b }\nvisible = { second = yes }");

        project.History.Execute(ItemScript.SetField(d, "cost", "var:x", "x"));
        project.History.Execute(ItemScript.SetField(d, "fire_only_once", "yes", "x"));
        Assert.Equal("var:x", ItemScript.GetField(d, "cost"));
        Assert.Contains("state = 1", PdxWriter.Write(d.Body));

        var rest = ItemScript.RestSection(d, ItemScript.Rest, Array.Empty<ScriptRowType>());
        var text = PdxWriter.Write(rest.Get()!);
        Assert.Contains("highlight_states", text);
        Assert.Contains("second = yes", text);   // only the first of a repeated block is the section
        Assert.DoesNotContain("cost", text);

        project.History.Execute(rest.Set(PdxParser.Parse("custom = yes"), "x"));
        Assert.Equal("var:x", ItemScript.GetField(d, "cost"));
        Assert.NotNull(ItemScript.GetBlock(d, "visible"));
        Assert.DoesNotContain("highlight_states", PdxWriter.Write(d.Body));

        project.History.Execute(ItemScript.SetField(d, "cost", "", "x"));
        Assert.Null(d.Body.Find("cost"));

        while (project.History.CanUndo)
            project.History.Undo();
        Assert.Equal("cost = 10", PdxWriter.Write(d.Body).Split('\n')[0].Trim());
        Assert.Contains("second = yes", PdxWriter.Write(d.Body));
    }

    [Fact]
    public void ConditionalIconStaysInOtherScript()
    {
        var d = Make<Decision>("d", "icon = { key = a trigger = { x = y } }\ncost = 5");
        Assert.Equal("", ItemScript.GetField(d, "icon"));
        Assert.Contains("icon", PdxWriter.Write(ItemScript.RestSection(d, "other", Array.Empty<ScriptRowType>()).Get()!));
    }

    [Fact]
    public void OptionEffectsLeaveOutTriggerAndChance()
    {
        var o = Make<EventOption>("", "add_stability = 0.1\ntrigger = { tag = TST }\nai_chance = { base = 2 }\nodd_effect = { x = y }");
        var section = ItemScript.RestSection(o, ItemScript.Effects, ScriptRowCatalog.Effects);

        Assert.Equal(new[] { "add_stability", "odd_effect" }, section.Get()!.Entries.Select(e => e.Key!));
        section.Set(ScriptRows.Remove(section.Get()!, 0), "x").Do();
        Assert.Contains("base = 2", PdxWriter.Write(o.Body));
        Assert.Contains("tag = TST", PdxWriter.Write(o.Body));
        Assert.DoesNotContain("add_stability", PdxWriter.Write(o.Body));
    }

    [Fact]
    public void CopiesShareNothingThatChanges()
    {
        var e = Event(Project(), "tst.1");
        e.ScriptDrafts["trigger"] = "{";
        var copy = e.Copy();
        ItemScript.SetField(copy, "hidden", "yes", "x").Do();
        ItemScript.SetField(copy.Options[0], "x", "y", "x").Do();
        copy.ScriptDrafts.Clear();

        Assert.False(e.IsHidden);
        Assert.Empty(e.Options[0].Body.Entries);
        Assert.Single(e.ScriptDrafts);
    }

    // ---------------- Saving ----------------

    [Fact]
    public void ProjectFileKeepsDecisionsAndEvents()
    {
        var project = Project();
        var c = Category(project, decisions: Make<Decision>("d", "# note\ncost = 10\nmodifier = { stability_factor = 0.1 }"));
        c.Description = "About";
        c.Decisions[0].Image = "/x/y.dds";
        c.Decisions[0].ScriptDrafts["visible"] = "a = {";
        Category(project, "game_category", game: true);
        var e = Event(project, "tst.1", "hidden = yes\nodd = { 1 2 3 }");
        e.Kind = ModEvent.News;
        e.Options.Add(Make<EventOption>("", "add_stability = 0.1", "Second"));

        var json = ProjectFile.Serialize(project);
        var loaded = ProjectFile.Deserialize(json);

        Assert.Equal(json, ProjectFile.Serialize(loaded));
        Assert.Equal(2, loaded.DecisionCategories.Count);
        Assert.True(loaded.DecisionCategories[1].IsGame);
        Assert.Equal("10", ItemScript.GetField(loaded.DecisionCategories[0].Decisions[0], "cost"));
        Assert.Equal("a = {", loaded.DecisionCategories[0].Decisions[0].ScriptDrafts["visible"]);
        Assert.Equal(ModEvent.News, loaded.Events[0].Kind);
        Assert.Equal("Second", loaded.Events[0].Options[1].Name);
    }

    [Fact]
    public void OlderProjectFilesStillLoad()
    {
        var json = ProjectFile.Serialize(Project());
        Assert.DoesNotContain("\"Events\": [", json);
        Assert.Empty(ProjectFile.Deserialize(json).Events);
        Assert.Empty(ProjectFile.Deserialize("{ \"FormatVersion\": 2, \"Name\": \"Old\", \"ModId\": \"old\", \"GameVersion\": \"1.19.*\" }").DecisionCategories);
    }

    [Fact]
    public void DamagedScriptInAProjectFileIsReported()
    {
        var project = Project();
        Event(project, "tst.1", "hidden = yes");
        var json = ProjectFile.Serialize(project).Replace("hidden = yes", "hidden = {");
        Assert.Throws<ProjectFileException>(() => ProjectFile.Deserialize(json));
    }

    // ---------------- Export ----------------

    [Fact]
    public void ExportsDecisions()
    {
        var project = Project();
        var c = Category(project, decisions: Make<Decision>("tst_d", "cost = 10\nodd = { a = b }"));
        c.Decisions[0].Description = "Two\n\"lines\"";
        Category(project, "game_category", true, Make<Decision>("tst_g", "cost = 5"));
        Category(project, "other_category", true);

        var result = ModExporter.Export(project);

        Assert.StartsWith(CountryExporter.GeneratedMarker + "\ntst_category = {", Read("common/decisions/categories/test_mod_categories.txt"));
        Assert.DoesNotContain("game_category", Read("common/decisions/categories/test_mod_categories.txt"));
        var decisions = PdxParser.Parse(Read("common/decisions/test_mod_decisions.txt"));
        Assert.Equal(new[] { "tst_category", "game_category" }, decisions.Entries.Select(e => e.Key!));
        Assert.Contains("a = b", Read("common/decisions/test_mod_decisions.txt"));

        var bytes = File.ReadAllBytes(ModFile("localisation/english/test_mod_decisions_l_english.yml"));
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        Assert.NotEqual(0xEF, File.ReadAllBytes(ModFile("common/decisions/test_mod_decisions.txt"))[0]);
        var text = Read("localisation/english/test_mod_decisions_l_english.yml");
        Assert.StartsWith("l_english:\n", text);
        Assert.Contains("\n tst_d_desc:0 \"Two\\n\\\"lines\\\"\"\n", text);
        Assert.Contains("\n tst_category:0 \"Category\"\n", text);
        Assert.DoesNotContain(" game_category:", text);
        Assert.DoesNotContain(result.Warnings, w => w.Contains("decision"));
    }

    [Fact]
    public void ExportsEvents()
    {
        var project = Project();
        var e = Event(project, "tst.1", "is_triggered_only = yes\npicture = GFX_report_event_known");
        e.Description = "Text";
        e.Options[0].Body = PdxParser.Parse("ai_chance = { base = 2 }\nadd_stability = 0.1");
        Event(project, "tst.2").Kind = ModEvent.News;
        var hidden = Event(project, "other.1", "hidden = yes");
        hidden.Name = "";
        hidden.Options.Clear();

        ModExporter.Export(project);

        var root = PdxParser.Parse(Read("events/test_mod_events.txt"));
        Assert.Equal(new[] { "add_namespace", "add_namespace", "country_event", "news_event", "country_event" }, root.Entries.Select(x => x.Key!));
        var first = (PdxBlock)root.Entries[2].Value;
        Assert.Equal(new[] { "id", "title", "desc", "is_triggered_only", "picture", "option" }, first.Entries.Select(x => x.Key!));
        Assert.Equal(new[] { "name", "ai_chance", "add_stability" }, ((PdxBlock)first.Entries[5].Value).Entries.Select(x => x.Key!));
        Assert.Equal(new[] { "id", "hidden" }, ((PdxBlock)root.Entries[4].Value).Entries.Select(x => x.Key!));
        Assert.Contains(" tst.1.t:0 \"Name\"\n tst.1.d:0 \"Text\"\n tst.1.a:0 \"OK\"\n", Read("localisation/english/test_mod_events_l_english.yml"));
    }

    [Fact]
    public void TitleWrittenInScriptWins()
    {
        var project = Project();
        var e = Event(project, "tst.1", "title = { text = a trigger = { x = y } }");
        Assert.Single(PdxParser.Parse(EventExporter.Preview(e)).Find("country_event") is { Value: PdxBlock b }
            ? b.Entries.Where(x => x.Key == "title") : Array.Empty<PdxEntry>());
    }

    [Fact]
    public void IdsTheGameUsesAreNotExported()
    {
        var project = Project();
        Category(project, "game_category", false, Make<Decision>("tst_hidden", ""));
        Category(project, "tst_category", false, Make<Decision>("game_decision", "cost = 1"), Make<Decision>("twice", ""), Make<Decision>("twice", ""));
        Event(project, "ger.1");
        Event(project, "bad id");

        var result = ModExporter.Export(project);

        Assert.DoesNotContain("game_category", Read("common/decisions/categories/test_mod_categories.txt"));
        var decisions = PdxParser.Parse(Read("common/decisions/test_mod_decisions.txt"));
        Assert.Equal(new[] { "twice" }, ((PdxBlock)Assert.Single(decisions.Entries).Value).Entries.Select(e => e.Key!));
        Assert.False(File.Exists(ModFile("events/test_mod_events.txt")));
        foreach (var id in new[] { "game_category", "game_decision", "twice", "ger.1", "bad id" })
            Assert.Contains(result.Warnings, w => w.Contains(id));
    }

    [Fact]
    public void LocalPicturesAreCopiedWithASprite()
    {
        var image = Path.Combine(_root, "pic.DDS");
        File.WriteAllText(image, "dds");
        var project = Project();
        Category(project, decisions: Make<Decision>("tst_d", "icon = known\ncost = 1")).Decisions[0].Image = image;
        Event(project, "tst.1").Image = image;

        ModExporter.Export(project);

        Assert.True(File.Exists(ModFile("gfx/interface/decisions/test_mod/tst_d.dds")));
        Assert.True(File.Exists(ModFile("gfx/event_pictures/test_mod/tst_1.dds")));
        Assert.Contains("GFX_decision_tst_d", Read("interface/test_mod_decisions.gfx"));
        Assert.Contains("icon = GFX_decision_tst_d", Read("common/decisions/test_mod_decisions.txt"));
        Assert.DoesNotContain("icon = known", Read("common/decisions/test_mod_decisions.txt"));
        Assert.Contains("picture = GFX_report_event_tst_1", Read("events/test_mod_events.txt"));
    }

    [Fact]
    public void FilesNoLongerNeededAreRetiredAndHandWrittenOnesKept()
    {
        var project = Project();
        Category(project, decisions: Make<Decision>("tst_d", "cost = 1"));
        Event(project, "tst.1");
        ModExporter.Export(project);

        project.Events.Clear();
        project.DecisionCategories.Clear();
        File.WriteAllText(ModFile("events/mine.txt"), "add_namespace = mine\n");
        File.WriteAllText(ModFile("common/decisions/test_mod_decisions.txt"), "mine = { }\n");
        var result = ModExporter.Export(project);

        Assert.False(File.Exists(ModFile("events/test_mod_events.txt")));
        Assert.False(File.Exists(ModFile("localisation/english/test_mod_events_l_english.yml")));
        Assert.False(File.Exists(ModFile("common/decisions/categories/test_mod_categories.txt")));
        Assert.True(File.Exists(ModFile("events/mine.txt")));
        Assert.True(File.Exists(ModFile("common/decisions/test_mod_decisions.txt")));
        Assert.Contains(result.Warnings, w => w.Contains("Retired events/test_mod_events.txt"));
    }

    // ---------------- Validation ----------------

    [Fact]
    public void GoodDecisionsAndEventsHaveNoIssues()
    {
        var project = Project();
        Category(project, decisions: new[]
        {
            Make<Decision>("tst_d", "icon = known\ncost = var:x\ndays_remove = 10\nremove_effect = { country_event = tst.1 }"),
            Make<Decision>("tst_m", "icon = GFX_decision_known\ndays_mission_timeout = 30\ntimeout_effect = { activate_mission = game_mission remove_decision = tst_d }"),
        });
        Event(project, "tst.1");
        Event(project, "tst.2", "trigger = { tag = TST has_decision = game_decision }");
        Assert.Empty(Messages(project));
    }

    [Fact]
    public void ReportsProblems()
    {
        var project = Project();
        Category(project, decisions: new[]
        {
            Make<Decision>("tst_d", "icon = missing\ncost = lots\nremove_effect = { a = b }\ntimeout_effect = { a = b }"),
            Make<Decision>("bad id", "complete_effect = { activate_mission = tst_d add_ideas = no_spirit complete_national_focus = no_focus country_event = { id = no.5 } }", ""),
        });
        Category(project, "no_category", true);
        Category(project, "empty_category");
        var e = Event(project, "tst.1");
        e.Options.Clear();
        e.Options.Add(Make<EventOption>("", "news_event = no.6 activate_decision = no_decision", ""));
        e.ScriptDrafts["trigger"] = "a = {";
        Event(project, "tst.2", "fire_only_once = yes").Options.Clear();

        var messages = Messages(project);
        foreach (var part in new[]
                 {
                     "picture missing", "'lots'", "no length in days", "no time limit", "'bad id'", "bad id has no name",
                     "tst_d is a decision, not a mission", "no_spirit", "no_focus", "no.5", "no.6", "no_decision", "no_category",
                     "empty_category has no decisions", "Option 1 of tst.1 has no text", "trigger script of tst.1 does not parse",
                     "tst.1 happens only when fired", "tst.2 has no options", "every country gets it",
                 })
            Assert.True(messages.Any(m => m.Contains(part)), part + "\n" + string.Join("\n", messages));
    }

    [Fact]
    public void IssuesPointAtTheirDecisionOrEvent()
    {
        var project = Project();
        Category(project, decisions: Make<Decision>("tst_d", "cost = lots"));
        Event(project, "tst.1", "is_triggered_only = maybe");

        var issues = ProjectHealth.Evaluate(project).Issues;
        var decision = issues.First(i => i.Message.Contains("lots")).Target;
        Assert.Equal((HealthArea.Decision, "tst_category", "tst_d"), (decision.Area, decision.CategoryId, decision.DecisionId));
        var ev = issues.First(i => i.Message.Contains("is_triggered_only of")).Target;
        Assert.Equal((HealthArea.Event, "tst.1"), (ev.Area, ev.EventId));
    }

    // ---------------- Renaming ----------------

    [Theory]
    [InlineData(ScriptFieldKind.Event, "old.1", "country_event = old.1\nnews_event = { id = old.1 days = 2 }", "old.1")]
    [InlineData(ScriptFieldKind.Decision, "old", "activate_mission = old\nif = { limit = { has_decision = old } remove_decision = old }", "old")]
    [InlineData(ScriptFieldKind.DecisionCategory, "old", "unlock_decision_category_tooltip = old", "old")]
    [InlineData(ScriptFieldKind.Spirit, "old", "add_ideas = old\nswap_ideas = { remove_idea = old add_idea = keep }", "old")]
    [InlineData(ScriptFieldKind.Focus, "old", "has_completed_focus = old\ncomplete_national_focus = old", "old")]
    public void RenamesFollowEverywhere(ScriptFieldKind kind, string from, string script, string gone)
    {
        var project = Project();
        var tree = new FocusTree { Id = "tree" };
        var focus = new Focus { Id = "f", CompletionReward = PdxParser.Parse(script) };
        tree.Focuses.Add(focus);
        project.FocusTrees.Add(tree);
        Category(project, decisions: Make<Decision>("d", "complete_effect = {\n" + script + "\n}")).Body = PdxParser.Parse("visible = {\n" + script + "\n}");
        var e = Event(project, "e.1", "immediate = {\n" + script + "\n}");
        e.Options[0].Body = PdxParser.Parse(script + "\nset_country_flag = old_flag");
        var before = ProjectFile.Serialize(project);

        project.History.Execute(new CompositeCommand("Rename", ScriptReferences.RenameCommands(project, kind, from, "fresh.2")));

        string All() => string.Concat(new[] { focus.CompletionReward!, project.DecisionCategories[0].Body,
            project.DecisionCategories[0].Decisions[0].Body, e.Body, e.Options[0].Body }.Select(b => PdxWriter.Write(b)));
        Assert.DoesNotMatch($@"= {System.Text.RegularExpressions.Regex.Escape(gone)}\s", All());
        Assert.True(System.Text.RegularExpressions.Regex.Count(All(), "fresh\\.2") >= 5);
        Assert.Contains("old_flag", All());

        project.History.Undo();
        Assert.Equal(before, ProjectFile.Serialize(project));
    }

    [Theory]
    [InlineData("mod.1", true)]
    [InlineData("my_mod.12", true)]
    [InlineData("mod", false)]
    [InlineData("1mod.1", false)]
    [InlineData("mod.x", false)]
    [InlineData(null, false)]
    public void EventIds(string? id, bool valid) => Assert.Equal(valid, ModEvent.IsValidId(id));
}
