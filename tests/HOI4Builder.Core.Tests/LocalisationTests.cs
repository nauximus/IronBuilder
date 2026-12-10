using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Map;
using HOI4Builder.Core.Projects;
using HOI4Builder.Core.Script;
using Xunit;

namespace HOI4Builder.Core.Tests;

public sealed class LocalisationTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "hoi4builder-localisation-tests-" + Guid.NewGuid().ToString("N"));

    public LocalisationTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Game => Path.Combine(_root, "hoi4");
    private string Mod => Path.Combine(_root, "mod", "test_mod");

    private string Read(string relative) => File.ReadAllText(Path.Combine(Mod, relative));
    private bool Exists(string relative) => File.Exists(Path.Combine(Mod, relative));

    private static void WriteFile(string folder, string relative, string text)
    {
        var path = Path.Combine(folder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private ModProject NewProject()
    {
        WriteFile(Game, "common/country_tags/00_countries.txt", "GER = \"countries/Germany.txt\"\n");
        WriteFile(Game, "common/ideologies/00_ideologies.txt", "ideologies = {\n democratic = { types = { conservatism = { } } }\n}\n");
        WriteFile(Game, "localisation/english/a_l_english.yml",
            "﻿l_english:\n democratic: \"Democratic\"\n conservatism: \"Conservatism\"\n game_key: \"The game's\"\n");
        TestGame.WriteNames(Game);

        var project = ModProject.CreateNew("Test Mod", "test_mod", "1.19.*", Path.Combine(_root, "mod"));
        project.GameInstallFolder = Game;
        return project;
    }

    // a project with every kind of text, awkward characters included
    private ModProject FullProject()
    {
        var project = NewProject();

        var tst = new Country("TST", " Testland ") { RulingIdeology = "democratic", CapitalStateId = 64, DefinitieName = "the \"Test\" land", Adjective = "Testish" };
        tst.IdeologyNames["democratic"] = "Republic";
        tst.IdeologyDefiniteNames["democratic"] = "the Republic";
        tst.IdeologyAdjectives["zzz_unknown"] = "Odd";
        tst.PartyNames["democratic"] = new PartyName { Name = "TP", LongName = "Test Party" };
        tst.PartyNames["fascism"] = new PartyName { LongName = "Only long" };
        tst.CosmeticIdentities.Add(new CosmeticIdentity { Id = "TST_empire", DisplayName = "Empire", Adjective = "Imperial" });
        tst.CosmeticIdentities.Add(new CosmeticIdentity { Id = "bad id", DisplayName = "Skipped" });
        project.Countries.Add(tst);
        project.Countries.Add(new Country("ABC", ""));
        project.Countries.Add(new Country("GER", "Not exported"));

        var ideology = new IdeologyGroup("syndicalism") { Name = "Syndicalist", Description = "Line one\nLine two" };
        ideology.SubIdeologies.Add(new SubIdeology("council"));
        ideology.SubIdeologies.Add(new SubIdeology("union") { Name = "Union", Description = "A \"union\"" });
        project.Ideologies.Add(ideology);
        var democratic = project.FindIdeology("democratic")!;
        democratic.Name = "Free";
        democratic.SubIdeologies.Add(new SubIdeology("conservatism") { Name = "Conservatism" });

        project.Characters.Add(new Character { Id = "TST_z", Name = "Zed \"Z\" Zee", CountryTag = "TST", Advisor = new AdvisorRole() });
        project.Characters.Add(new Character { Id = "ABC_a", Name = " Ann ", CountryTag = "ABC", Advisor = new AdvisorRole() });
        project.Characters.Add(new Character { Id = "TST_norole", Name = "No role", CountryTag = "TST" });
        project.Characters.Add(new Character { Id = "GER_x", Name = "Changed", GameName = "Original", NameKey = "GER_x_name", GameFile = "GER.txt", CountryTag = "GER" });
        project.Characters.Add(new Character { Id = "GER_y", Name = "Same", GameName = "Same", GameFile = "GER.txt", CountryTag = "GER" });

        project.MapEdits.NewStates[2001] = new NewState(2001, "Old \"Town\"", "rural", 100, "TST");
        project.MapEdits.NewStates[2000] = new NewState(2000, "First", "rural", 100, "TST");

        var tree = new FocusTree { Id = "tree" };
        tree.Focuses.Add(new Focus { Id = "TST_one", Name = "One \"1\"", Description = "First\r\nSecond" });
        tree.Focuses.Add(new Focus { Id = "TST_two", Description = " spaced " });
        tree.Focuses.Add(new Focus { Id = "TST_three" });
        project.FocusTrees.Add(tree);

        project.Spirits.Add(new NationalSpirit { Id = "TST_spirit", Name = "Spirit", Description = "About \"it\"\nmore" });
        project.Spirits.Add(new NationalSpirit { Id = "TST_spirit", Name = "Repeat" });
        project.Spirits.Add(new NationalSpirit { Id = "TST_unnamed" });

        var category = new DecisionCategory { Id = "TST_category", Name = "Category", Description = "About" };
        category.Decisions.Add(new Decision { Id = "TST_decision", Name = "Decide \"now\"", Description = "a\nb" });
        category.Decisions.Add(new Decision { Id = "TST_blank" });
        project.DecisionCategories.Add(category);

        var e = new ModEvent { Id = "tst.1", Name = "Title", Description = "Text" };
        e.Options.Add(new EventOption { Name = "Yes" });
        e.Options.Add(new EventOption());
        e.Options.Add(new EventOption { Name = "\"No\"" });
        project.Events.Add(e);
        return project;
    }

    private string ExportedEnglish()
    {
        var folder = Path.Combine(Mod, "localisation");
        return string.Join("", Directory.GetFiles(folder, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal)
            .Select(f => $"## {Path.GetRelativePath(folder, f).Replace('\\', '/')}\n{System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(f))}"));
    }

    [Fact]
    public void EnglishExportIsUnchanged()
    {
        ModExporter.Export(FullProject());
        Assert.Equal(EnglishBefore + "\n", ExportedEnglish().Replace("\uFEFF", "<BOM>"));
    }

    // what export wrote before its text went through ModTexts; <BOM> is the byte order mark
    private const string EnglishBefore = """"
        ## english/replace/test_mod_characters_l_english.yml
        <BOM>l_english:
         GER_x_name:0 "Changed"
        ## english/replace/test_mod_ideologies_l_english.yml
        <BOM>l_english:
         democratic:0 "Free"
        ## english/test_mod_characters_l_english.yml
        <BOM>l_english:
         ABC_a:0 "Ann"
         TST_z:0 "Zed \"Z\" Zee"
        ## english/test_mod_countries_l_english.yml
        <BOM>l_english:
         ABC:0 ""
         TST:0 "Testland"
         TST_DEF:0 "the \"Test\" land"
         TST_ADJ:0 "Testish"
         TST_democratic:0 "Republic"
         TST_democratic_DEF:0 "the Republic"
         TST_democratic_party:0 "TP"
         TST_democratic_party_long:0 "Test Party"
         TST_fascism_party_long:0 "Only long"
         TST_zzz_unknown_ADJ:0 "Odd"
         TST_empire:0 "Empire"
         TST_empire_ADJ:0 "Imperial"
        ## english/test_mod_decisions_l_english.yml
        <BOM>l_english:
         TST_decision:0 "Decide \"now\""
         TST_decision_desc:0 "a\nb"
         TST_category:0 "Category"
         TST_category_desc:0 "About"
        ## english/test_mod_events_l_english.yml
        <BOM>l_english:
         tst.1.t:0 "Title"
         tst.1.d:0 "Text"
         tst.1.a:0 "Yes"
         tst.1.c:0 "\"No\""
        ## english/test_mod_focuses_l_english.yml
        <BOM>l_english:
         TST_one:0 "One "1""
         TST_one_desc:0 "First\nSecond"
         TST_two_desc:0 " spaced "
        ## english/test_mod_ideas_l_english.yml
        <BOM>l_english:
         TST_spirit:0 "Spirit"
         TST_spirit_desc:0 "About \"it\"\nmore"
        ## english/test_mod_ideologies_l_english.yml
        <BOM>l_english:
         syndicalism:0 "Syndicalist"
         syndicalism_noun:0 "Syndicalist"
         syndicalism_desc:0 "Line one\nLine two"
         syndicalism_drift:0 "Daily Syndicalist Support"
         syndicalism_acceptance:0 "Acceptance of Syndicalist Diplomacy"
         council:0 "council"
         union:0 "Union"
         union_desc:0 "A \"union\""
        ## english/test_mod_states_l_english.yml
        <BOM>l_english:
         STATE_2000:0 "First"
         STATE_2001:0 "Old 'Town'"
        """";

    private static ModText Text(ModProject project, string key) => Assert.Single(ModTexts.All(project), t => t.Key == key);

    private static List<string> Messages(ModProject project) => ProjectHealth.Evaluate(project).Issues
        .Where(i => i.Target.Area == HealthArea.Localisation).Select(i => i.Message).ToList();

    // ---------------- Keys ----------------

    [Fact]
    public void EveryExportedKeyIsListed()
    {
        var project = FullProject();
        ModExporter.Export(project);
        var written = LocalisationReader.ReadFolder(Mod, "english", new());
        var listed = ModTexts.All(project, new HashSet<string> { "GER" }, GameLocalisation.English(Game)).Where(t => t.Exported != null).Select(t => t.Key).ToHashSet();

        Assert.Empty(written.Keys.Except(listed));
        // unexported items are listed too, so that their text can be fixed first
        Assert.Equal(new[] { "TST_norole" }, listed.Except(written.Keys));
    }

    [Fact]
    public void EditingEnglishEditsTheItemItself()
    {
        var project = FullProject();
        foreach (var t in ModTexts.All(project).Where(t => t.Set != null).ToList())
        {
            var before = t.English;
            project.History.Execute(t.SetCommand("New text"));
            Assert.Equal("New text", ModTexts.All(project).First(x => Equals(x.Owner, t.Owner) && x.Slot == t.Slot).English);
            project.History.Undo();
            Assert.Equal(before, t.English);
        }
        Assert.Null(project.FocusTrees[0].FindFocus("TST_three")!.Name);
        Assert.DoesNotContain("fascism", project.Countries[0].IdeologyNames.Keys);
    }

    [Fact]
    public void TextsMadeFromOthersCannotBeEdited() =>
        Assert.Throws<InvalidOperationException>(() => Text(FullProject(), "syndicalism_drift").SetCommand("x"));

    // ---------------- Custom keys and saving ----------------

    private static void Run(ModProject project, IEditCommand command) => project.History.Execute(command);

    [Fact]
    public void CustomKeysAreAddedRenamedAndDeleted()
    {
        var project = NewProject();
        Run(project, LocalisationCommands.AddCustom(project, "my_key"));
        Run(project, Text(project, "my_key").SetCommand(" Hello "));
        Run(project, LocalisationCommands.SetTranslation(project, "german", "my_key", "Hallo"));
        Run(project, LocalisationCommands.RenameCustom(project, "my_key", "other_key"));

        Assert.Equal("Hello", project.CustomTexts["other_key"]);
        Assert.Equal("Hallo", project.Translations["german"]["other_key"]);
        Assert.False(project.Translations["german"].ContainsKey("my_key"));

        Run(project, LocalisationCommands.RemoveCustom(project, "other_key"));
        Assert.Empty(project.CustomTexts);
        Assert.Empty(project.Translations["german"]);

        project.History.Undo();
        Assert.Equal("Hallo", project.Translations["german"]["other_key"]);
        project.History.Undo();
        Assert.Equal("Hallo", project.Translations["german"]["my_key"]);
        while (project.History.CanUndo)
            project.History.Undo();
        Assert.Empty(project.CustomTexts);
        Assert.Empty(project.Translations["german"]);
        while (project.History.CanRedo)
            project.History.Redo();
        Assert.Empty(project.Translations["german"]);
    }

    [Fact]
    public void SavedAndLoaded()
    {
        var project = NewProject();
        project.CustomTexts["b"] = "line\n\"two\"";
        project.CustomTexts["a"] = "";
        project.Languages.Add("german");
        project.TranslationsTo("german")["b"] = "zwei";
        project.TranslationsTo("french");

        var loaded = ProjectFile.Deserialize(ProjectFile.Serialize(project));

        Assert.Equal("line\n\"two\"", loaded.CustomTexts["b"]);
        Assert.Equal("", loaded.CustomTexts["a"]);
        Assert.Equal(new[] { "german" }, loaded.Languages);
        Assert.Equal("zwei", loaded.Translations["german"]["b"]);
        Assert.False(loaded.Translations.ContainsKey("french"));
    }

    [Fact]
    public void OlderProjectFilesOpen()
    {
        var json = System.Text.Json.Nodes.JsonNode.Parse(ProjectFile.Serialize(FullProject()))!.AsObject();
        foreach (var name in new[] { "Languages", "CustomTexts", "Translations" })
            Assert.True(json.Remove(name));

        var loaded = ProjectFile.Deserialize(json.ToJsonString());
        Assert.Empty(loaded.CustomTexts);
        Assert.Empty(loaded.Languages);
        Assert.Empty(loaded.Translations);
    }

    // ---------------- Translations follow their items ----------------

    [Fact]
    public void TranslationsFollowRenamedItems()
    {
        var project = FullProject();
        var tree = project.FocusTrees[0];
        project.TranslationsTo("german")["TST_one"] = "Eins";
        project.TranslationsTo("german")["TST_one_desc"] = "Text";
        project.TranslationsTo("french")["TST_one"] = "Un";

        Run(project, new RenameFocusCommand(tree, tree.Focuses[0], "TST_new"));
        Assert.Equal("Eins", project.Translations["german"]["TST_new"]);
        Assert.Equal("Text", project.Translations["german"]["TST_new_desc"]);
        Assert.Equal("Un", project.Translations["french"]["TST_new"]);
        Assert.Equal(2, project.Translations["german"].Count);

        project.History.Undo();
        Assert.Equal("Eins", project.Translations["german"]["TST_one"]);
        Assert.Equal(2, project.Translations["german"].Count);
        project.History.Redo();
        Assert.Equal("Eins", project.Translations["german"]["TST_new"]);
    }

    [Fact]
    public void TranslationsFollowReorderedAndRemovedOptions()
    {
        var project = FullProject();
        var options = project.Events[0].Options;
        var german = project.TranslationsTo("german");
        german["tst.1.a"] = "Ja";
        german["tst.1.c"] = "Nein";

        Run(project, new ListContentsCommand<EventOption>("Reverse", options, options.AsEnumerable().Reverse().ToList()));
        Assert.Equal(("Nein", "Ja"), (german["tst.1.a"], german["tst.1.c"]));

        Run(project, new ListContentsCommand<EventOption>("Remove first", options, options.Skip(1).ToList()));
        Assert.Equal(new[] { "tst.1.b" }, german.Keys);
        Assert.Equal("Ja", german["tst.1.b"]);

        project.History.Undo();
        project.History.Undo();
        Assert.Equal(("Ja", "Nein"), (german["tst.1.a"], german["tst.1.c"]));
        Assert.Equal(2, german.Count);
    }

    [Fact]
    public void RemovedOptionsDontLeaveTheirTranslationToTheNextOne()
    {
        var project = FullProject();
        var options = project.Events[0].Options;
        var german = project.TranslationsTo("german");
        german["tst.1.a"] = "Ja";

        Run(project, new ListContentsCommand<EventOption>("Remove first", options, options.Skip(1).ToList()));
        Assert.Empty(german);
    }

    [Fact]
    public void ItemsReplacedByCopiesKeepTheirTranslations()
    {
        var project = FullProject();
        project.TranslationsTo("german")["union"] = "Bund";
        var copy = new IdeologyGroup("syndicalism");
        copy.SubIdeologies.Add(new SubIdeology("union"));

        Run(project, new ReplaceIdeologiesCommand(project, new[] { copy }, "Replace"));
        Assert.Equal("Bund", project.Translations["german"]["union"]);
    }

    // ---------------- Export ----------------

    [Fact]
    public void LanguagesTurnedOnGetEveryTextWithEnglishForMissingOnes()
    {
        var project = FullProject();
        project.Languages.Add("german");
        project.CustomTexts["my_key"] = "Mine";
        project.CustomTexts["game_key"] = "Changed";
        project.CustomTexts["empty_key"] = "";
        var german = project.TranslationsTo("german");
        german["TST_one"] = "Eins \"1\"\nzwei";
        german["TST_two"] = "Nur deutsch";
        german["conservatism"] = "Konservatismus";
        german["my_key"] = "Meins";
        project.TranslationsTo("french")["TST_one"] = "Un";

        ModExporter.Export(project);

        var english = LocalisationReader.ReadFolder(Mod, "english", new());
        var exported = LocalisationReader.ReadFolder(Mod, "german", new());
        Assert.Empty(english.Keys.Except(exported.Keys));
        Assert.Equal(new[] { "TST_two", "conservatism" }, exported.Keys.Except(english.Keys).OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal("Eins \"1\"\nzwei", exported["TST_one"]);
        Assert.Equal("Spirit", exported["TST_spirit"]);
        Assert.Equal("Meins", exported["my_key"]);

        Assert.StartsWith("l_german:\n TST_one:0 \"Eins \\\"1\\\"\\nzwei\"\n", Read("localisation/german/test_mod_focuses_l_german.yml"));
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, File.ReadAllBytes(Path.Combine(Mod, "localisation/german/test_mod_focuses_l_german.yml")).Take(3));
        Assert.Contains(" conservatism:0 \"Konservatismus\"", Read("localisation/german/replace/test_mod_ideologies_l_german.yml"));
        Assert.Contains(" GER_x_name:0 \"Changed\"", Read("localisation/german/replace/test_mod_characters_l_german.yml"));
        Assert.Equal("l_english:\n my_key:0 \"Mine\"\n", Read("localisation/english/test_mod_custom_l_english.yml"));
        Assert.Equal("l_english:\n game_key:0 \"Changed\"\n", Read("localisation/english/replace/test_mod_custom_l_english.yml"));
        Assert.False(Directory.Exists(Path.Combine(Mod, "localisation/french")));
    }

    [Fact]
    public void UnchangedGameTextsAreNotOverwrittenWithEnglish()
    {
        var project = FullProject();
        project.Languages.Add("german");
        ModExporter.Export(project);

        Assert.Equal("l_german:\n democratic:0 \"Free\"\n", Read("localisation/german/replace/test_mod_ideologies_l_german.yml"));
    }

    [Fact]
    public void FilesOfLanguagesTurnedOffAreRetiredOutsideTheMod()
    {
        var project = FullProject();
        project.Languages.Add("german");
        project.CustomTexts["my_key"] = "Mine";
        ModExporter.Export(project);
        Assert.True(Exists("localisation/german/test_mod_focuses_l_german.yml"));

        project.Languages.Clear();
        project.CustomTexts.Clear();
        var result = ModExporter.Export(project);

        Assert.Empty(Directory.GetFiles(Path.Combine(Mod, "localisation", "german"), "*", SearchOption.AllDirectories));
        Assert.False(Exists("localisation/english/test_mod_custom_l_english.yml"));
        Assert.True(File.Exists(Path.Combine(_root, "mod", "test_mod_backup", "localisation/german/test_mod_focuses_l_german.yml")));
        Assert.Contains(result.Warnings, w => w.Contains("test_mod_custom_l_english.yml"));
    }

    [Fact]
    public void ClashingCustomKeysAreLeftOut()
    {
        var project = FullProject();
        project.CustomTexts["TST_one"] = "Clash";
        project.CustomTexts["TST_three"] = "The focus has no name of its own";
        var result = ModExporter.Export(project);

        Assert.Equal("l_english:\n TST_three:0 \"The focus has no name of its own\"\n", Read("localisation/english/test_mod_custom_l_english.yml"));
        Assert.Contains(result.Warnings, w => w.Contains("TST_one"));
    }

    [Fact]
    public void CoverageCountsTranslatedTexts()
    {
        var project = NewProject();
        project.CustomTexts["a"] = "A";
        project.CustomTexts["b"] = "B";
        project.CustomTexts["c"] = "";
        project.TranslationsTo("german")["a"] = "Ah";

        Assert.Equal((1, 2), LocalisationExporter.Coverage(project, ModTexts.All(project), "german"));
        Assert.Equal((0, 2), LocalisationExporter.Coverage(project, ModTexts.All(project), "french"));
    }

    // ---------------- Import ----------------

    [Fact]
    public void ImportKeepsOtherLanguagesAndUnownedKeys()
    {
        var mod = Path.Combine(_root, "imported");
        WriteFile(mod, "common/national_focus/a.txt", "focus_tree = { id = t focus = { id = TST_focus } }\n");
        WriteFile(mod, "localisation/english/x_l_english.yml", "\uFEFFl_english:\n TST_focus:0 \"Focus\"\n TST_focus_desc: \"About\"\n extra:0 \"Extra \\\"x\\\"\"\n same:0 \"Same\"\n");
        WriteFile(mod, "localisation/german/x_l_german.yml", "\uFEFFl_german:\n TST_focus:0 \"Fokus\"\n extra:0 \"Mehr\"\n same:0 \"Same\"\n german_only:0 \"Nur\"\n");

        var project = ModImporter.ImportFolder(mod).Project;

        var focus = project.FocusTrees[0].Focuses[0];
        Assert.Equal(("Focus", "About"), (focus.Name, focus.Description));
        Assert.Equal(new[] { "extra", "german_only", "same" }, project.CustomTexts.Keys.OrderBy(k => k));
        Assert.Equal("Extra \"x\"", project.CustomTexts["extra"]);
        Assert.Equal(new[] { "german" }, project.Languages);
        Assert.Equal(new[] { "TST_focus", "extra", "german_only" }, project.Translations["german"].Keys.OrderBy(k => k, StringComparer.Ordinal));

        project.ExportFolder = Path.Combine(_root, "mod");
        project.ModId = "test_mod";
        ModExporter.Export(project);
        foreach (var language in new[] { "english", "german" })
            Assert.Equal(
                LocalisationReader.ReadFolder(mod, language, new()).OrderBy(x => x.Key, StringComparer.Ordinal),
                LocalisationReader.ReadFolder(Mod, language, new()).Where(x => language == "english" || x.Key != "TST_focus_desc").OrderBy(x => x.Key, StringComparer.Ordinal));
    }

    // ---------------- Health ----------------

    [Fact]
    public void HealthReportsClashingAndBlankKeys()
    {
        var project = NewProject();
        Assert.Empty(Messages(project));

        project.Countries.Add(new Country("TST", "Testland"));
        project.Spirits.Add(new NationalSpirit { Id = "same_key", Name = "Spirit" });
        var category = new DecisionCategory { Id = "same_key", Name = "Category" };
        project.DecisionCategories.Add(category);
        project.CustomTexts["TST"] = "Clash";
        project.CustomTexts["blank"] = "";
        project.CustomTexts["bad key"] = "x";
        var tree = new FocusTree { Id = "tree" };
        tree.Focuses.Add(new Focus { Id = "TST_unnamed" });
        project.FocusTrees.Add(tree);

        var messages = Messages(project);
        Assert.Equal(5, messages.Count);
        Assert.Contains(messages, m => m.StartsWith("The custom text key TST is also the key of a country"));
        Assert.Contains("The custom text key blank has no English text.", messages);
        Assert.Contains(messages, m => m.StartsWith("The text key 'bad key'"));
        Assert.Contains("The text key same_key is used by a national spirit (same_key) and a decision (same_key); the game shows the same text for both.", messages);
        Assert.Contains("The focus TST_unnamed has no name, so the game shows its id.", messages);
        Assert.All(ProjectHealth.Evaluate(project).Issues.Where(i => i.Target.Area == HealthArea.Localisation), i => Assert.NotNull(i.Target.TextKey));
    }

    [Fact]
    public void RepeatedIdsAreNotReportedTwice()
    {
        var project = NewProject();
        project.Spirits.Add(new NationalSpirit { Id = "twice", Name = "A" });
        project.Spirits.Add(new NationalSpirit { Id = "twice", Name = "B" });
        Assert.Empty(Messages(project));
    }

    [Fact]
    public void ThousandsOfKeysStayFast()
    {
        var project = NewProject();
        var tree = new FocusTree { Id = "tree" };
        for (int i = 0; i < 5000; i++)
        {
            tree.Focuses.Add(new Focus { Id = "f" + i, Name = "Focus " + i });
            project.TranslationsTo("german")["f" + i] = "Fokus " + i;
        }
        project.FocusTrees.Add(tree);

        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 10; i++)
            Run(project, Text(project, "f" + i).SetCommand("New"));
        Assert.InRange(clock.ElapsedMilliseconds, 0, 3000);
    }
}
