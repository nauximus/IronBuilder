using System.Text;
using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Projects;
using HOI4Builder.Core.Script;
using Xunit;

namespace HOI4Builder.Core.Tests;

public sealed class SpiritTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "hoi4builder-spirit-tests-" + Guid.NewGuid().ToString("N"));

    public SpiritTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private string Game => Path.Combine(_root, "hoi4");

    private string ModFile(string relative) =>
        Path.Combine(_root, "mod", "test_mod", relative.Replace('/', Path.DirectorySeparatorChar));

    private string Read(string relative) => File.ReadAllText(ModFile(relative));

    private void WriteGame(string relative, string text)
    {
        var path = Path.Combine(Game, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    // an install with one base-game country (GER), two game ideas, one idea sprite and two documented modifiers
    private ModProject Project()
    {
        WriteGame("common/country_tags/00_countries.txt", "GER = \"countries/Germany.txt\"\n");
        WriteGame("common/ideologies/00_ideologies.txt",
            "ideologies = {\n democratic = { types = { conservatism = { } } }\n fascism = { types = { nazism = { } } }\n}\n");
        WriteGame("common/ideas/germany.txt",
            "ideas = {\n\tcountry = {\n\t\tGER_old_spirit = {\n\t\t\tpicture = generic_morale_bonus\n" +
            "\t\t\tmodifier = { stability_factor = 0.05 }\n\t\t}\n\t}\n" +
            "\tarmy_chief = {\n\t\tGER_chief = { traits = { army_chief_offensive_1 } }\n\t}\n}\n");
        WriteGame("localisation/english/ideas_l_english.yml", "﻿l_english:\n GER_old_spirit:0 \"Old Spirit\"\n");
        WriteGame("interface/ideas.gfx",
            "spriteTypes = {\n\tspriteType = {\n\t\tname = \"GFX_idea_generic_morale_bonus\"\n" +
            "\t\ttexturefile = \"gfx/interface/ideas/idea_generic_morale_bonus.dds\"\n\t}\n}\n");
        WriteGame("documentation/modifiers_documentation.md",
            "# Modifiers\n\n## stability_factor\n* Number with 2 decimal places\n* **Categories**: country\n\n" +
            "## war_support_factor\n* Number with 2 decimal places\n* **Categories**: country\n");
        TestGame.WriteNames(Game);

        var project = ModProject.CreateNew("Test Mod", "test_mod", "1.19.*", Path.Combine(_root, "mod"));
        project.GameInstallFolder = Game;
        project.Countries.Add(new Country("TST", "Testland") { RulingIdeology = "democratic", CapitalStateId = 64 });
        return project;
    }

    private static NationalSpirit Weariness() => new()
    {
        Id = "TST_war_weariness",
        Name = "War Weariness",
        Description = "Tired of \"war\".\nVery tired.",
        CountryTag = "TST",
        Picture = "GFX_idea_generic_morale_bonus",
        RemovalCost = -1,
        Modifiers = { new("stability_factor", "-0.1"), new("war_support_factor", "-.15") },
        AllowedScript = "original_tag = TST",
        ExtraScript = "on_add = {\n\tadd_political_power = 50\n}",
    };

    private List<HealthIssue> SpiritIssues(ModProject project) =>
        ProjectHealth.Evaluate(project).Issues.Where(i => i.Target.Area == HealthArea.Spirit).ToList();

    // a 2x1 uncompressed 32-bit DDS: red, then half-transparent blue
    private static byte[] TinyDds()
    {
        var data = new byte[128 + 8];
        Encoding.ASCII.GetBytes("DDS ").CopyTo(data, 0);
        void Put(int offset, uint value) => BitConverter.GetBytes(value).CopyTo(data, offset);
        Put(4, 124);
        Put(8, 0x100F);
        Put(12, 1);       // height
        Put(16, 2);       // width
        Put(20, 8);       // pitch
        Put(76, 32);
        Put(80, 0x41);    // RGB | alpha
        Put(88, 32);
        Put(92, 0x00FF0000);
        Put(96, 0x0000FF00);
        Put(100, 0x000000FF);
        Put(104, 0xFF000000);
        Put(128, 0xFFFF0000);
        Put(132, 0x800000FF);
        return data;
    }

    // ---------------- model ----------------

    [Theory]
    [InlineData("TST", "War weariness", "TST_war_weariness")]
    [InlineData("", "  Big Push! ", "big_push")]
    [InlineData("TST", "???", "TST_spirit")]
    public void SuggestIdMakesAScriptId(string tag, string name, string expected) =>
        Assert.Equal(expected, NationalSpirit.SuggestId(tag, name));

    [Fact]
    public void CopyIsDeep()
    {
        var s = Weariness();
        var copy = s.Copy("TST_war_weariness_2");

        copy.Modifiers.Add(new SpiritModifier("x", "1"));

        Assert.Equal("TST_war_weariness_2", copy.Id);
        Assert.Equal(2, s.Modifiers.Count);
        Assert.Equal(s.ExtraScript, copy.ExtraScript);
        Assert.Equal(-1, copy.RemovalCost);
    }

    [Fact]
    public void MakeUniqueSpiritIdCounts()
    {
        var project = Project();
        project.Spirits.Add(Weariness());

        Assert.Equal("TST_war_weariness_2", project.MakeUniqueSpiritId("TST_war_weariness"));
        Assert.Equal("TST_other", project.MakeUniqueSpiritId("TST_other"));
    }

    [Fact]
    public void PicturesAreSpritesOrFiles()
    {
        Assert.Equal("generic_x", SpiritPictures.SpriteKey("GFX_idea_generic_x"));
        Assert.Equal("generic_x", SpiritPictures.SpriteKey(" generic_x "));
        Assert.False(SpiritPictures.IsLocalFile("generic_x"));
        Assert.True(SpiritPictures.IsLocalFile(Path.Combine(_root, "a.png")));
    }

    [Fact]
    public void AddAndRemoveUndo()
    {
        var project = Project();
        var a = Weariness();
        var b = new NationalSpirit { Id = "b" };
        project.History.Execute(new AddSpiritCommand(project, a));
        project.History.Execute(new AddSpiritCommand(project, b));

        project.History.Execute(new RemoveSpiritCommand(project, a));
        Assert.Equal(new[] { b }, project.Spirits);

        project.History.Undo();
        Assert.Equal(new[] { a, b }, project.Spirits);   // back in its place

        project.History.Undo();
        project.History.Undo();
        Assert.Empty(project.Spirits);
    }

    [Fact]
    public void SpiritsAndStartingSpiritsSurviveSaveAndLoad()
    {
        var project = Project();
        project.Spirits.Add(Weariness());
        project.Countries[0].StartingSpirits.AddRange(new[] { "TST_war_weariness", "GER_old_spirit" });
        var path = Path.Combine(_root, "p.hoi4proj");

        ProjectFile.Save(project, path);
        var loaded = ProjectFile.Load(path);

        var s = Assert.Single(loaded.Spirits);
        Assert.Equal("TST_war_weariness", s.Id);
        Assert.Equal("War Weariness", s.Name);
        Assert.Equal("Tired of \"war\".\nVery tired.", s.Description);
        Assert.Equal("TST", s.CountryTag);
        Assert.Equal("GFX_idea_generic_morale_bonus", s.Picture);
        Assert.Equal(-1, s.RemovalCost);
        Assert.Equal(new[] { new SpiritModifier("stability_factor", "-0.1"), new SpiritModifier("war_support_factor", "-.15") }, s.Modifiers);
        Assert.Equal("original_tag = TST", s.AllowedScript);
        Assert.Equal(Weariness().ExtraScript, s.ExtraScript);
        Assert.Equal(new[] { "TST_war_weariness", "GER_old_spirit" }, loaded.Countries[0].StartingSpirits);
    }

    [Fact]
    public void ProjectWithoutSpiritsLoads()
    {
        var project = Project();
        var path = Path.Combine(_root, "p.hoi4proj");
        ProjectFile.Save(project, path);

        var loaded = ProjectFile.Load(path);
        Assert.Empty(loaded.Spirits);
        Assert.Empty(loaded.Countries[0].StartingSpirits);
    }

    // ---------------- game files ----------------

    [Fact]
    public void GameSpiritsReadsIdeasSpritesAndModifiers()
    {
        Project();

        var spirit = Assert.Single(GameSpirits.All(Game));
        Assert.Equal("GER_old_spirit", spirit.Id);
        Assert.Equal("Old Spirit", spirit.Name);
        Assert.Equal("generic_morale_bonus", spirit.Picture);
        Assert.Equal("germany.txt", spirit.File);
        Assert.Equal(new[] { new SpiritModifier("stability_factor", "0.05") }, spirit.Modifiers);

        Assert.True(GameSpirits.HasIdea(Game, "GER_chief"));   // other categories count as ids too
        Assert.False(GameSpirits.HasIdea(Game, "TST_war_weariness"));
        Assert.Equal("gfx/interface/ideas/idea_generic_morale_bonus.dds", GameSpirits.Sprites(Game)["generic_morale_bonus"]);
        Assert.Null(GameSpirits.SpriteFile(Game, "generic_morale_bonus"));   // the texture itself is missing

        Assert.Equal(new[] { "stability_factor", "war_support_factor" }, GameSpirits.Modifiers(Game).Select(m => m.Key));
        Assert.Equal("Number with 2 decimal places", GameSpirits.FindModifier(Game, "stability_factor")!.Format);
        Assert.True(GameSpirits.IsKnownModifier(Game, "fascism_drift", new[] { "fascism" }));
        Assert.False(GameSpirits.IsKnownModifier(Game, "made_up", new[] { "fascism" }));
    }

    [Fact]
    public void NoInstallMeansNothingKnown()
    {
        Assert.Empty(GameSpirits.All(null));
        Assert.False(GameSpirits.HasIdea(Path.Combine(_root, "nothing"), "x"));
        Assert.False(GameSpirits.HasModifierList(null));
    }

    [Fact]
    public void DdsReaderReadsUncompressedImages()
    {
        var path = Path.Combine(_root, "tiny.dds");
        File.WriteAllBytes(path, TinyDds());

        Assert.True(DdsReader.TryRead(path, out var w, out var h, out var bgra));
        Assert.Equal((2, 1), (w, h));
        Assert.Equal(new byte[] { 0, 0, 255, 255, 255, 0, 0, 128 }, bgra);
    }

    [Fact]
    public void DdsReaderRejectsCompressedAndBrokenFiles()
    {
        var dxt = TinyDds();
        BitConverter.GetBytes(0x4u).CopyTo(dxt, 80);   // FOURCC
        Encoding.ASCII.GetBytes("DXT5").CopyTo(dxt, 84);
        Assert.False(DdsReader.TryRead(dxt, out _, out _, out _));
        Assert.False(DdsReader.TryRead(new byte[] { 1, 2, 3 }, out _, out _, out _));
        Assert.False(DdsReader.TryRead(TinyDds()[..130], out _, out _, out _));   // pixels cut off
    }

    // ---------------- export ----------------

    [Fact]
    public void ExportWritesIdeasLocalisationAndHistory()
    {
        var project = Project();
        project.Spirits.Add(Weariness());
        project.Countries[0].StartingSpirits.AddRange(new[] { "TST_war_weariness", "GER_old_spirit" });

        var result = ModExporter.Export(project);

        Assert.Empty(result.Warnings);
        var ideas = Read("common/ideas/test_mod_ideas.txt");
        Assert.StartsWith(CountryExporter.GeneratedMarker + "\n", ideas);
        Assert.Contains(
            "ideas = {\n\tcountry = {\n\t\tTST_war_weariness = {\n" +
            "\t\t\tpicture = generic_morale_bonus\n" +
            "\t\t\tallowed = {\n\t\t\t\toriginal_tag = TST\n\t\t\t}\n" +
            "\t\t\tremoval_cost = -1\n" +
            "\t\t\tmodifier = {\n\t\t\t\tstability_factor = -0.1\n\t\t\t\twar_support_factor = -0.15\n\t\t\t}\n" +
            "\t\t\ton_add = {\n\t\t\t\tadd_political_power = 50\n\t\t\t}\n" +
            "\t\t}\n\t}\n}\n", ideas);
        Assert.True(PdxParser.TryParse(ideas, out _, out _));

        var locBytes = File.ReadAllBytes(ModFile("localisation/english/test_mod_ideas_l_english.yml"));
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, locBytes[..3]);
        Assert.Equal("l_english:\n TST_war_weariness:0 \"War Weariness\"\n TST_war_weariness_desc:0 \"Tired of \\\"war\\\".\\nVery tired.\"\n",
            Encoding.UTF8.GetString(locBytes[3..]));

        Assert.Contains("\nadd_ideas = { TST_war_weariness GER_old_spirit }\n", Read("history/countries/TST - Testland.txt"));
        Assert.False(File.Exists(ModFile("interface/test_mod_ideas.gfx")));   // only game sprites
        Assert.False(File.Exists(ModFile("common/on_actions/test_mod_spirits.txt")));
    }

    [Fact]
    public void BaseGameCountriesGetTheirSpiritsFromOnActions()
    {
        var project = Project();
        project.Spirits.Add(new NationalSpirit { Id = "GER_new_spirit", Name = "New", CountryTag = "GER" });
        project.Countries.Add(new Country("GER", "Germany") { StartingSpirits = { "GER_new_spirit" } });

        ModExporter.Export(project);

        var onActions = Read("common/on_actions/test_mod_spirits.txt");
        Assert.Equal(CountryExporter.GeneratedMarker + "\n" +
                     "on_actions = {\n\ton_startup = {\n\t\teffect = {\n" +
                     "\t\t\tGER = {\n\t\t\t\tadd_ideas = { GER_new_spirit }\n\t\t\t}\n" +
                     "\t\t}\n\t}\n}\n", onActions);
        Assert.True(PdxParser.TryParse(onActions, out _, out _));
    }

    [Fact]
    public void LocalPicturesAreCopiedAndRegistered()
    {
        var project = Project();
        var image = Path.Combine(_root, "Weary.PNG");
        File.WriteAllBytes(image, new byte[] { 7, 8 });
        var s = Weariness();
        s.Picture = image;
        project.Spirits.Add(s);

        var result = ModExporter.Export(project);

        Assert.Empty(result.Warnings);
        Assert.Equal(new byte[] { 7, 8 }, File.ReadAllBytes(ModFile("gfx/interface/ideas/test_mod/TST_war_weariness.png")));
        Assert.Contains("\t\t\tpicture = TST_war_weariness\n", Read("common/ideas/test_mod_ideas.txt"));
        var gfx = Read("interface/test_mod_ideas.gfx");
        Assert.Contains("name = \"GFX_idea_TST_war_weariness\"", gfx);
        Assert.Contains("texturefile = \"gfx/interface/ideas/test_mod/TST_war_weariness.png\"", gfx);
        Assert.DoesNotContain(_root, gfx);
    }

    [Fact]
    public void MissingPictureLeavesThePictureOut()
    {
        var project = Project();
        var s = Weariness();
        s.Picture = Path.Combine(_root, "gone.dds");
        project.Spirits.Add(s);

        var result = ModExporter.Export(project);

        Assert.DoesNotContain("picture", Read("common/ideas/test_mod_ideas.txt"));
        Assert.Contains(result.Warnings, w => w.Contains("gone.dds") && w.Contains("was not found"));
        Assert.Contains(SpiritIssues(project), i => i.Message.Contains("was not found"));
    }

    [Fact]
    public void BadModifierValuesAndScriptsAreLeftOut()
    {
        var project = Project();
        var s = Weariness();
        s.Modifiers.Add(new SpiritModifier("political_power_gain", "lots"));
        s.ExtraScript = "on_add = {";
        project.Spirits.Add(s);

        var result = ModExporter.Export(project);

        var ideas = Read("common/ideas/test_mod_ideas.txt");
        Assert.DoesNotContain("political_power_gain", ideas);
        Assert.DoesNotContain("on_add", ideas);
        Assert.True(PdxParser.TryParse(ideas, out _, out _));
        Assert.Contains(result.Warnings, w => w.Contains("political_power_gain") && w.Contains("not a number"));
        Assert.Contains(result.Warnings, w => w.Contains("advanced script of TST_war_weariness"));
    }

    [Fact]
    public void IdsTheGameHasAreNotExported()
    {
        var project = Project();
        project.Spirits.Add(new NationalSpirit { Id = "GER_old_spirit", Name = "Clash" });
        project.Spirits.Add(new NationalSpirit { Id = "GER_chief", Name = "Clash with an advisor" });

        var result = ModExporter.Export(project);

        Assert.False(File.Exists(ModFile("common/ideas/test_mod_ideas.txt")));
        Assert.Equal(2, result.Warnings.Count(w => w.Contains("the game already has an idea with that id")));
        Assert.Equal(2, SpiritIssues(project).Count(i => i.Message.Contains("The game already has an idea")));
    }

    [Fact]
    public void UnknownStartingSpiritsAreLeftOutOfHistory()
    {
        var project = Project();
        project.Countries[0].StartingSpirits.Add("nobody_defines_this");

        var result = ModExporter.Export(project);

        Assert.DoesNotContain("add_ideas", Read("history/countries/TST - Testland.txt"));
        Assert.Contains(result.Warnings, w => w.Contains("TST starts with nobody_defines_this"));
        var issue = Assert.Single(SpiritIssues(project));
        Assert.Equal("TST", issue.Target.CountryTag);
    }

    [Fact]
    public void RemovedSpiritsRetireTheirFilesToTheBackup()
    {
        var project = Project();
        var image = Path.Combine(_root, "w.dds");
        File.WriteAllBytes(image, TinyDds());
        var s = Weariness();
        s.Picture = image;
        project.Spirits.Add(s);
        project.Countries.Add(new Country("GER", "Germany") { StartingSpirits = { "TST_war_weariness" } });
        ModExporter.Export(project);
        Assert.True(File.Exists(ModFile("interface/test_mod_ideas.gfx")));

        project.Spirits.Clear();
        project.Countries.RemoveAt(1);
        var result = ModExporter.Export(project);

        foreach (var file in new[]
                 {
                     "common/ideas/test_mod_ideas.txt", "localisation/english/test_mod_ideas_l_english.yml",
                     "interface/test_mod_ideas.gfx", "common/on_actions/test_mod_spirits.txt",
                 })
        {
            Assert.False(File.Exists(ModFile(file)), file);
            Assert.True(File.Exists(ExportBackup.PathFor(ModFile(""), ModFile(file))), file);
        }
        Assert.DoesNotContain(Directory.EnumerateFiles(ModFile(""), "*.bak", SearchOption.AllDirectories), _ => true);
        Assert.Contains(result.Warnings, w => w.Contains("Retired common/ideas/test_mod_ideas.txt"));
    }

    [Fact]
    public void HandWrittenFilesWithTheSameNameAreKept()
    {
        var project = Project();
        Directory.CreateDirectory(Path.GetDirectoryName(ModFile("common/ideas/test_mod_ideas.txt"))!);
        File.WriteAllText(ModFile("common/ideas/test_mod_ideas.txt"), "ideas = { }\n");

        ModExporter.Export(project);

        Assert.Equal("ideas = { }\n", Read("common/ideas/test_mod_ideas.txt"));
    }

    [Fact]
    public void SecondExportWritesNothing()
    {
        var project = Project();
        project.Spirits.Add(Weariness());
        project.Countries[0].StartingSpirits.Add("TST_war_weariness");
        ModExporter.Export(project);

        var second = ModExporter.Export(project);

        Assert.Empty(second.Written);
        Assert.Empty(second.Warnings);
    }

    // ---------------- health ----------------

    [Fact]
    public void CleanSpiritHasNoIssues()
    {
        var project = Project();
        project.Spirits.Add(Weariness());
        project.Countries[0].StartingSpirits.Add("TST_war_weariness");

        Assert.Empty(SpiritIssues(project));
    }

    [Fact]
    public void HealthFindsSpiritProblemsAndPointsAtThem()
    {
        var project = Project();
        var s = Weariness();
        s.Name = "";
        s.CountryTag = "XXX";
        s.Modifiers.Add(new SpiritModifier("made_up_modifier", "1"));
        s.Modifiers.Add(new SpiritModifier("stability_factor", "0.2"));
        s.Modifiers.Add(new SpiritModifier("war_support_factor", "nope"));
        s.AllowedScript = "{";
        s.Picture = "not_a_sprite";
        project.Spirits.Add(s);
        project.Spirits.Add(new NationalSpirit { Id = "TST_war_weariness", Name = "Duplicate" });
        project.Spirits.Add(new NationalSpirit { Id = "bad id", Name = "Bad" });

        var issues = SpiritIssues(project);

        void Has(HealthSeverity severity, string fragment) =>
            Assert.Contains(issues, i => i.Severity == severity && i.Message.Contains(fragment));
        Has(HealthSeverity.Error, "is used 2 times");
        Has(HealthSeverity.Error, "'bad id'");
        Has(HealthSeverity.Warning, "has no name");
        Has(HealthSeverity.Warning, "belongs to XXX");
        Has(HealthSeverity.Warning, "made_up_modifier of TST_war_weariness is not in the game's modifier list");
        Has(HealthSeverity.Warning, "sets the modifier stability_factor 2 times");
        Has(HealthSeverity.Error, "'nope', which is not a number");
        Has(HealthSeverity.Error, "allowed script of TST_war_weariness does not parse");
        Has(HealthSeverity.Warning, "not_a_sprite");
        Assert.Contains(issues, i => i.Target.SpiritId == "TST_war_weariness");
    }

    [Fact]
    public void ModifierKeysAreNotCheckedWithoutTheGameList()
    {
        var project = Project();
        project.GameInstallFolder = null;
        var s = Weariness();
        s.Modifiers.Add(new SpiritModifier("made_up_modifier", "1"));
        project.Spirits.Add(s);

        Assert.DoesNotContain(SpiritIssues(project), i => i.Message.Contains("made_up_modifier"));
    }
}
