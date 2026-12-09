using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Projects;
using HOI4Builder.Core.Script;
using Xunit;

namespace HOI4Builder.Core.Tests;

public sealed class FocusScriptTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "focus_script_" + Guid.NewGuid().ToString("N"));

    public FocusScriptTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static IReadOnlyList<ScriptRowType> Effects => ScriptRowCatalog.Effects;
    private static IReadOnlyList<ScriptRowType> Triggers => ScriptRowCatalog.Triggers;

    private static string Write(PdxBlock? block) => block is null ? "" : PdxWriter.Write(block);

    private ModProject NewProject(string reward = "", string available = "")
    {
        var project = ModProject.CreateNew("Test Mod", "test_mod", "1.19.*", Path.Combine(_root, "mod"));
        var tree = new FocusTree { Id = "tree" };
        tree.Focuses.Add(new Focus { Id = "AAA_one", CompletionReward = PdxParser.Parse(reward), Available = PdxParser.Parse(available) });
        tree.Focuses.Add(new Focus { Id = "AAA_two" });
        project.FocusTrees.Add(tree);
        return project;
    }

    private ModProject WithGame(ModProject project)
    {
        void Game(string path, string text)
        {
            var file = Path.Combine(_root, "game", path);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, text);
        }
        Game("common/country_tags/00_countries.txt", "GER = \"countries/Germany.txt\"\nFRA = \"countries/France.txt\"\n");
        Game("common/ideas/x.txt", "ideas = { country = { GER_idea = { modifier = { stability_factor = 0.1 } } } }");
        Game("common/characters/x.txt", "characters = { A = { advisor = { idea_token = GER_advisor } } }");
        Game("common/national_focus/x.txt", "focus_tree = { id = t focus = { id = GER_focus } }");
        Game("common/wargoals/x.txt", "wargoal_types = { annex_everything = { } }");
        Game("common/technology_tags/x.txt", "technology_categories = { industry electronics }");
        Game("history/states/64-Berlin.txt", "state = { id = 64 name = \"STATE_64\" history = { owner = GER } provinces = { 1 } }");
        project.GameInstallFolder = Path.Combine(_root, "game");
        return project;
    }

    private static List<HealthIssue> Issues(ModProject project) =>
        ProjectHealth.Evaluate(project).Issues.Where(i => i.Target.FocusId != null).ToList();

    public static IEnumerable<object[]> AllTypes() =>
        Effects.Select(t => new object[] { t.Id, true }).Concat(Triggers.Select(t => new object[] { t.Id, false }));

    [Theory]
    [MemberData(nameof(AllTypes))]
    public void EveryRowReadsBackWhatItWrites(string id, bool effect)
    {
        var types = effect ? Effects : Triggers;
        var type = types.Single(t => t.Id == id);
        foreach (var filled in new[] { true, false })
        {
            var values = type.Fields.Select(f => f.Default.Length > 0 ? f.Default
                : f.Optional && !filled ? "" : f.Kind is ScriptFieldKind.State or ScriptFieldKind.Integer ? "5"
                : f.Kind == ScriptFieldKind.YesNo ? "yes" : f.Kind == ScriptFieldKind.Decimal ? "0.5" : "abc").ToArray();
            Assert.All(type.Fields.Select((f, i) => ScriptFieldRules.Problem(f, values[i])), Assert.Null);

            var block = ScriptRows.Add(null, ScriptRows.Build(type, values, false));
            var row = Assert.Single(ScriptRows.Read(PdxParser.Parse(Write(block)), types));
            Assert.Same(type, row.Type);
            Assert.Equal(values, row.Values);
        }
    }

    [Theory]
    [InlineData("add_political_power = { a = b }")]
    [InlineData("add_ideas = { a b }")]
    [InlineData("add_stability > 0.1")]
    [InlineData("add_tech_bonus = { name = x bonus = 1 uses = 1 category = a category = b }")]
    [InlineData("add_tech_bonus = { bonus = 1 uses = 1 technology = a }")]
    [InlineData("create_wargoal = { type = annex_everything target = GER # why\n }")]
    [InlineData("random_owned_controlled_state = { limit = { is_coastal = yes } add_building_construction = { type = dockyard level = 1 instant_build = yes } }")]
    [InlineData("add_timed_idea = { idea = a }")]
    [InlineData("if = { add_stability = 0.1 }")]
    [InlineData("NOT = { add_stability = 0.1 }")]
    public void ScriptARowCouldNotWriteBackStaysScript(string script)
    {
        var block = PdxParser.Parse(script);
        Assert.Empty(ScriptRows.Read(block, Effects));
        Assert.Equal(Write(block).TrimEnd('\n'), ScriptRows.AdvancedText(block, Effects));
    }

    [Fact]
    public void NegatedTriggersAreRows()
    {
        var row = Assert.Single(ScriptRows.Read(PdxParser.Parse("NOT = { has_war = yes }"), Triggers));
        Assert.True(row.Negated);
        Assert.Empty(ScriptRows.Read(PdxParser.Parse("NOT = { has_war = yes has_idea = a }"), Triggers));
        Assert.Equal("NOT = {\n\thas_war = yes\n}\n", Write(ScriptRows.Add(null, ScriptRows.Build(row.Type, row.Values, true))));
    }

    [Fact]
    public void EditingARowLeavesTheRestAndTheOldBlockAlone()
    {
        var block = PdxParser.Parse("# first\nadd_political_power = 100\nif = { x = y }\nadd_stability = 0.1 # last\n");
        var before = Write(block);
        var row = ScriptRows.Read(block, Effects)[1];

        var changed = ScriptRows.Replace(block, row.Index, ScriptRows.Build(row.Type, new[] { "0.2" }, false));

        Assert.Equal(before.Replace("0.1", "0.2"), Write(changed));
        Assert.Equal(before, Write(block));
    }

    [Fact]
    public void RemovingARowKeepsItsComments()
    {
        var block = PdxParser.Parse("# note\nadd_political_power = 100\nif = { x = y }\n");
        var before = Write(block);
        var text = Write(ScriptRows.Remove(block, 0));
        Assert.Contains("# note", text);
        Assert.Contains("if", text);
        Assert.DoesNotContain("add_political_power", text);
        Assert.Equal(before, Write(block));
        Assert.Null(ScriptRows.Remove(PdxParser.Parse("a = b"), 0));
    }

    [Fact]
    public void AdvancedScriptTakesTheOldOnesPlaces()
    {
        var block = PdxParser.Parse("if = { a = 1 }\nadd_stability = 0.1\nhidden_effect = { b = 2 }\nadd_war_support = 0.1\n");
        string With(string advanced) => Write(ScriptRows.WithAdvanced(block, PdxParser.Parse(advanced), Effects)).Replace("\n", " ").Trim();

        Assert.Equal(Write(block), Write(ScriptRows.WithAdvanced(block, PdxParser.Parse(ScriptRows.AdvancedText(block, Effects)), Effects)));
        Assert.Equal("x = 1 add_stability = 0.1 y = 2 z = 3 add_war_support = 0.1", With("x = 1\ny = 2\nz = 3"));
        Assert.Equal("add_stability = 0.1 add_war_support = 0.1", With(""));
        Assert.Null(ScriptRows.WithAdvanced(PdxParser.Parse("if = { a = 1 }"), PdxParser.Parse(""), Effects));
    }

    [Theory]
    [InlineData(ScriptFieldKind.Integer, "5", true)]
    [InlineData(ScriptFieldKind.Integer, "0.5", false)]
    [InlineData(ScriptFieldKind.Integer, "my_mod_var", true)]
    [InlineData(ScriptFieldKind.Decimal, "-0.5", true)]
    [InlineData(ScriptFieldKind.Decimal, "lots", false)]
    [InlineData(ScriptFieldKind.Decimal, "var:x", true)]
    [InlineData(ScriptFieldKind.Date, "1939.9.1", true)]
    [InlineData(ScriptFieldKind.Date, "1939.13.1", false)]
    [InlineData(ScriptFieldKind.YesNo, "maybe", false)]
    [InlineData(ScriptFieldKind.Spirit, "two words", false)]
    [InlineData(ScriptFieldKind.Spirit, "a}", false)]
    [InlineData(ScriptFieldKind.Country, "", false)]
    public void FieldValuesAreChecked(ScriptFieldKind kind, string value, bool ok) =>
        Assert.Equal(ok, ScriptFieldRules.Problem(new ScriptField("k", "", kind), value) is null);

    [Fact]
    public void SectionsAndFlagsUndo()
    {
        var project = NewProject();
        var focus = project.FocusTrees[0].Focuses[1];
        project.History.Execute(FocusScript.SetCommand(focus, FocusSection.Available, PdxParser.Parse("has_war = yes"), "a"));
        project.History.Execute(FocusScript.SetCommand(focus, FocusSection.SelectEffect, PdxParser.Parse("add_stability = 0.1"), "b"));
        project.History.Execute(FocusScript.SetFlagCommand(focus, "cancel_if_invalid", false));

        var text = Write(FocusTreeMapper.FocusToBlock(focus));
        Assert.Contains("has_war = yes", text);
        Assert.Contains("select_effect", text);
        Assert.Contains("cancel_if_invalid = no", text);
        Assert.False(FocusScript.GetFlag(focus, "cancel_if_invalid"));

        project.History.Execute(FocusScript.SetFlagCommand(focus, "cancel_if_invalid", null));
        Assert.Null(FocusScript.GetFlag(focus, "cancel_if_invalid"));

        for (int i = 0; i < 4; i++)
            project.History.Undo();
        Assert.Null(focus.Available);
        Assert.Empty(focus.ExtraEntries);
    }

    [Fact]
    public void ASecondBlockOfTheSameKeyIsNotLost()
    {
        var tree = FocusTreeMapper.ReadTrees(PdxParser.Parse(
            "focus_tree = { id = t focus = { id = a completion_reward = { add_stability = 0.1 } completion_reward = { add_war_support = 0.2 } } }")).Single();
        var text = Write(FocusTreeMapper.FocusToBlock(tree.Focuses[0]));
        Assert.Contains("add_stability = 0.1", text);
        Assert.Contains("add_war_support = 0.2", text);
    }

    [Fact]
    public void ScriptAndDraftsSurviveSaveAndLoad()
    {
        var project = NewProject("add_ideas = { a b }\nadd_stability = 0.1", "OR = { tag = GER }");
        project.FocusTrees[0].Focuses[1].ScriptDrafts[FocusSection.Bypass] = "OR = {";

        var loaded = ProjectFile.Deserialize(ProjectFile.Serialize(project)).FocusTrees[0];

        Assert.Equal(Write(project.FocusTrees[0].Focuses[0].CompletionReward), Write(loaded.Focuses[0].CompletionReward));
        Assert.Equal(Write(project.FocusTrees[0].Focuses[0].Available), Write(loaded.Focuses[0].Available));
        Assert.Equal("OR = {", loaded.Focuses[1].ScriptDrafts[FocusSection.Bypass]);
        Assert.Empty(loaded.Focuses[0].ScriptDrafts);
    }

    [Fact]
    public void RenamesFollowEverywhereAndUndo()
    {
        var project = NewProject(
            "add_ideas = old\nadd_ideas = { x old }\nif = { limit = { has_idea = old } swap_ideas = { remove_idea = old add_idea = older } }\nset_country_flag = old\nadd_timed_idea = { idea = old days = 5 } # keep",
            "NOT = { has_idea = old }\nhas_completed_focus = old");
        var focus = project.FocusTrees[0].Focuses[0];
        focus.ExtraEntries.Add(new PdxEntry("select_effect", PdxParser.Parse("remove_ideas = old")));
        var before = Write(FocusTreeMapper.FocusToBlock(focus));

        project.History.Execute(new CompositeCommand("r", FocusScript.RenameCommands(project.FocusTrees, ScriptFieldKind.Spirit, "old", "new")));
        var text = Write(FocusTreeMapper.FocusToBlock(focus));
        Assert.Contains("add_ideas = new", text);
        Assert.Contains("has_idea = new", text);
        Assert.Contains("remove_idea = new", text);
        Assert.Contains("add_idea = older", text);
        Assert.Contains("idea = new", text);
        Assert.Contains("remove_ideas = new", text);
        Assert.Contains("# keep", text);
        Assert.Contains("set_country_flag = old", text);
        Assert.Contains("has_completed_focus = old", text);
        Assert.Equal(2, text.Split("= old\n").Length - 1);
        Assert.DoesNotContain("\told\n", text);

        project.History.Undo();
        Assert.Equal(before, Write(FocusTreeMapper.FocusToBlock(focus)));
        Assert.Empty(FocusScript.RenameCommands(project.FocusTrees, ScriptFieldKind.Focus, "unused", "x"));
        Assert.Single(FocusScript.RenameCommands(project.FocusTrees, ScriptFieldKind.Focus, "old", "x"));
    }

    [Fact]
    public void HealthFindsWhatIsMissingAndPointsAtTheFocus()
    {
        var project = WithGame(NewProject(
            "add_ideas = nope_idea\nif = { limit = { has_idea = nope_deep } add_state_core = 999 }\ncreate_wargoal = { type = annex_everything target = ZZZ }\nadd_stability = lots\nadd_political_power = \"\"",
            "has_completed_focus = nope_focus\ndate > 1939.13.1"));
        var issues = Issues(project);

        foreach (var text in new[] { "nope_idea", "nope_deep", "state 999", "ZZZ", "lots", "nope_focus", "1939.13.1" })
            Assert.Contains(issues, i => i.Message.Contains(text));
        Assert.All(issues, i => Assert.Equal(("AAA_one", "tree"), (i.Target.FocusId, i.Target.TreeId)));
    }

    [Fact]
    public void HealthAcceptsWhatTheProjectOrTheGameHas()
    {
        var project = WithGame(NewProject(
            "add_ideas = mine\nadd_ideas = GER_idea\nremove_ideas = GER_advisor\nadd_state_core = 64\ncreate_wargoal = { type = annex_everything target = GER }\nadd_stability = var:x\npuppet = FROM\ngive_guarantee = event_target:x",
            "has_completed_focus = AAA_two\nhas_completed_focus = GER_focus\ncountry_exists = D01"));
        project.Spirits.Add(new NationalSpirit { Id = "mine", Name = "Mine" });
        Assert.Empty(Issues(project));
    }

    [Fact]
    public void WithoutAnInstallNothingIsCalledMissing() =>
        Assert.Empty(Issues(NewProject("add_ideas = nope\nadd_state_core = 999\npuppet = ZZZ")));

    [Fact]
    public void AScriptThatDoesNotParseIsAnError()
    {
        var project = NewProject();
        project.FocusTrees[0].Focuses[0].ScriptDrafts[FocusSection.Reward] = "if = {";
        var issue = Assert.Single(Issues(project));
        Assert.Equal(HealthSeverity.Error, issue.Severity);
        Assert.Contains("completion_reward", issue.Message);
    }

    [Fact]
    public void GameListsAreRead()
    {
        var lists = GameScriptLists.For(WithGame(NewProject()).GameInstallFolder);
        Assert.Equal(new[] { "electronics", "industry" }, lists.TechCategories);
        Assert.Equal(new[] { "annex_everything" }, lists.WarGoals);
        Assert.Contains("GER_focus", lists.FocusIds);
        Assert.Contains("GER_advisor", lists.IdeaTokens);
        Assert.Empty(GameScriptLists.For(null).TechCategories);
    }
}
