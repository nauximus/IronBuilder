using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Projects;
using HOI4Builder.Core.Script;
using Xunit;

namespace HOI4Builder.Core.Tests;

public sealed class FactionTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "hoi4builder-faction-tests-" + Guid.NewGuid().ToString("N"));

    public FactionTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string ModFile(string relative) => Path.Combine(_root, "mod", "test_mod", relative);
    private string Read(string relative) => File.ReadAllText(ModFile(relative)).Replace("\r\n", "\n");

    private void Put(string relative, string text)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    // a game with the Allies (ENG and CAN) made in ENG's history, as in 1.20
    private ModProject Project()
    {
        Put("hoi4/common/country_tags/00_countries.txt", "GER = \"countries/Germany.txt\"\nENG = \"countries/Britain.txt\"\nCAN = \"countries/Canada.txt\"\n");
        Put("hoi4/common/ideologies/00_ideologies.txt", "ideologies = {\n democratic = { types = { conservatism = { } } }\n}\n");
        Put("hoi4/history/countries/ENG - Britain.txt", "capital = 126\ncreate_faction_from_template = faction_template_allies\nIF = { limit = { has_dlc = \"x\" } add_faction_goal_slot = { category = long_term value = 1 } }\nadd_to_faction = ENG\nadd_to_faction = CAN\n");
        Put("hoi4/common/factions/templates/allies.txt", "faction_template_allies = {\n name = Allies\n icon = GFX_faction_logo_allies\n manifest = faction_manifest_game\n goals = { faction_goal_game }\n default_rules = { joining_rule_game }\n}\n");
        Put("hoi4/common/factions/goals/goals.txt", "@x = 0.75\nfaction_manifest_game = { name = game_manifest_name is_manifest = yes ratio_progress = { total_amount = 40 completed_amount = 1 } }\nfaction_goal_game = { name = game_goal_name category = short_term group = FOCUS_FILTER_ANNEXATION completed = { always = yes } }\n");
        Put("hoi4/common/factions/rules/joining.txt", "joining_rule_game = { type = joining_rules trigger = { always = yes } }\n");
        Put("hoi4/common/factions/rules/groups/groups.txt", "rule_group_game = { rules = { joining_rule_game } }\n");
        Put("hoi4/interface/factions.gfx", "spriteTypes = { spriteType = { name = \"GFX_faction_logo_generic\" texturefile = \"gfx/a.dds\" noOfFrames = 2 } spriteType = { name = \"GFX_faction_logo_allies\" texturefile = \"gfx/a.dds\" } }\n");
        Put("hoi4/common/ideas/a.txt", "ideas = { country = { game_idea = { } } }\n");
        Put("hoi4/documentation/modifiers_documentation.md", "## stability_factor\n* Number with 2 decimal places\n* **Categories**: country\n");
        Put("hoi4/localisation/english/factions_l_english.yml", "l_english:\n Allies:0 \"Allies\"\n game_goal_name:0 \"Unite the states\"\n");
        TestGame.WriteNames(Path.Combine(_root, "hoi4"));
        var project = ModProject.CreateNew("Test Mod", "test_mod", "1.20.*", Path.Combine(_root, "mod"));
        project.GameInstallFolder = Path.Combine(_root, "hoi4");
        return project;
    }

    // TST leads a faction with XYZ, from the start; the goal, manifest and rule are the project's own
    private static Faction Add(ModProject project, string tag = "TST", params string[] members)
    {
        foreach (var t in new[] { tag, "XYZ" }.Where(t => project.FindCountry(t) is null && t is not ("GER" or "ENG" or "CAN")))
            project.Countries.Add(new Country(t, t + "land"));
        var faction = ProjectFactions.Create(project, tag, "Pact of Steel");
        faction.Members.AddRange(members);
        project.Factions.Add(faction);
        return faction;
    }

    private static (FactionGoal Goal, FactionGoal Manifest, FactionRuleGroup Group) AddGoalsAndRules(ModProject project, Faction faction)
    {
        var goal = ProjectFactions.CreateGoal(project, "Secure the straits", false);
        goal.Body.GetBlock("completed")!.Add("controls_state", "1");
        var manifest = ProjectFactions.CreateGoal(project, "Shared destiny", true);
        manifest.Body.AddBlock("ratio_progress").Add("total_amount", "10").Add("completed_amount", "5");
        project.FactionGoals.AddRange(new[] { goal, manifest });
        var group = new FactionRuleGroup { Id = "rule_group_ours", Name = "Ours" };
        var rule = ProjectFactions.CreateRule(project, "Neighbours only", "joining_rules");
        rule.Body.AddBlock("modifier").Add("stability_factor", "0.05");
        group.Rules.Add(rule);
        ItemScript.SetField(group, "default_rule", rule.Id, "").Do();
        project.FactionRuleGroups.Add(group);
        ItemScript.SetField(faction, "manifest", manifest.Id, "").Do();
        faction.Goals.Add(goal.Id);
        faction.Goals.Add("faction_goal_game");
        faction.Rules.Add(rule.Id);
        return (goal, manifest, group);
    }

    private static List<HealthIssue> Issues(ModProject project) =>
        ProjectHealth.Evaluate(project).Issues.Where(i => i.Target.Area == HealthArea.Faction).ToList();

    [Fact]
    public void TheGamesFactionsAreRead()
    {
        var game = GameFactions.For(Project().GameInstallFolder);

        Assert.Equal("Allies", game.Templates["faction_template_allies"].Name);
        Assert.True(game.Goals["faction_manifest_game"].IsManifest);
        Assert.Equal(("short_term", "Unite the states"), (game.Goals["faction_goal_game"].Category, game.Goals["faction_goal_game"].Name));
        Assert.Equal("joining_rules", game.Rules["joining_rule_game"].Type);
        Assert.Contains("rule_group_game", game.RuleGroups.Keys);
        Assert.Equal(new[] { "GFX_faction_logo_allies", "GFX_faction_logo_generic" }, game.Logos);
        Assert.Equal(new[] { "FOCUS_FILTER_ANNEXATION" }, game.GoalGroups);
        var allies = Assert.Single(game.Starting);
        Assert.Equal(("faction_template_allies", "ENG"), (allies.Template, allies.Leader));
        Assert.Equal(new[] { "CAN" }, allies.Members);
        Assert.Same(allies, game.StartingOf("CAN"));
    }

    [Fact]
    public void ANewFactionWithItsGoalsAndRulesHasNoIssues()
    {
        var project = Project();
        var faction = Add(project, "TST", "XYZ");
        AddGoalsAndRules(project, faction);

        Assert.Empty(Issues(project).Select(i => i.Message));
        Assert.Equal("faction_template_TST_pact_of_steel", faction.Id);
        Assert.True(faction.AtStart);
    }

    [Fact]
    public void ExportWritesTheGamesFormat()
    {
        var project = Project();
        var faction = Add(project, "TST", "XYZ", "CAN");
        var (goal, manifest, group) = AddGoalsAndRules(project, faction);
        goal.Description = "Hold the straits.";
        project.FindCountry("TST")!.Subjects.Add(new SubjectRelation { TargetTag = "XYZ" });

        ModExporter.Export(project);

        var template = PdxParser.Parse(Read("common/factions/templates/test_mod_factions.txt"));
        Assert.StartsWith(CountryExporter.GeneratedMarker, Read("common/factions/templates/test_mod_factions.txt"));
        var t = template.GetBlock(faction.Id)!;
        Assert.Equal(faction.Id, t.GetString("name"));
        Assert.Equal("GFX_faction_logo_generic", t.GetString("icon"));
        Assert.Equal(manifest.Id, t.GetString("manifest"));
        Assert.Equal(new[] { goal.Id, "faction_goal_game" }, t.GetBlock("goals")!.BareScalars());
        Assert.Equal(new[] { group.Rules[0].Id }, t.GetBlock("default_rules")!.BareScalars());

        var g = PdxParser.Parse(Read("common/factions/goals/test_mod_faction_goals.txt")).GetBlock(goal.Id)!;
        Assert.Equal((goal.Id + "_name", goal.Id + "_desc", "short_term"), (g.GetString("name"), g.GetString("description"), g.GetString("category")));
        var rule = PdxParser.Parse(Read("common/factions/rules/test_mod_faction_rules.txt")).GetBlock(group.Rules[0].Id)!;
        Assert.Equal("0.05", rule.GetBlock("modifier")!.GetString("stability_factor"));
        var groups = PdxParser.Parse(Read("common/factions/rules/groups/test_mod_faction_rule_groups.txt")).GetBlock("rule_group_ours")!;
        Assert.Equal(new[] { group.Rules[0].Id }, groups.GetBlock("rules")!.BareScalars());

        var text = Read("localisation/english/test_mod_factions_l_english.yml");
        Assert.Contains($" {faction.Id}:0 \"Pact of Steel\"", text);
        Assert.Contains($" {goal.Id}_desc:0 \"Hold the straits.\"", text);
        Assert.Contains($" {group.Rules[0].Id}:0 \"Neighbours only\"", text);
        Assert.Contains(" rule_group_ours:0 \"Ours\"", text);

        // made in the leader's history, after the subject the game wants first; members in order
        var history = PdxParser.Parse(Read("history/countries/TST - TSTland.txt"));
        var keys = history.Entries.Select(e => e.Key).ToList();
        Assert.True(keys.IndexOf("puppet") < keys.IndexOf("create_faction_from_template"));
        Assert.Equal(faction.Id, history.GetString("create_faction_from_template"));
        Assert.Equal(new[] { "TST", "XYZ", "CAN" }, history.FindAll("add_to_faction").Select(e => ((PdxScalar)e.Value).Text));
        Assert.DoesNotContain("faction", Read("history/countries/XYZ - XYZland.txt"));
    }

    [Fact]
    public void AProjectWithoutFactionsExportsAsBefore()
    {
        var project = Project();
        project.Countries.Add(new Country("TST", "Testland"));
        ModExporter.Export(project);

        Assert.False(Directory.Exists(ModFile("common/factions")));
        Assert.DoesNotContain("faction", Read("history/countries/TST - Testland.txt"));
        Assert.Empty(Directory.EnumerateFiles(ModFile(""), "*faction*", SearchOption.AllDirectories));
        var json = ProjectFile.Serialize(project);
        Assert.Contains("\"Factions\": null", json);
        Assert.Contains("\"FactionGoals\": null", json);
    }

    [Fact]
    public void FilesNotNeededAnyMoreGoToTheBackupFolder()
    {
        var project = Project();
        AddGoalsAndRules(project, Add(project));
        ModExporter.Export(project);
        project.Factions.Clear();
        project.FactionGoals.Clear();
        project.FactionRuleGroups.Clear();
        ModExporter.Export(project);

        foreach (var file in FactionExporter.PossibleFiles(project))
            Assert.False(File.Exists(ModFile(file)));
        Assert.Empty(Directory.EnumerateFiles(ModFile(""), "*faction*", SearchOption.AllDirectories));
        Assert.True(File.Exists(ExportBackup.PathFor(ModFile(""), ModFile(FactionExporter.TemplatesPath(project)))));
        Assert.DoesNotContain("faction", Read("history/countries/TST - TSTland.txt"));
    }

    [Fact]
    public void ALogoFromThisComputerIsCopiedAsTwoFrames()
    {
        var project = Project();
        var faction = Add(project);
        Put("logo.PNG", "image");
        faction.Image = Path.Combine(_root, "logo.PNG");
        faction.Body.Entries.RemoveAll(e => e.Key == "icon");

        ModExporter.Export(project);

        Assert.True(File.Exists(ModFile($"gfx/interface/factions/test_mod/{faction.Id}.png")));
        var sprite = PdxParser.Parse(Read("interface/test_mod_factions.gfx")).GetBlock("spriteTypes")!.GetBlock("spriteType")!;
        Assert.Equal(("GFX_faction_logo_" + faction.Id, "2"), (sprite.GetString("name"), sprite.GetString("noOfFrames")));
        Assert.Equal("GFX_faction_logo_" + faction.Id, PdxParser.Parse(Read("common/factions/templates/test_mod_factions.txt")).GetBlock(faction.Id)!.GetString("icon"));
    }

    [Fact]
    public void ABaseGameLeaderIsNotWrittenAndThePageIsTold()
    {
        var project = Project();
        var faction = Add(project, "GER");

        var result = ModExporter.Export(project);

        Assert.False(File.Exists(ModFile("history/countries/GER - Germany.txt")));
        Assert.Contains(result.Warnings, w => w.Contains("GER is a base-game country"));
        Assert.Contains(Issues(project), i => i.Message.Contains("GER is a base-game country") && i.Target.FactionId == faction.Id);
        // the template itself is still written, for script to make later
        Assert.NotNull(PdxParser.Parse(Read("common/factions/templates/test_mod_factions.txt")).GetBlock(faction.Id));
    }

    [Fact]
    public void ProjectFilesKeepFactionsAndOldOnesStillOpen()
    {
        var project = Project();
        var faction = Add(project, "TST", "XYZ");
        AddGoalsAndRules(project, faction);
        project.FactionGoals[0].ScriptDrafts["completed"] = "broken {";

        var json = ProjectFile.Serialize(project);
        var again = ProjectFile.Deserialize(json);

        var read = Assert.Single(again.Factions);
        Assert.Equal(FactionExporter.Preview(faction), FactionExporter.Preview(read));
        Assert.Equal(("TST", true), (read.LeaderTag, read.AtStart));
        Assert.Equal(new[] { "XYZ" }, read.Members);
        Assert.Equal(faction.Goals, read.Goals);
        Assert.Equal(faction.Rules, read.Rules);
        Assert.Equal("broken {", again.FactionGoals[0].ScriptDrafts["completed"]);
        Assert.Equal(FactionExporter.Preview(project.FactionRuleGroups[0].Rules[0]), FactionExporter.Preview(again.FactionRuleGroups[0].Rules[0]));
        Assert.Equal(json, ProjectFile.Serialize(again));

        // a file from before factions
        var old = ProjectFile.Deserialize(ProjectFile.Serialize(new ModProject()).Replace("\"Factions\": null,", ""));
        Assert.Empty(old.Factions);
        Assert.Empty(old.FactionRuleGroups);
    }

    [Fact]
    public void MistakesAreReportedAtTheirItem()
    {
        var project = Project();
        var faction = Add(project, "TST", "XYZ", "CAN", "QQQ", "TST");
        var (goal, manifest, group) = AddGoalsAndRules(project, faction);
        project.Countries.Add(new Country("OVR", "Overlord"));
        project.FindCountry("OVR")!.Subjects.Add(new SubjectRelation { TargetTag = "XYZ" });
        var other = Add(project, "ZZZ", "XYZ");
        var twin = ProjectFactions.Create(project, "", "Twin");
        twin.Id = faction.Id;
        project.Factions.Add(twin);
        var gameId = ProjectFactions.Create(project, "", "Copy");
        gameId.Id = "faction_template_allies";
        project.Factions.Add(gameId);
        faction.Goals.Add(manifest.Id);
        faction.Goals.Add("no_such_goal");
        faction.Rules.Add("no_such_rule");
        ItemScript.SetField(faction, "manifest", goal.Id, "").Do();
        group.Rules[0].Body.GetBlock("modifier")!.Add("not_a_modifier", "1");
        ItemScript.SetField(group.Rules[0], "type", "", "").Do();
        ItemScript.SetField(goal, "category", "", "").Do();
        goal.ScriptDrafts["completed"] = "broken {";
        var leaderless = ProjectFactions.Create(project, "", "Nobody");
        leaderless.AtStart = true;
        project.Factions.Add(leaderless);

        var issues = Issues(project);
        void Has(string text, FactionPart part, string id, HealthSeverity severity = HealthSeverity.Warning) =>
            Assert.True(issues.Any(i => i.Message.Contains(text) && i.Target.FactionPart == part && i.Target.FactionId == id && i.Severity == severity),
                $"No '{text}' at {part} {id} in:\n" + string.Join("\n", issues.Select(i => $"{i.Target.FactionPart} {i.Target.FactionId}: {i.Message}")));

        Has("used more than once", FactionPart.Faction, faction.Id, HealthSeverity.Error);
        Has("The game already has a faction faction_template_allies", FactionPart.Faction, "faction_template_allies", HealthSeverity.Error);
        Has("QQQ is neither the project's nor the game's", FactionPart.Faction, faction.Id);
        Has("TST leads", FactionPart.Faction, faction.Id);
        Has("CAN already starts in the game's faction faction_template_allies", FactionPart.Faction, faction.Id);
        Has("XYZ is a subject of OVR", FactionPart.Faction, faction.Id);
        Has($"XYZ starts in both {faction.Id} and {other.Id}", FactionPart.Faction, other.Id, HealthSeverity.Error);
        Has($"lists the manifest {manifest.Id} as a goal", FactionPart.Faction, faction.Id);
        Has("no_such_goal, which neither", FactionPart.Faction, faction.Id);
        Has("no_such_rule, which neither", FactionPart.Faction, faction.Id);
        Has($"{goal.Id}, which is a goal, not a manifest", FactionPart.Faction, faction.Id);
        Has("has no leader", FactionPart.Faction, leaderless.Id, HealthSeverity.Error);
        Has("has no term", FactionPart.Goal, goal.Id);
        Has("does not parse", FactionPart.Goal, goal.Id, HealthSeverity.Error);
        Has("not_a_modifier", FactionPart.Rule, group.Rules[0].Id);
        Has("has no type", FactionPart.Rule, group.Rules[0].Id);
    }

    [Fact]
    public void ScriptElsewhereIsCheckedAgainstTheFactions()
    {
        var project = Project();
        var faction = Add(project);
        var decision = new Decision { Id = "d" };
        var effect = decision.Body.AddBlock("complete_effect");
        effect.Add("create_faction_from_template", faction.Id).Add("create_faction_from_template", "faction_template_allies")
            .Add("add_faction_goal", "faction_goal_game").Add("set_faction_rule", "nothing_like_it").Add("has_faction_template", "missing_template");
        var category = new DecisionCategory { Id = "c" };
        category.Decisions.Add(decision);
        project.DecisionCategories.Add(category);

        var messages = ProjectHealth.Evaluate(project).Issues.Select(i => i.Message).ToList();

        Assert.Contains(messages, m => m.Contains("the faction rule nothing_like_it"));
        Assert.Contains(messages, m => m.Contains("the faction template missing_template"));
        Assert.DoesNotContain(messages, m => m.Contains(faction.Id) || m.Contains("faction_template_allies") || m.Contains("faction_goal_game"));
    }

    [Fact]
    public void RenamesAreFollowedEverywhere()
    {
        var project = Project();
        var faction = Add(project);
        var (goal, _, group) = AddGoalsAndRules(project, faction);
        var rule = group.Rules[0];
        var decision = new Decision { Id = "d" };
        decision.Body.AddBlock("complete_effect").Add("add_faction_goal", goal.Id).Add("set_faction_rule", rule.Id).Add("create_faction_from_template", faction.Id);
        var category = new DecisionCategory { Id = "c" };
        category.Decisions.Add(decision);
        project.DecisionCategories.Add(category);

        void Rename(ScriptFieldKind kind, string from, string to) =>
            ScriptReferences.RenameCommands(project, kind, from, to).ForEach(c => c.Do());
        Rename(ScriptFieldKind.FactionGoal, goal.Id, "new_goal");
        Rename(ScriptFieldKind.FactionRule, rule.Id, "new_rule");
        Rename(ScriptFieldKind.FactionTemplate, faction.Id, "new_template");

        var text = PdxWriter.Write(decision.Body);
        Assert.Contains("add_faction_goal = new_goal", text);
        Assert.Contains("set_faction_rule = new_rule", text);
        Assert.Contains("create_faction_from_template = new_template", text);
        Assert.Contains("new_goal", faction.Goals);
        Assert.Equal(new[] { "new_rule" }, faction.Rules);
        Assert.Equal("new_rule", ItemScript.GetField(group, "default_rule"));
    }

    [Theory]
    [InlineData("create_faction_from_template = faction_template_x")]
    [InlineData("add_faction_goal_slot = { category = medium_term value = 1 }")]
    [InlineData("set_faction_manifest = faction_manifest_x")]
    [InlineData("leave_faction = yes")]
    [InlineData("faction_manifest_fulfillment > 0.5")]
    [InlineData("has_completed_faction_goal = faction_goal_x")]
    public void EffectsAndTriggersRoundTripAsRows(string script)
    {
        var entry = PdxParser.Parse(script).Entries[0];
        var row = ScriptRowCatalog.Effects.Concat(ScriptRowCatalog.Triggers).Single(t => t.Id == entry.Key);
        var values = row.Read(entry);

        Assert.NotNull(values);
        var written = new PdxBlock();
        written.Entries.Add(row.Build(values));
        Assert.Equal(PdxWriter.Write(PdxParser.Parse(script)), PdxWriter.Write(written));
    }

    [Fact]
    public void ADuplicateHasItsOwnIdAndDoesNotStartTheGame()
    {
        var project = Project();
        var faction = Add(project, "TST", "XYZ");
        faction.Body.Add("name", "MY_KEY");

        var copy = ProjectFactions.Duplicate(project, faction);

        Assert.Equal(faction.Id + "_copy", copy.Id);
        Assert.False(copy.AtStart);
        Assert.Equal(copy.Id, copy.NameKey);
        Assert.Equal(faction.Members, copy.Members);
    }

    [Fact]
    public void ImportReadsAModsFactions()
    {
        Put("other/common/factions/templates/t.txt", "TST_alliance = {\n name = TST_ALLIANCE_NAME\n icon = GFX_own_logo\n manifest = TST_manifest\n goals = { TST_goal faction_goal_game }\n default_rules = { TST_rule }\n visible = { always = no }\n}\n");
        Put("other/common/factions/goals/g.txt", "TST_goal = { name = TST_goal_title description = TST_goal_text category = medium_term completed = { always = yes } }\nTST_manifest = { name = TST_manifest_title is_manifest = yes ratio_progress = { total_amount = 1 completed_amount = 1 } }\n");
        Put("other/common/factions/rules/r.txt", "TST_rule = { type = joining_rules trigger = { is_subject = no } }\nTST_loose = { type = dismissal_rules }\n");
        Put("other/common/factions/rules/groups/rg.txt", "TST_group = { default_rule = TST_rule rules = { TST_rule } }\n");
        Put("other/interface/f.gfx", "spriteTypes = { spriteType = { name = \"GFX_own_logo\" texturefile = \"gfx/own.dds\" noOfFrames = 2 } }");
        Put("other/gfx/own.dds", "x");
        Put("other/common/country_tags/t.txt", "TST = \"countries/Testland.txt\"\nXYZ = \"countries/Xyz.txt\"\n");
        Put("other/common/countries/Testland.txt", "color = { 1 2 3 }\n");
        Put("other/common/countries/Xyz.txt", "color = { 1 2 3 }\n");
        Put("other/history/countries/TST - Testland.txt", "capital = 1\ncreate_faction_from_template = TST_alliance\nadd_to_faction = TST\nadd_to_faction = XYZ\nset_war_support = 0.5\n");
        Put("other/localisation/english/f_l_english.yml", "l_english:\n TST_ALLIANCE_NAME:0 \"Testland Alliance\"\n TST_goal_title:0 \"Hold out\"\n TST_rule:0 \"Not subjects\"\n");

        var project = ModImporter.ImportFolder(Path.Combine(_root, "other")).Project;

        var faction = Assert.Single(project.Factions);
        Assert.Equal(("Testland Alliance", "TST", true), (faction.Name, faction.LeaderTag, faction.AtStart));
        Assert.Equal(new[] { "XYZ" }, faction.Members);
        Assert.Equal(new[] { "TST_goal", "faction_goal_game" }, faction.Goals);
        Assert.Equal(new[] { "TST_rule" }, faction.Rules);
        Assert.EndsWith("own.dds", faction.Image);
        Assert.Equal("TST_ALLIANCE_NAME", faction.NameKey);
        Assert.Equal("Hold out", project.FactionGoals.Single(g => g.Id == "TST_goal").Name);
        Assert.True(project.FactionGoals.Single(g => g.Id == "TST_manifest").IsManifest);
        var group = project.FactionRuleGroups.Single(g => g.Id == "TST_group");
        Assert.Equal(("Not subjects", "TST_rule"), (group.Rules.Single().Name, ItemScript.GetField(group, "default_rule")));
        Assert.Contains(project.FactionRuleGroups, g => g.Rules.Any(r => r.Id == "TST_loose"));
        // the history lines moved to the faction, so export writes them once
        var history = project.FindCountry("TST")!.HistoryScript;
        Assert.DoesNotContain("faction", history);
        var block = PdxParser.Parse(FactionExporter.Preview(faction)).GetBlock("TST_alliance")!;
        Assert.Equal(("TST_ALLIANCE_NAME", "no"), (block.GetString("name"), block.GetBlock("visible")!.GetString("always")));
    }
}
