using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Projects;
using HOI4Builder.Core.Script;
using Xunit;

namespace HOI4Builder.Core.Tests;

public sealed class IdeologyTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "hoi4builder-ideology-tests-" + Guid.NewGuid().ToString("N"));

    public IdeologyTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    // a trimmed copy of the game's 00_ideologies.txt
    private const string GameScript = """
        ideologies = {
            democratic = {
                types = {
                    conservatism = { }
                    liberalism = { }
                }
                dynamic_faction_names = { "FACTION_NAME_DEMOCRATIC_1" }
                color = { 0 0 255 }
                rules = {
                    can_force_government = yes
                    can_puppet = no
                }
                can_host_government_in_exile = yes
                war_impact_on_world_tension = 0.25
                faction_impact_on_world_tension = 0.1
                modifiers = { generate_wargoal_tension = 1.00 }
                ai_democratic = yes
            }
            fascism = {
                types = {
                    nazism = { }
                    fascism_ideology = { can_be_randomly_selected = no }
                }
                color = { 150 75 0 }
                can_collaborate = yes
                ai_fascist = yes
            }
        }
        """;

    private string Install()
    {
        var install = Path.Combine(_root, "hoi4");
        Directory.CreateDirectory(Path.Combine(install, "common", "ideologies"));
        File.WriteAllText(Path.Combine(install, "common", "ideologies", "00_ideologies.txt"), GameScript);
        Directory.CreateDirectory(Path.Combine(install, "localisation", "english"));
        File.WriteAllText(Path.Combine(install, "localisation", "english", "parties_l_english.yml"),
            "﻿l_english:\n democratic: \"Democratic\"\n democratic_noun: \"Democracy\"\n conservatism: \"Conservatism\"\n");
        return install;
    }

    private ModProject Project(bool withInstall = true)
    {
        var project = ModProject.CreateNew("Test Mod", "test_mod", "1.19.*", Path.Combine(_root, "mod"));
        if (withInstall)
            project.GameInstallFolder = Install();
        return project;
    }

    private string ModFile(string relative) =>
        Path.Combine(_root, "mod", "test_mod", relative.Replace('/', Path.DirectorySeparatorChar));

    private static IdeologyGroup Monarchism()
    {
        var g = new IdeologyGroup("monarchism") { Name = "Monarchist", Noun = "Monarchy", AiBehaviour = "ai_neutral", Color = new Rgb(200, 150, 0) };
        g.SubIdeologies.Add(new SubIdeology("absolutism") { Name = "Absolutism", Description = "One ruler." });
        g.SubIdeologies.Add(new SubIdeology("constitutional_monarchy") { CanBeRandomlySelected = false });
        g.Rules["can_puppet"] = true;
        return g;
    }

    // load the game's definitions into the project, like "Load from game" does
    private static void LoadBase(ModProject project)
    {
        var game = GameIdeologies.Load(project.GameInstallFolder, new List<string>())!;
        var gameIds = game.Groups.Select(g => g.Id).ToHashSet();
        var mine = project.Ideologies.Where(g => !gameIds.Contains(g.Id)).ToList();
        project.Ideologies.Clear();
        project.Ideologies.AddRange(game.Groups);
        project.Ideologies.AddRange(mine);
    }

    // ---- mapper ----

    [Fact]
    public void ReadsKnownFieldsAndKeepsTheRest()
    {
        var groups = IdeologyMapper.Read(PdxParser.Parse(GameScript));

        var demo = groups[0];
        Assert.Equal("democratic", demo.Id);
        Assert.Equal(new[] { "conservatism", "liberalism" }, demo.SubIdeologyIds);
        Assert.Equal(new Rgb(0, 0, 255), demo.Color);
        Assert.True(demo.Rules["can_force_government"]);
        Assert.False(demo.Rules["can_puppet"]);
        Assert.True(demo.CanHostGovernmentInExile);
        Assert.Equal("ai_democratic", demo.AiBehaviour);
        Assert.Equal(0.25, demo.WarImpactOnWorldTension);
        Assert.Contains("dynamic_faction_names", demo.ExtraScript);
        Assert.Contains("generate_wargoal_tension", demo.ExtraScript);

        var fascism = groups[1];
        Assert.False(fascism.SubIdeologies[1].CanBeRandomlySelected);
        Assert.True(fascism.CanCollaborate);
    }

    [Fact]
    public void WritingAndReadingAgainGivesTheSameDefinitions()
    {
        var first = IdeologyMapper.Read(PdxParser.Parse(GameScript));
        var again = IdeologyMapper.Read(PdxParser.Parse(IdeologyMapper.Write(first)));

        Assert.Equal(first.Select(IdeologyMapper.Normalize), again.Select(IdeologyMapper.Normalize));
    }

    [Fact]
    public void LocalisationFillsNames()
    {
        var project = Project();
        var game = GameIdeologies.Load(project.GameInstallFolder, new List<string>())!;

        var demo = game.Find("democratic")!;
        Assert.Equal("Democratic", demo.Name);
        Assert.Equal("Democracy", demo.Noun);
        Assert.Equal("Conservatism", demo.SubIdeologies[0].Name);
    }

    // ---- export ----

    [Fact]
    public void ModsOwnIdeologyGoesInItsOwnFile()
    {
        var project = Project();
        project.Ideologies.Add(Monarchism());

        var result = ModExporter.Export(project);

        Assert.Empty(result.Warnings);
        Assert.False(File.Exists(ModFile("common/ideologies/00_ideologies.txt")));

        var text = File.ReadAllText(ModFile("common/ideologies/test_mod_ideologies.txt"));
        Assert.StartsWith(CountryExporter.GeneratedMarker + "\n", text);
        var written = Assert.Single(IdeologyMapper.Read(PdxParser.Parse(text)));
        Assert.Equal(IdeologyMapper.Normalize(Monarchism()), IdeologyMapper.Normalize(written));
        Assert.DoesNotContain("democratic", text);
    }

    [Fact]
    public void ModsOwnIdeologyGetsLocalisation()
    {
        var project = Project();
        project.Ideologies.Add(Monarchism());

        ModExporter.Export(project);
        var loc = File.ReadAllText(ModFile("localisation/english/test_mod_ideologies_l_english.yml"));

        Assert.Contains(" monarchism:0 \"Monarchist\"\n", loc);
        Assert.Contains(" monarchism_noun:0 \"Monarchy\"\n", loc);
        Assert.Contains(" monarchism_drift:0 \"Daily Monarchy Support\"\n", loc);
        Assert.Contains(" monarchism_acceptance:0 \"Acceptance of Monarchist Diplomacy\"\n", loc);
        Assert.Contains(" absolutism:0 \"Absolutism\"\n", loc);
        Assert.Contains(" absolutism_desc:0 \"One ruler.\"\n", loc);
        Assert.Contains(" constitutional_monarchy:0 \"constitutional_monarchy\"\n", loc);
    }

    [Fact]
    public void UnchangedBaseIdeologiesAreNotWritten()
    {
        var project = Project();
        LoadBase(project);

        var result = ModExporter.Export(project);

        Assert.Empty(result.Warnings);
        Assert.False(Directory.Exists(ModFile("common/ideologies")));
        Assert.False(File.Exists(ModFile("localisation/english/replace/test_mod_ideologies_l_english.yml")));
    }

    [Fact]
    public void ChangedBaseIdeologyReplacesTheGamesFileWithEveryIdeology()
    {
        var project = Project();
        LoadBase(project);
        project.FindIdeology("democratic")!.Rules["can_puppet"] = true;
        project.Ideologies.Add(Monarchism());

        var result = ModExporter.Export(project);

        Assert.Contains(result.Warnings, w => w.StartsWith("democratic differ from the game's"));
        Assert.False(File.Exists(ModFile("common/ideologies/test_mod_ideologies.txt")));

        var written = IdeologyMapper.Read(PdxParser.Parse(File.ReadAllText(ModFile("common/ideologies/00_ideologies.txt"))));
        Assert.Equal(new[] { "democratic", "fascism", "monarchism" }, written.Select(g => g.Id));
        Assert.True(written[0].Rules["can_puppet"]);
        Assert.Contains("generate_wargoal_tension", written[0].ExtraScript);   // kept from the game
    }

    [Fact]
    public void BareBaseIdeologyIsTakenFromTheGameWhenTheFileIsReplaced()
    {
        var project = Project();
        LoadBase(project);
        project.FindIdeology("democratic")!.Color = new Rgb(1, 2, 3);
        // fascism known only by id, as in a new project
        var index = project.Ideologies.FindIndex(g => g.Id == "fascism");
        project.Ideologies[index] = new IdeologyGroup("fascism");

        ModExporter.Export(project);
        var written = IdeologyMapper.Read(PdxParser.Parse(File.ReadAllText(ModFile("common/ideologies/00_ideologies.txt"))));

        Assert.Equal(new[] { "nazism", "fascism_ideology" }, written[1].SubIdeologyIds);
    }

    [Fact]
    public void RenamedBaseIdeologyGoesToTheReplaceFolder()
    {
        var project = Project();
        LoadBase(project);
        project.FindIdeology("democratic")!.Name = "Liberal Democratic";

        ModExporter.Export(project);
        var loc = File.ReadAllText(ModFile("localisation/english/replace/test_mod_ideologies_l_english.yml"));

        Assert.Equal("l_english:\n democratic:0 \"Liberal Democratic\"\n", loc.TrimStart('﻿'));
        Assert.False(File.Exists(ModFile("common/ideologies/00_ideologies.txt")));   // only text changed
    }

    [Fact]
    public void WithoutInstallFolderBaseChangesWarnAndAreNotWritten()
    {
        var project = Project(withInstall: false);
        var demo = project.FindIdeology("democratic")!;
        demo.SubIdeologies.Add(new SubIdeology("conservatism"));

        var result = ModExporter.Export(project);

        Assert.Contains(result.Warnings, w => w.Contains("set the HOI4 install folder"));
        Assert.False(Directory.Exists(ModFile("common/ideologies")));
    }

    [Fact]
    public void RevertingABaseChangeRetiresTheReplacedFile()
    {
        var project = Project();
        LoadBase(project);
        var demo = project.FindIdeology("democratic")!;
        demo.Rules["can_puppet"] = true;
        ModExporter.Export(project);

        demo.Rules["can_puppet"] = false;
        var result = ModExporter.Export(project);

        Assert.False(File.Exists(ModFile("common/ideologies/00_ideologies.txt")));
        Assert.True(File.Exists(ExportBackup.PathFor(ModFile(""), ModFile("common/ideologies/00_ideologies.txt"))));
        Assert.Contains(result.Warnings, w => w.StartsWith("Retired common/ideologies/00_ideologies.txt"));
    }

    [Fact]
    public void HandWrittenGameFileIsNeverRetired()
    {
        var project = Project();
        var file = ModFile("common/ideologies/00_ideologies.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "ideologies = { }\n");

        ModExporter.Export(project);

        Assert.True(File.Exists(file));
    }

    // ---- project file ----

    [Fact]
    public void FullIdeologyRoundTripsThroughTheProjectFile()
    {
        var project = Project(withInstall: false);
        var g = Monarchism();
        g.Description = "Rule by a monarch";
        g.CanHostGovernmentInExile = false;
        g.WarImpactOnWorldTension = 0.5;
        g.ExtraScript = "modifiers = { stability_factor = 0.1 }";
        project.Ideologies.Add(g);

        var path = Path.Combine(_root, "p.modpr");
        ProjectFile.Save(project, path);
        var loaded = ProjectFile.Load(path).FindIdeology("monarchism")!;

        Assert.Equal(IdeologyMapper.Normalize(g), IdeologyMapper.Normalize(loaded));
        Assert.Equal("Monarchy", loaded.Noun);
        Assert.Equal("Rule by a monarch", loaded.Description);
        Assert.Equal("One ruler.", loaded.SubIdeologies[0].Description);
    }

    [Fact]
    public void OldProjectFilesWithPlainSubIdeologiesStillLoad()
    {
        var path = Path.Combine(_root, "old.modpr");
        var project = Project(withInstall: false);
        ProjectFile.Save(project, path);

        var json = File.ReadAllText(path);
        var start = json.IndexOf("\"Ideologies\"", StringComparison.Ordinal);
        // swap the whole ideology list for the old format
        var listEnd = FindListEnd(json, json.IndexOf('[', start));
        json = json[..start] + "\"Ideologies\": [ { \"Id\": \"monarchism\", \"SubIdeologies\": [ \"absolutism\" ] } ]" + json[(listEnd + 1)..];
        File.WriteAllText(path, json);

        var loaded = Assert.Single(ProjectFile.Load(path).Ideologies);
        Assert.Equal("absolutism", Assert.Single(loaded.SubIdeologies).Id);
    }

    private static int FindListEnd(string json, int open)
    {
        int depth = 0;
        for (int i = open; i < json.Length; i++)
        {
            if (json[i] == '[') depth++;
            else if (json[i] == ']' && --depth == 0) return i;
        }
        throw new InvalidOperationException();
    }

    // ---- health ----

    [Fact]
    public void HealthChecksIdeologies()
    {
        var project = Project(withInstall: false);
        var bad = new IdeologyGroup("Bad-Id");
        project.Ideologies.Add(bad);
        var g = Monarchism();
        g.SubIdeologies.Add(new SubIdeology("absolutism"));
        g.ExtraScript = "modifiers = {";
        project.Ideologies.Add(g);

        var issues = ProjectHealth.Evaluate(project).Issues;

        Assert.Contains(issues, i => i.Severity == HealthSeverity.Error && i.Message.Contains("'Bad-Id'"));
        Assert.Contains(issues, i => i.Severity == HealthSeverity.Error && i.Message.Contains("Bad-Id has no sub-ideologies"));
        Assert.Contains(issues, i => i.Severity == HealthSeverity.Error && i.Message.Contains("absolutism appears 2 times"));
        Assert.Contains(issues, i => i.Severity == HealthSeverity.Error && i.Message.Contains("advanced script of monarchism"));
        Assert.Contains(issues, i => i.Target == new HealthTarget(HealthArea.Ideology, IdeologyId: "monarchism"));
    }

    // the project that crashed the game: democratic with only conservatism, not randomly selectable
    private ModProject CrashingProject()
    {
        var project = Project();
        LoadBase(project);
        var index = project.Ideologies.FindIndex(g => g.Id == "democratic");
        var partial = new IdeologyGroup("democratic");
        partial.SubIdeologies.Add(new SubIdeology("conservatism") { CanBeRandomlySelected = false });
        project.Ideologies[index] = partial;
        return project;
    }

    [Fact]
    public void IdeologyWithoutARandomlySelectableSubIdeologyIsNotExported()
    {
        var project = CrashingProject();

        var result = ModExporter.Export(project);

        Assert.False(File.Exists(ModFile("common/ideologies/00_ideologies.txt")));
        Assert.Contains(result.Warnings, w => w.StartsWith("Ideologies were not exported") && w.Contains("democratic"));
    }

    [Fact]
    public void HealthFlagsAnIdeologyThatCrashesTheGame()
    {
        var issues = ProjectHealth.Evaluate(CrashingProject()).Errors;

        Assert.Contains(issues, i => i.Message.StartsWith("No sub-ideology of democratic can be picked at random"));
        Assert.Contains(issues, i => i.Message.StartsWith("democratic lacks the game's sub-ideologies liberalism")
                                     && i.Target == new HealthTarget(HealthArea.Ideology, IdeologyId: "democratic"));
    }

    [Fact]
    public void ChangedBaseIdeologyWithAllGameSubIdeologiesIsNotFlagged()
    {
        var project = Project();
        LoadBase(project);
        project.FindIdeology("democratic")!.SubIdeologies.Add(new SubIdeology("technocracy"));

        Assert.DoesNotContain(ProjectHealth.Evaluate(project).Issues, i => i.Target.Area == HealthArea.Ideology);
    }

    [Fact]
    public void BareBaseIdeologiesAreNotFlagged()
    {
        var project = Project(withInstall: false);
        Assert.DoesNotContain(ProjectHealth.Evaluate(project).Issues, i => i.Target.Area == HealthArea.Ideology);
    }

    // ---- commands ----

    [Fact]
    public void RuleAndReplaceCommandsUndo()
    {
        var project = Project(withInstall: false);
        var g = Monarchism();
        project.History.Execute(new AddIdeologyCommand(project, g));

        project.History.Execute(new SetIdeologyRuleCommand(g, "can_puppet", null));
        Assert.False(g.Rules.ContainsKey("can_puppet"));
        project.History.Undo();
        Assert.True(g.Rules["can_puppet"]);

        var before = project.Ideologies.ToList();
        project.History.Execute(new ReplaceIdeologiesCommand(project, new[] { g }, "replace"));
        Assert.Single(project.Ideologies);
        project.History.Undo();
        Assert.Equal(before, project.Ideologies);
    }
}
