using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Projects;
using HOI4Builder.Core.Script;
using Xunit;

namespace HOI4Builder.Core.Tests;

public sealed class BalanceTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "hoi4builder-balance-tests-" + Guid.NewGuid().ToString("N"));

    public BalanceTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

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
        Put("hoi4/common/bop/GER.txt", "GER_game_bop = { initial_value = 0 left_side = GER_l right_side = GER_r range = { id = GER_mid min = -0.1 max = 0.1 } side = { id = GER_l range = { id = GER_l_range min = -1 max = -0.1 } } side = { id = GER_r } }\n");
        Put("hoi4/common/decisions/categories/a.txt", "game_category = { }\n");
        Put("hoi4/documentation/modifiers_documentation.md", "## stability_factor\n* Number with 2 decimal places\n* **Categories**: country\n");
        Put("hoi4/interface/a.gfx", "spriteTypes = { spriteType = { name = \"GFX_bop_SWI_centralization_council_side\" texturefile = \"gfx/a.dds\" } spriteType = { name = \"GFX_bop_SWI_centralization_canton_side\" texturefile = \"gfx/a.dds\" } }\n");
        TestGame.WriteNames(Path.Combine(_root, "hoi4"));
        var project = ModProject.CreateNew("Test Mod", "test_mod", "1.20.*", Path.Combine(_root, "mod"));
        project.GameInstallFolder = Path.Combine(_root, "hoi4");
        return project;
    }

    private static BalanceOfPower Add(ModProject project, string tag = "GER", string name = "Crown")
    {
        var balance = ProjectBalances.Create(project, tag, name);
        balance.StartsActive = true;
        project.Balances.Add(balance);
        return balance;
    }

    private static List<string> Issues(ModProject project) =>
        ProjectHealth.Evaluate(project).Issues.Where(i => i.Target.Area == HealthArea.Balance).Select(i => i.Message).ToList();

    private static void Set(ScriptItem item, string key, string value) => ItemScript.SetField(item, key, value, "").Do();

    [Fact]
    public void ANewBalanceHasNoIssuesAndCoversEverything()
    {
        var project = Project();
        var balance = Add(project);

        Assert.Empty(Issues(project));
        Assert.Empty(ProjectBalances.Gaps(ProjectBalances.Together(balance)));
        Assert.Equal("GER_crown", balance.Id);
        Assert.Equal(balance.Items.Count(), balance.Items.Select(i => i.Id).Distinct().Count());
    }

    [Fact]
    public void ExportWritesTheGamesFormat()
    {
        var project = Project();
        var balance = Add(project);
        balance.Middle[0].Body.AddBlock("modifier").Add("stability_factor", "0.1");
        Set(balance, "decision_category", "game_category");

        ModExporter.Export(project);

        var text = Read("common/bop/test_mod_bop.txt");
        Assert.StartsWith(CountryExporter.GeneratedMarker, text);
        var block = PdxParser.Parse(text).GetBlock("GER_crown")!;
        Assert.Equal("0", block.GetString("initial_value"));
        Assert.Equal("GER_crown_left_side", block.GetString("left_side"));
        Assert.Equal("game_category", block.GetString("decision_category"));
        Assert.Equal("0.1", block.GetBlock("range")!.GetBlock("modifier")!.GetString("stability_factor"));
        var sides = block.FindAll("side").Select(e => (PdxBlock)e.Value).ToList();
        Assert.Equal(new[] { "GER_crown_left_side", "GER_crown_right_side" }, sides.Select(s => s.GetString("id")));
        Assert.Equal(new[] { "-1", "-0.5" }, sides[0].FindAll("range").Select(e => ((PdxBlock)e.Value).GetString("min")));
        Assert.Contains(" GER_crown:0 \"Crown\"", Read("localisation/english/test_mod_bop_l_english.yml"));
        Assert.Contains(" GER_crown_middle:0 \"Balanced\"", Read("localisation/english/test_mod_bop_l_english.yml"));
    }

    [Fact]
    public void ABaseGameCountryStartsItWithAnOnAction()
    {
        var project = Project();
        Add(project);

        ModExporter.Export(project);

        var effect = PdxParser.Parse(Read("common/on_actions/test_mod_bop.txt")).GetBlock("on_actions")!.GetBlock("on_startup")!.GetBlock("effect")!;
        Assert.Equal("GER_crown", effect.GetBlock("GER")!.GetBlock("set_power_balance")!.GetString("id"));
    }

    [Fact]
    public void TheModsOwnCountryStartsItInItsHistory()
    {
        var project = Project();
        var country = new Country("TST", "Testland");
        project.Countries.Add(country);
        Add(project, "TST");

        ModExporter.Export(project);

        var history = PdxParser.Parse(Read("history/countries/TST - Testland.txt"));
        Assert.Equal("TST_crown", history.GetBlock("set_power_balance")!.GetString("id"));
        Assert.Equal("yes", history.GetBlock("set_power_balance")!.GetString("set_default"));
        Assert.False(File.Exists(ModFile("common/on_actions/test_mod_bop.txt")));
    }

    [Fact]
    public void AProjectWithoutBalancesExportsNothingNew()
    {
        var project = Project();
        project.Countries.Add(new Country("TST", "Testland"));
        ModExporter.Export(project);

        Assert.False(Directory.Exists(ModFile("common/bop")));
        Assert.DoesNotContain("power_balance", Read("history/countries/TST - Testland.txt"));
        Assert.Contains("\"Balances\": null", ProjectFile.Serialize(project));
    }

    [Fact]
    public void FilesNotNeededAnyMoreAreMovedToTheBackupFolder()
    {
        var project = Project();
        Add(project);
        ModExporter.Export(project);
        project.Balances.Clear();
        ModExporter.Export(project);

        foreach (var file in BalanceExporter.PossibleFiles(project))
            Assert.False(File.Exists(ModFile(file)));
        Assert.Empty(Directory.EnumerateFiles(ModFile(""), "*bop*", SearchOption.AllDirectories));
    }

    [Fact]
    public void AnIconFromThisComputerIsCopiedAndRegistered()
    {
        var project = Project();
        var balance = Add(project);
        Put("crown.PNG", "image");
        balance.Left!.Image = Path.Combine(_root, "crown.PNG");

        ModExporter.Export(project);

        Assert.True(File.Exists(ModFile("gfx/interface/bop/test_mod/GER_crown_left_side.png")));
        Assert.Contains("GFX_bop_GER_crown_left_side", Read("interface/test_mod_bop.gfx"));
        var side = (PdxBlock)PdxParser.Parse(Read("common/bop/test_mod_bop.txt")).GetBlock("GER_crown")!.Find("side")!.Value;
        Assert.Equal("GFX_bop_GER_crown_left_side", side.GetString("icon"));
    }

    [Fact]
    public void ProjectFilesKeepBalancesAndOldOnesStillOpen()
    {
        var project = Project();
        var balance = Add(project);
        balance.Sides[0].Ranges[0].Body.AddBlock("on_activate").Add("add_stability", "0.1");
        balance.Sides[0].Ranges[0].ScriptDrafts["modifier"] = "broken {";

        var json = ProjectFile.Serialize(project);
        var again = ProjectFile.Deserialize(json);

        var read = Assert.Single(again.Balances);
        Assert.Equal(BalanceExporter.Preview(balance), BalanceExporter.Preview(read));
        Assert.Equal(("GER", true), (read.CountryTag, read.StartsActive));
        Assert.Equal("broken {", read.Sides[0].Ranges[0].ScriptDrafts["modifier"]);
        Assert.Equal(json, ProjectFile.Serialize(again));

        Assert.Empty(ProjectFile.Deserialize(ProjectFile.Serialize(new ModProject())).Balances);
    }

    [Theory]
    [InlineData("initial_value", "1.5", "must be from -1 to 1")]
    [InlineData("left_side", "", "has no left side")]
    [InlineData("right_side", "GER_r", "not one of its sides")]
    [InlineData("decision_category", "no_category", "the decision category no_category")]
    public void BadFieldsAreReported(string key, string value, string message)
    {
        var project = Project();
        Set(Add(project), key, value);

        Assert.Contains(Issues(project), m => m.Contains(message));
    }

    [Theory]
    [InlineData("max", "-0.4", "overlap")]
    [InlineData("max", "-0.6", "covers -0.6 to -0.5")]
    [InlineData("min", "-1.2", "only goes from -1 to 1")]
    [InlineData("min", "-0.4", "begins at -0.4 but ends at -0.5")]
    [InlineData("min", "", "needs numbers")]
    public void BadLimitsAreReported(string key, string value, string message)
    {
        var project = Project();
        var range = Add(project).Left!.Ranges[0];
        Set(range, key, value);

        Assert.Contains(Issues(project), m => m.Contains(message));
    }

    [Fact]
    public void OtherMistakesAreReportedAtTheirPart()
    {
        var project = Project();
        var balance = Add(project, "ZZZ");
        Add(project, "ZZZ");
        var range = balance.Right!.Ranges[1];
        range.Name = "";
        range.Body.AddBlock("modifier").Add("stabillity", "0.1");
        range.ScriptDrafts["on_activate"] = "{";
        balance.Left!.Ranges[0].Body.AddBlock("on_activate").AddBlock("add_power_balance_value").Add("id", "nothing").Add("value", "0.1");

        var issues = ProjectHealth.Evaluate(project).Issues.Where(i => i.Target.BalanceId == balance.Id).ToList();
        void Has(string text, string? part) => Assert.Contains(issues, i => i.Message.Contains(text) && i.Target.BalancePartId == part);
        Has("the country ZZZ", null);
        Has("modifier stabillity", range.Id);
        Has("does not parse", range.Id);
        Has("has no name", range.Id);
        Has("the balance of power nothing", balance.Left.Ranges[0].Id);
        Assert.Contains(Issues(project), m => m.Contains("ZZZ starts with 2 balances"));
    }

    [Fact]
    public void RepeatedAndGameIdsAreReported()
    {
        var project = Project();
        var balance = Add(project);
        balance.Right!.Ranges[0].Id = balance.Middle[0].Id;
        project.Balances.Add(balance.Copy());
        project.Balances.Add(new BalanceOfPower { Id = "GER_game_bop" });

        var issues = Issues(project);
        Assert.Contains(issues, m => m.Contains("is used 2 times"));
        Assert.Contains(issues, m => m.Contains("used more than once; only the first"));
        Assert.Contains(issues, m => m.Contains("The game already has a balance of power GER_game_bop"));
    }

    [Fact]
    public void ABalanceNothingStartsIsReportedUntilScriptStartsIt()
    {
        var project = Project();
        var balance = Add(project);
        balance.StartsActive = false;
        Assert.Contains(Issues(project), m => m.Contains("Nothing starts"));

        var e = new ModEvent { Id = "test.1" };
        e.Body.AddBlock("immediate").AddBlock("set_power_balance").Add("id", balance.Id);
        project.Events.Add(e);
        Assert.Empty(Issues(project));
    }

    [Fact]
    public void ASideThatComesInLaterIsCheckedInThatPlace()
    {
        var project = Project();
        var balance = Add(project);
        var side = balance.Right!.Copy();
        side.Id = "GER_third";
        side.Name = "Third";
        foreach (var r in side.Ranges)
            r.Id += "_third";
        balance.Sides.Add(side);
        Assert.Empty(Issues(project));

        Set(side.Ranges[0], "max", "0.6");
        Assert.Contains(Issues(project), m => m.Contains("overlap"));
    }

    [Fact]
    public void RenamesAreFollowedByAllScript()
    {
        var project = Project();
        var balance = Add(project);
        var decision = new Decision { Id = "d" };
        decision.Body.AddBlock("available").AddBlock("is_power_balance_side_active").Add("id", balance.Id).Add("side", balance.Left!.Id);
        decision.Body.AddBlock("complete_effect").AddBlock("set_power_balance").Add("id", balance.Id).Add("left_side", balance.Left.Id);
        decision.Body.AddBlock("visible").AddBlock("power_balance_value").Add("id", balance.Id).Add("value", "0.5", PdxOperator.Greater);
        var category = new DecisionCategory { Id = "c" };
        category.Decisions.Add(decision);
        project.DecisionCategories.Add(category);
        Set(balance, "decision_category", "c");

        void Rename(ScriptFieldKind kind, string from, string to) =>
            ScriptReferences.RenameCommands(project, kind, from, to).ForEach(c => c.Do());
        Rename(ScriptFieldKind.BalanceSide, balance.Left.Id, "new_side");
        Rename(ScriptFieldKind.Balance, balance.Id, "new_balance");
        Rename(ScriptFieldKind.DecisionCategory, "c", "new_category");

        var text = PdxWriter.Write(decision.Body);
        Assert.DoesNotContain("GER_crown", text);
        Assert.Equal(3, text.Split("new_balance").Length - 1);
        Assert.Equal("new_side", ItemScript.GetField(balance, "left_side"));
        Assert.Equal("new_category", ItemScript.GetField(balance, "decision_category"));
    }

    [Theory]
    [InlineData("power_balance_value = { id = a value > 0.5 }", "power_balance_value")]
    [InlineData("power_balance_weekly_change = { id = a value < 0.5 }", "power_balance_weekly_change")]
    [InlineData("is_power_balance_in_range = { id = a range = b }", "is_power_balance_in_range")]
    [InlineData("has_power_balance = { id = a }", "has_power_balance")]
    [InlineData("set_power_balance = { id = a left_side = l right_side = r set_value = -0.15 }", "set_power_balance")]
    [InlineData("add_power_balance_value = { id = a value = 0.1 tooltip_side = l }", "add_power_balance_value")]
    public void EffectsAndTriggersRoundTripAsRows(string script, string type)
    {
        var entry = PdxParser.Parse(script).Entries[0];
        var row = ScriptRowCatalog.Effects.Concat(ScriptRowCatalog.Triggers).Single(t => t.Id == type);
        var values = row.Read(entry);

        Assert.NotNull(values);
        var written = new PdxBlock();
        written.Entries.Add(row.Build(values));
        Assert.Equal(PdxWriter.Write(PdxParser.Parse(script)), PdxWriter.Write(written));
    }

    [Fact]
    public void MovingALimitMovesTheNeighbourAndUndoes()
    {
        var project = Project();
        var balance = Add(project);
        var (high, low) = (balance.Left!.Ranges[0], balance.Left.Ranges[1]);

        project.History.Execute(ProjectBalances.SetLimit(balance, high, "max", "-0.7"));
        Assert.Equal(("-0.7", "-0.7"), (ItemScript.GetField(high, "max"), ItemScript.GetField(low, "min")));
        project.History.Execute(ProjectBalances.SetLimit(balance, balance.Middle[0], "min", "-0.2"));
        Assert.Equal(-0.2, low.Max);
        Assert.Empty(Issues(project));

        project.History.Undo();
        project.History.Undo();
        Assert.Equal((-0.5, -0.5, -0.1), (high.Max, low.Min, low.Max));
    }

    [Fact]
    public void AddingARangeSplitsTheSelectedOneOrFillsAGap()
    {
        var project = Project();
        var balance = Add(project);
        var half = balance.Right!.Ranges[0];

        var (split, command) = ProjectBalances.AddRange(project, balance, balance.Right, half, "New");
        project.History.Execute(command);
        Assert.Equal((0.1, 0.3, 0.3, 0.5), (half.Min, half.Max, split.Min, split.Max));
        Assert.Equal(1, balance.Right.Ranges.IndexOf(split));

        balance.Left!.Ranges.RemoveAt(0);
        (split, command) = ProjectBalances.AddRange(project, balance, balance.Left, null, "New");
        project.History.Execute(command);
        Assert.Equal((-1, -0.5), (split.Min, split.Max));

        project.History.Undo();
        project.History.Undo();
        Assert.Equal((0.1, 0.5), (half.Min, half.Max));
    }

    [Fact]
    public void SidesSwapPlaces()
    {
        var project = Project();
        var balance = Add(project);
        var (left, right) = (balance.Left!, balance.Right!);

        project.History.Execute(ProjectBalances.SetPlace(balance, left, ProjectBalances.Place.Right));
        Assert.Equal((right, left), (balance.Left, balance.Right));
        project.History.Execute(ProjectBalances.SetPlace(balance, left, ProjectBalances.Place.None));
        Assert.Equal((right, null), (balance.Left, balance.Right));
        project.History.Undo();
        project.History.Undo();
        Assert.Equal((left, right), (balance.Left, balance.Right));
    }

    [Fact]
    public void ADuplicateHasItsOwnIds()
    {
        var project = Project();
        var balance = Add(project);
        balance.Middle[0].Body.AddBlock("on_activate").AddBlock("add_power_balance_value").Add("id", balance.Id).Add("value", "0.1").Add("tooltip_side", balance.Left!.Id);

        var copy = ProjectBalances.Duplicate(project, balance);
        project.Balances.Add(copy);

        Assert.Empty(copy.Items.Select(i => i.Id).Intersect(balance.Items.Select(i => i.Id)));
        Assert.Equal("GER_crown_2_left_side", copy.Left!.Id);
        Assert.NotNull(copy.Right);
        Assert.DoesNotContain("id = GER_crown\n", BalanceExporter.Preview(copy));
        Assert.Contains("tooltip_side = GER_crown_2_left_side", BalanceExporter.Preview(copy));
        Assert.Contains("tooltip_side = GER_crown_left_side", BalanceExporter.Preview(balance));
    }

    [Fact]
    public void ImportReadsAModsBalances()
    {
        Put("other/common/bop/b.txt", "TST_bop = {\n initial_value = 0.2\n left_side = L\n right_side = R\n range = { id = M min = -0.1 max = 0.1 }\n side = { id = L icon = GFX_own range = { id = LR min = -1 max = -0.1 on_activate = { add_stability = 0.1 } } }\n side = { id = R icon = GFX_game range = { id = RR min = 0.1 max = 1 rule = { x = yes } } }\n}\nFRA_bop = { initial_value = 0 }\n");
        Put("other/interface/b.gfx", "spriteTypes = { spriteType = { name = \"GFX_own\" texturefile = \"gfx/own.dds\" } }");
        Put("other/gfx/own.dds", "x");
        Put("other/history/countries/TST - Testland.txt", "capital = 1\nset_power_balance = { id = TST_bop set_default = yes }\n");
        Put("other/localisation/english/b_l_english.yml", "l_english:\n TST_bop:0 \"The balance\"\n LR:0 \"Far left\"\n");

        var project = ModImporter.ImportFolder(Path.Combine(_root, "other")).Project;

        Assert.Equal(new[] { "TST_bop", "FRA_bop" }, project.Balances.Select(b => b.Id));
        var balance = project.Balances[0];
        Assert.Equal(("The balance", "TST"), (balance.Name, balance.CountryTag));
        Assert.Equal("FRA", project.Balances[1].CountryTag);
        Assert.Equal("Far left", balance.Left!.Ranges[0].Name);
        Assert.EndsWith("own.dds", balance.Left.Image);
        Assert.Equal("GFX_game", ItemScript.GetField(balance.Right!, "icon"));
        var block = PdxParser.Parse(BalanceExporter.Preview(balance)).GetBlock("TST_bop")!;
        var right = (PdxBlock)block.FindAll("side").Last().Value;
        Assert.Equal("yes", right.GetBlock("range")!.GetBlock("rule")!.GetString("x"));
        // either the country's imported script or the switch starts it, not both
        var script = project.FindCountry("TST")?.HistoryScript.Contains("TST_bop") == true;
        Assert.NotEqual(script, balance.StartsActive);
    }
}
