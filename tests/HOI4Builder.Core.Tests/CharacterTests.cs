using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Projects;
using Xunit;

namespace HOI4Builder.Core.Tests;

public sealed class CharacterTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "hoi4builder-character-tests-" + Guid.NewGuid().ToString("N"));

    public CharacterTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private string ModFile(string relative) =>
        Path.Combine(_root, "mod", "test_mod", relative.Replace('/', Path.DirectorySeparatorChar));

    private string Read(string relative) => File.ReadAllText(ModFile(relative));

    // an install folder whose only base-game country is GER
    private ModProject Project()
    {
        var tags = Path.Combine(_root, "hoi4", "common", "country_tags");
        Directory.CreateDirectory(tags);
        File.WriteAllText(Path.Combine(tags, "00_countries.txt"), "GER = \"countries/Germany.txt\"\n");
        var ideologies = Path.Combine(_root, "hoi4", "common", "ideologies");
        Directory.CreateDirectory(ideologies);
        File.WriteAllText(Path.Combine(ideologies, "00_ideologies.txt"),
            "ideologies = {\n democratic = { types = { conservatism = { } liberalism = { } } }\n" +
            " fascism = { types = { nazism = { } fascism_ideology = { } } }\n}\n");

        var project = ModProject.CreateNew("Test Mod", "test_mod", "1.19.*", Path.Combine(_root, "mod"));
        project.GameInstallFolder = Path.Combine(_root, "hoi4");
        TestGame.WriteNames(project.GameInstallFolder);
        project.Countries.Add(new Country("TST", "Testland") { RulingIdeology = "democratic", CapitalStateId = 64 });
        return project;
    }

    private static Character Smith() => new()
    {
        Id = "TST_john_smith",
        Name = "John Smith",
        CountryTag = "TST",
        Portraits = new CharacterPortraits { CivilianLarge = "gfx/leaders/TST/smith.dds", ArmySmall = "GFX_idea_smith" },
        Leader = new CountryLeaderRole { SubIdeology = "conservatism", Traits = { "british_bulldog" }, Expire = new DateOnly(1965, 1, 1) },
        Advisor = new AdvisorRole { Slot = "political_advisor", Cost = 150, Traits = { "economic_organizer" } },
    };

    // ---------------- model ----------------

    [Theory]
    [InlineData("John Smith", "TST_john_smith")]
    [InlineData("  Émile  O'Neil ", "TST_mile_o_neil")]
    [InlineData("???", "TST_character")]
    public void SuggestIdMakesAScriptId(string name, string expected) =>
        Assert.Equal(expected, Character.SuggestId("TST", name));

    [Fact]
    public void UniqueIdAddsANumber()
    {
        var project = Project();
        project.Characters.Add(Smith());

        Assert.Equal("TST_other", project.MakeUniqueCharacterId("TST_other"));
        Assert.Equal("TST_john_smith_2", project.MakeUniqueCharacterId("TST_john_smith"));
    }

    [Fact]
    public void CopyIsDeepAndGetsItsOwnIdeaToken()
    {
        var original = Smith();
        original.Advisor!.IdeaToken = "smith_token";

        var copy = original.Copy("TST_john_smith_2");
        copy.Leader!.Traits.Add("x");
        copy.Portraits.CivilianLarge = "other";

        Assert.Equal("TST_john_smith_2", copy.Id);
        Assert.Single(original.Leader!.Traits);
        Assert.Equal("gfx/leaders/TST/smith.dds", original.Portraits.CivilianLarge);
        Assert.Equal("TST_john_smith_2", copy.Advisor!.IdeaToken);
    }

    [Fact]
    public void RoleSummaryNamesEveryRole()
    {
        var c = Smith();
        c.ArmyLeader = new ArmyLeaderRole { FieldMarshal = true };
        c.NavyLeader = new NavyLeaderRole();

        Assert.Equal("Leader, Advisor, Field marshal, Admiral", c.RoleSummary);
        Assert.Equal("No role", new Character().RoleSummary);
    }

    // ---------------- save / load ----------------

    [Fact]
    public void CharactersSurviveSaveAndLoad()
    {
        var project = Project();
        var c = Smith();
        c.RecruitedAtStart = false;
        c.ArmyLeader = new ArmyLeaderRole { Skill = 3, Logistics = 4, Traits = { "career_officer" } };
        c.NavyLeader = new NavyLeaderRole { Coordination = 5 };
        c.Advisor!.AllowedScript = "original_tag = TST";
        project.Characters.Add(c);

        var loaded = ProjectFile.Deserialize(ProjectFile.Serialize(project)).Characters.Single();

        Assert.Equal("TST_john_smith", loaded.Id);
        Assert.Equal("John Smith", loaded.Name);
        Assert.Equal("TST", loaded.CountryTag);
        Assert.False(loaded.RecruitedAtStart);
        Assert.Equal("GFX_idea_smith", loaded.Portraits.ArmySmall);
        Assert.Equal("conservatism", loaded.Leader!.SubIdeology);
        Assert.Equal(new DateOnly(1965, 1, 1), loaded.Leader.Expire);
        Assert.Equal(new[] { "british_bulldog" }, loaded.Leader.Traits);
        Assert.Equal(150, loaded.Advisor!.Cost);
        Assert.Equal("original_tag = TST", loaded.Advisor.AllowedScript);
        Assert.Equal(4, loaded.ArmyLeader!.Logistics);
        Assert.Equal(5, loaded.NavyLeader!.Coordination);
    }

    [Fact]
    public void ProjectWithoutCharactersLoadsEmpty()
    {
        var project = Project();
        Assert.DoesNotContain("\"Characters\"", ProjectFile.Serialize(project).Replace("\"Characters\": null", ""));
        Assert.Empty(ProjectFile.Deserialize(ProjectFile.Serialize(project)).Characters);
    }

    // ---------------- undo ----------------

    [Fact]
    public void AddAndDeleteUndo()
    {
        var project = Project();
        var a = Smith();
        var b = new Character { Id = "TST_b", CountryTag = "TST" };

        project.History.Execute(new AddCharacterCommand(project, a));
        project.History.Execute(new AddCharacterCommand(project, b));
        project.History.Execute(new RemoveCharacterCommand(project, a));
        Assert.Equal(new[] { b }, project.Characters);

        project.History.Undo();
        Assert.Equal(new[] { a, b }, project.Characters);   // back in its old place

        project.History.Undo();
        project.History.Undo();
        Assert.Empty(project.Characters);

        project.History.Redo();
        Assert.Equal(new[] { a }, project.Characters);
    }

    [Fact]
    public void RoleChangeUndo()
    {
        var project = Project();
        var c = Smith();
        project.Characters.Add(c);
        var leader = c.Leader;

        project.History.Execute(new PropertyChangeCommand<CountryLeaderRole?>("remove", () => c.Leader, x => c.Leader = x, null));
        Assert.Null(c.Leader);

        project.History.Undo();
        Assert.Same(leader, c.Leader);
    }

    // ---------------- export ----------------

    [Fact]
    public void CharacterFileMatchesTheGameSyntax()
    {
        var project = Project();
        var c = Smith();
        c.ArmyLeader = new ArmyLeaderRole { Skill = 3, Attack = 2, Defense = 4, Planning = 1, Logistics = 5, Traits = { "career_officer" } };
        c.NavyLeader = new NavyLeaderRole { Skill = 2, Maneuvering = 3, Coordination = 4 };
        project.Characters.Add(c);

        var result = ModExporter.Export(project);
        var text = Read("common/characters/TST.txt");

        Assert.Empty(result.Warnings);
        Assert.StartsWith(CountryExporter.GeneratedMarker + "\ncharacters = {\n\tTST_john_smith = {\n\t\tname = TST_john_smith\n", text);
        Assert.Contains(
            "\t\tportraits = {\n" +
            "\t\t\tcivilian = {\n\t\t\t\tlarge = \"gfx/leaders/TST/smith.dds\"\n\t\t\t}\n" +
            "\t\t\tarmy = {\n\t\t\t\tsmall = \"GFX_idea_smith\"\n\t\t\t}\n" +
            "\t\t}\n", text);
        Assert.Contains(
            "\t\tcountry_leader = {\n\t\t\tideology = conservatism\n\t\t\ttraits = { british_bulldog }\n" +
            "\t\t\texpire = \"1965.1.1.1\"\n\t\t\tid = -1\n\t\t}\n", text);
        Assert.Contains(
            "\t\tadvisor = {\n\t\t\tslot = political_advisor\n\t\t\tidea_token = TST_john_smith\n\t\t\tcost = 150\n" +
            "\t\t\tallowed = {\n\t\t\t\toriginal_tag = TST\n\t\t\t}\n\t\t\ttraits = { economic_organizer }\n\t\t}\n", text);
        Assert.Contains(
            "\t\tcorps_commander = {\n\t\t\ttraits = { career_officer }\n\t\t\tskill = 3\n\t\t\tattack_skill = 2\n" +
            "\t\t\tdefense_skill = 4\n\t\t\tplanning_skill = 1\n\t\t\tlogistics_skill = 5\n\t\t}\n", text);
        Assert.Contains(
            "\t\tnavy_leader = {\n\t\t\tskill = 2\n\t\t\tattack_skill = 1\n\t\t\tdefense_skill = 1\n" +
            "\t\t\tmaneuvering_skill = 3\n\t\t\tcoordination_skill = 4\n\t\t}\n", text);
        Assert.EndsWith("\t}\n}\n", text);

        // the whole file must parse as Paradox script
        Assert.True(HOI4Builder.Core.Script.PdxParser.TryParse(text, out _, out _));
    }

    [Fact]
    public void FieldMarshalUsesItsOwnBlock()
    {
        var project = Project();
        project.Characters.Add(new Character { Id = "TST_fm", CountryTag = "TST", ArmyLeader = new ArmyLeaderRole { FieldMarshal = true } });

        ModExporter.Export(project);

        Assert.Contains("\t\tfield_marshal = {\n", Read("common/characters/TST.txt"));
        Assert.DoesNotContain("corps_commander", Read("common/characters/TST.txt"));
    }

    [Fact]
    public void AdvisorScriptsAreWrittenAndBrokenOnesLeftOut()
    {
        var project = Project();
        var c = Smith();
        c.Advisor!.AllowedScript = "original_tag = TST\nhas_dlc = \"Man the Guns\"";
        c.Advisor.AvailableScript = "has_government = {";
        c.Advisor.Ledger = "army";
        c.Advisor.IdeaToken = "smith_idea";
        project.Characters.Add(c);

        var result = ModExporter.Export(project);
        var text = Read("common/characters/TST.txt");

        Assert.Contains("\t\t\tidea_token = smith_idea\n\t\t\tledger = army\n", text);
        Assert.Contains("\t\t\tallowed = {\n\t\t\t\toriginal_tag = TST\n\t\t\t\thas_dlc = \"Man the Guns\"\n\t\t\t}\n", text);
        Assert.DoesNotContain("available", text);
        Assert.Contains(result.Warnings, w => w.Contains("TST_john_smith's advisor 'available' script"));
    }

    [Fact]
    public void HistoryRecruitsTheStartingCharacters()
    {
        var project = Project();
        project.Characters.Add(Smith());
        project.Characters.Add(new Character { Id = "TST_later", CountryTag = "TST", RecruitedAtStart = false, NavyLeader = new() });
        project.Characters.Add(new Character { Id = "TST_nobody", CountryTag = "TST" });   // no role: not exported

        ModExporter.Export(project);
        var history = Read("history/countries/TST - Testland.txt");

        Assert.Contains("\nrecruit_character = TST_john_smith\n", history);
        Assert.DoesNotContain("TST_later", history);
        Assert.DoesNotContain("TST_nobody", history);
        Assert.Contains("TST_later", Read("common/characters/TST.txt"));
    }

    [Fact]
    public void NamesGoToLocalisation()
    {
        var project = Project();
        project.Characters.Add(Smith());
        project.Characters.Add(new Character { Id = "TST_x", Name = "Say \"hi\"", CountryTag = "TST", NavyLeader = new() });

        ModExporter.Export(project);
        var path = ModFile("localisation/english/test_mod_characters_l_english.yml");

        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, File.ReadAllBytes(path).Take(3).ToArray());
        var text = File.ReadAllText(path);
        Assert.StartsWith("l_english:\n", text);
        Assert.Contains(" TST_john_smith:0 \"John Smith\"\n", text);
        Assert.Contains(" TST_x:0 \"Say \\\"hi\\\"\"\n", text);
    }

    [Fact]
    public void BaseGameCountryGetsASeparateFileAndIsRecruitedOnStartup()
    {
        var project = Project();
        project.Characters.Add(new Character { Id = "GER_new_general", CountryTag = "GER", ArmyLeader = new() });
        project.Characters.Add(new Character { Id = "GER_later", CountryTag = "GER", RecruitedAtStart = false, NavyLeader = new() });
        project.Characters.Add(Smith());   // a mod country: recruited by its history file instead

        var result = ModExporter.Export(project);

        Assert.Empty(result.Warnings);
        Assert.False(File.Exists(ModFile("common/characters/GER.txt")));   // would replace the game's own
        Assert.True(File.Exists(ModFile("common/characters/GER_test_mod.txt")));

        var onActions = Read("common/on_actions/test_mod_characters.txt");
        Assert.Equal(
            CountryExporter.GeneratedMarker + "\n" +
            "on_actions = {\n\ton_startup = {\n\t\teffect = {\n" +
            "\t\t\tGER = {\n\t\t\t\trecruit_character = GER_new_general\n\t\t\t}\n" +
            "\t\t}\n\t}\n}\n", onActions);
        Assert.True(HOI4Builder.Core.Script.PdxParser.TryParse(onActions, out _, out _));
    }

    [Fact]
    public void OnActionsFileIsRetiredWhenNoLongerNeeded()
    {
        var project = Project();
        var general = new Character { Id = "GER_new_general", CountryTag = "GER", ArmyLeader = new() };
        project.Characters.Add(general);
        ModExporter.Export(project);

        general.RecruitedAtStart = false;
        ModExporter.Export(project);

        Assert.False(File.Exists(ModFile("common/on_actions/test_mod_characters.txt")));
        Assert.True(File.Exists(ExportBackup.PathFor(ModFile(""), ModFile("common/on_actions/test_mod_characters.txt"))));
    }

    [Fact]
    public void LocalPortraitsAreCopiedIntoTheMod()
    {
        var project = Project();
        var image = Path.Combine(_root, "smith.DDS");
        File.WriteAllBytes(image, new byte[] { 1, 2, 3 });
        var c = Smith();
        c.Portraits = new CharacterPortraits { CivilianLarge = image, ArmySmall = "GFX_idea_smith" };
        project.Characters.Add(c);

        var result = ModExporter.Export(project);

        Assert.Empty(result.Warnings);
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(ModFile("gfx/leaders/TST/TST_john_smith_civilian_large.dds")));
        var text = Read("common/characters/TST.txt");
        Assert.Contains("large = \"gfx/leaders/TST/TST_john_smith_civilian_large.dds\"\n", text);
        Assert.Contains("small = \"GFX_idea_smith\"\n", text);   // sprite names are written as they are
        Assert.DoesNotContain(_root, text);
    }

    [Fact]
    public void MissingPortraitFileIsLeftOutWithAWarning()
    {
        var project = Project();
        var c = Smith();
        c.Portraits = new CharacterPortraits { CivilianLarge = Path.Combine(_root, "gone.dds") };
        project.Characters.Add(c);

        var result = ModExporter.Export(project);

        Assert.DoesNotContain("portraits", Read("common/characters/TST.txt"));
        Assert.Contains(result.Warnings, w => w.Contains("gone.dds") && w.Contains("was not found"));
        Assert.Contains(CharacterIssues(project), i => i.Message.Contains("gone.dds was not found"));
    }

    [Fact]
    public void PortraitOfAnotherFormatWarns()
    {
        var project = Project();
        var image = Path.Combine(_root, "smith.jpg");
        File.WriteAllBytes(image, new byte[] { 1 });
        var c = Smith();
        c.Portraits.CivilianLarge = image;
        project.Characters.Add(c);

        Assert.Contains(CharacterIssues(project), i => i.Message.Contains("smith.jpg is not a .dds, .png or .tga"));
    }

    [Fact]
    public void RemovedCharactersRetireTheirFiles()
    {
        var project = Project();
        project.Characters.Add(Smith());
        ModExporter.Export(project);
        var handWritten = ModFile("common/characters/ZZZ.txt");
        File.WriteAllText(handWritten, "characters = { }\n");

        project.Characters.Clear();
        var result = ModExporter.Export(project);

        Assert.False(File.Exists(ModFile("common/characters/TST.txt")));
        Assert.True(File.Exists(ExportBackup.PathFor(ModFile(""), ModFile("common/characters/TST.txt"))));
        Assert.False(File.Exists(ModFile("localisation/english/test_mod_characters_l_english.yml")));
        Assert.True(File.Exists(handWritten));
        Assert.Contains(result.Warnings, w => w.Contains("Retired common/characters/TST.txt"));
        Assert.DoesNotContain("recruit_character", Read("history/countries/TST - Testland.txt"));
    }

    [Fact]
    public void SecondExportWritesNothing()
    {
        var project = Project();
        project.Characters.Add(Smith());
        ModExporter.Export(project);

        var second = ModExporter.Export(project);

        Assert.Empty(second.Written);
        Assert.Empty(second.Warnings);
    }

    // ---------------- health ----------------

    [Fact]
    public void BareGroupsTakeTheGamesSubIdeologies()
    {
        var project = Project();
        project.FindIdeology("democratic")!.SubIdeologies.Add(new SubIdeology("my_democracy"));

        var map = LeaderIdeologies.For(project);

        Assert.Equal("democratic", map["my_democracy"]);   // the project's own list
        Assert.False(map.ContainsKey("conservatism"));      // ... replaces the game's
        Assert.Equal("fascism", map["nazism"]);            // bare group: the game's list
        Assert.Equal("fascism", LeaderIdeologies.GroupOf(project, "fascism_ideology"));
    }

    [Fact]
    public void UnknownLeaderIdeologyIsNotFlaggedWithoutTheGamesList()
    {
        var project = Project();
        project.GameInstallFolder = null;   // fascism etc. are bare and can't be read
        var c = Smith();
        c.Leader!.SubIdeology = "nazism";
        project.Characters.Add(c);

        Assert.DoesNotContain(CharacterIssues(project), i => i.Message.Contains("leads as"));
    }

    private static List<HealthIssue> CharacterIssues(ModProject project) =>
        ProjectHealth.Evaluate(project).Issues.Where(i => i.Target.Area == HealthArea.Character).ToList();

    [Fact]
    public void HealthyCharacterHasNoIssues()
    {
        var project = Project();
        project.Characters.Add(Smith());

        Assert.Empty(CharacterIssues(project));
    }

    [Fact]
    public void DuplicateIdsAreAnError()
    {
        var project = Project();
        project.Characters.Add(Smith());
        project.Characters.Add(Smith());

        var issue = Assert.Single(CharacterIssues(project), i => i.Message.Contains("is used by 2 characters"));
        Assert.Equal(HealthSeverity.Error, issue.Severity);
        Assert.Equal("TST_john_smith", issue.Target.CharacterId);
        Assert.Equal("TST", issue.Target.CountryTag);
    }

    [Fact]
    public void MissingOwnerAndLeaderIdeologyAreErrors()
    {
        var project = Project();
        project.Characters.Add(new Character { Id = "nobody", Leader = new CountryLeaderRole() });

        var errors = CharacterIssues(project).Where(i => i.Severity == HealthSeverity.Error).Select(i => i.Message).ToList();

        Assert.Contains("nobody belongs to no country.", errors);
        Assert.Contains("nobody is a country leader without an ideology.", errors);
    }

    [Fact]
    public void SanityWarnings()
    {
        var project = Project();
        project.Characters.Add(new Character { Id = "TST_a", Name = "A", CountryTag = "TST" });
        project.Characters.Add(new Character { Id = "TST_b", Name = "B", CountryTag = "XYZ", NavyLeader = new NavyLeaderRole { Skill = 0 } });
        project.Characters.Add(new Character { Id = "TST_c", Name = "C", CountryTag = "TST",
            Leader = new CountryLeaderRole { SubIdeology = "made_up" },
            Advisor = new AdvisorRole { Slot = "chef", Traits = { "bad trait!" } } });

        var warnings = CharacterIssues(project).Where(i => i.Severity == HealthSeverity.Warning).Select(i => i.Message).ToList();

        Assert.Contains(warnings, w => w.StartsWith("TST_a has no role"));
        Assert.Contains(warnings, w => w.StartsWith("TST_b belongs to XYZ, which is not a country"));
        Assert.Contains(warnings, w => w.StartsWith("TST_b has an admiral skill below 1"));
        Assert.Contains(warnings, w => w.StartsWith("TST_c leads as made_up"));
        Assert.Contains(warnings, w => w.StartsWith("TST_c uses the advisor slot chef"));
        Assert.Contains(warnings, w => w.Contains("bad trait!"));
    }

    [Fact]
    public void TwoStartingLeadersOfTheRulingIdeologyWarn()
    {
        var project = Project();
        project.Characters.Add(Smith());
        var second = Smith().Copy("TST_second");
        second.Advisor = null;
        project.Characters.Add(second);

        var issue = Assert.Single(CharacterIssues(project), i => i.Message.Contains("democratic leaders"));
        Assert.Equal("TST_second", issue.Target.CharacterId);
    }

    [Fact]
    public void SharedIdeaTokenWarns()
    {
        var project = Project();
        project.Characters.Add(new Character { Id = "TST_a", Name = "A", CountryTag = "TST", Advisor = new AdvisorRole { IdeaToken = "same" } });
        project.Characters.Add(new Character { Id = "TST_b", Name = "B", CountryTag = "TST", Advisor = new AdvisorRole { IdeaToken = "same" } });

        Assert.Contains(CharacterIssues(project), i => i.Message.Contains("same advisor idea token same"));
    }
    // country_leader and unit_leader trait files plus their names in the fake install
    private ModProject ProjectWithTraits()
    {
        var project = Project();
        var hoi4 = project.GameInstallFolder!;
        Directory.CreateDirectory(Path.Combine(hoi4, "common", "country_leader"));
        File.WriteAllText(Path.Combine(hoi4, "common", "country_leader", "00_traits.txt"),
            "leader_traits = {\n british_bulldog = { random = no }\n economic_organizer = { }\n}\n");
        Directory.CreateDirectory(Path.Combine(hoi4, "common", "unit_leader"));
        File.WriteAllText(Path.Combine(hoi4, "common", "unit_leader", "00_traits.txt"),
            "leader_traits = {\n career_officer = { type = land trait_type = personality_trait }\n" +
            " spotter = { type = navy trait_type = personality_trait }\n" +
            " brilliant_strategist = { type = all trait_type = personality_trait }\n" +
            " desert_fox = { type = { land navy } trait_type = assignable_terrain_trait }\n" +
            " infiltration_expert = { type = operative }\n}\n");
        Directory.CreateDirectory(Path.Combine(hoi4, "localisation", "english"));
        File.WriteAllText(Path.Combine(hoi4, "localisation", "english", "traits_l_english.yml"),
            "\uFEFFl_english:\n british_bulldog:0 \"British Bulldog\"\n career_officer: \"§YCareer Officer§!\"\n");
        return project;
    }

    [Fact]
    public void GameTraitsAreSplitByRole()
    {
        var hoi4 = ProjectWithTraits().GameInstallFolder;

        var leader = GameTraits.For(hoi4, TraitRole.CountryLeader);
        var army = GameTraits.For(hoi4, TraitRole.Army).Select(t => t.Id).ToList();
        var navy = GameTraits.For(hoi4, TraitRole.Navy).Select(t => t.Id).ToList();

        Assert.Equal(new[] { "british_bulldog", "economic_organizer" }, leader.Select(t => t.Id).OrderBy(x => x));
        Assert.Equal("British Bulldog", leader.Single(t => t.Id == "british_bulldog").Name);
        Assert.Equal("economic_organizer", leader.Single(t => t.Id == "economic_organizer").Name);
        Assert.Equal(new[] { "brilliant_strategist", "career_officer", "desert_fox" }, army.OrderBy(x => x));
        Assert.Equal(new[] { "brilliant_strategist", "desert_fox", "spotter" }, navy.OrderBy(x => x));

        var officer = GameTraits.Find(hoi4, TraitRole.Army, "career_officer")!;
        Assert.Equal("Career Officer", officer.Name);
        Assert.Equal("personality", officer.Kind);
        Assert.Equal("Career Officer (career_officer)", officer.Display);
    }

    [Fact]
    public void NoInstallMeansNoGameTraits()
    {
        Assert.Empty(GameTraits.For(null, TraitRole.Army));
        Assert.False(GameTraits.IsAvailable(Path.Combine(_root, "nowhere")));
    }

    [Fact]
    public void TraitsTheGameLacksForTheRoleWarn()
    {
        var project = ProjectWithTraits();
        var smith = Smith(); // british_bulldog, economic_organizer: both known
        smith.ArmyLeader = new ArmyLeaderRole { Traits = { "career_officer", "spotter" } };
        project.Characters.Add(smith);

        var warnings = CharacterIssues(project).Select(i => i.Message).Where(m => m.Contains("does not define")).ToList();

        Assert.Equal(new[] { "TST_john_smith has general traits the game does not define for that role: spotter. Fine if the mod defines them." }, warnings);
    }
    // the game's GER characters: modelled parts plus things the editor keeps as script
    private ModProject ProjectWithGameCharacters()
    {
        var project = Project();
        var hoi4 = project.GameInstallFolder!;
        Directory.CreateDirectory(Path.Combine(hoi4, "common", "characters"));
        File.WriteAllText(Path.Combine(hoi4, "common", "characters", "GER.txt"), """
            characters={
            	GER_adolf_hitler={
            		name=GER_adolf_hitler
            		portraits={
            			civilian={
            				large=GFX_portrait_GER_adolf_hitler
            			}
            			army={
            				small="GFX_idea_GER_adolf_hitler"
            			}
            		}
            		country_leader={
            			ideology=nazism
            			traits={ dictator }
            			expire="1965.1.1.1"
            			id=-1
            		}
            		advisor={
            			slot = political_advisor
            			idea_token = GER_hitler_advisor
            			cost = 150
            			allowed = { original_tag = GER }
            			available = { has_government = fascism }
            			visible = { always = no }
            			traits = { silent_workhorse }
            			ai_will_do = { base = 1 }
            		}
            		gender = male
            	}
            	GER_erwin_rommel={
            		name="Erwin Rommel"
            		corps_commander={
            			traits={ desert_fox }
            			skill=4
            			attack_skill=4
            			defense_skill=2
            			planning_skill=3
            			logistics_skill=2
            			legacy_id=703
            		}
            		instance = { allowed = { always = yes } }
            	}
            }
            """);
        var history = Path.Combine(hoi4, "history", "countries");
        Directory.CreateDirectory(history);
        File.WriteAllText(Path.Combine(history, "GER - Germany.txt"),
            "capital = 64\n1939.1.1 = { recruit_character = GER_erwin_rommel }\nrecruit_character = GER_adolf_hitler\n");
        Directory.CreateDirectory(Path.Combine(hoi4, "localisation", "english"));
        File.WriteAllText(Path.Combine(hoi4, "localisation", "english", "characters_l_english.yml"),
            "l_english:\n GER_adolf_hitler:0 \"Adolf Hitler\"\n");
        return project;
    }

    private List<Character> ImportGer(ModProject project)
    {
        var warnings = new List<string>();
        var list = CharacterImporter.Import(project.GameInstallFolder!, "GER", warnings);
        Assert.Empty(warnings);
        foreach (var c in list)
            project.Characters.Add(c);
        return list;
    }

    [Fact]
    public void ImportReadsWhatTheEditorShowsAndKeepsTheRest()
    {
        var project = ProjectWithGameCharacters();
        var list = ImportGer(project);

        Assert.Equal(new[] { "GER_adolf_hitler", "GER_erwin_rommel" }, list.Select(c => c.Id));
        Assert.Equal(new[] { "GER_adolf_hitler", "GER_erwin_rommel" }, CharacterImporter.GameIds(project.GameInstallFolder, "GER"));

        var hitler = list[0];
        Assert.Equal("Adolf Hitler", hitler.Name);
        Assert.Equal("GER_adolf_hitler", hitler.NameKey);
        Assert.Equal("GER.txt", hitler.GameFile);
        Assert.Equal("GER", hitler.CountryTag);
        Assert.False(hitler.RecruitedAtStart);
        Assert.True(hitler.RecruitedByGame);
        Assert.Equal("GFX_portrait_GER_adolf_hitler", hitler.Portraits.CivilianLarge);
        Assert.Equal("GFX_idea_GER_adolf_hitler", hitler.Portraits.ArmySmall);
        Assert.Equal("nazism", hitler.Leader!.SubIdeology);
        Assert.Equal(new DateOnly(1965, 1, 1), hitler.Leader.Expire);
        Assert.Equal(new[] { "dictator" }, hitler.Leader.Traits);
        Assert.Equal("", hitler.Leader.ExtraScript);
        Assert.Equal("GER_hitler_advisor", hitler.Advisor!.IdeaToken);
        Assert.Equal(150, hitler.Advisor.Cost);
        Assert.Equal("original_tag = GER", hitler.Advisor.AllowedScript);
        Assert.Equal("has_government = fascism", hitler.Advisor.AvailableScript);
        Assert.Contains("visible", hitler.Advisor.ExtraScript);
        Assert.Contains("ai_will_do", hitler.Advisor.ExtraScript);
        Assert.Equal("gender = male", hitler.ExtraScript);

        var rommel = list[1];
        Assert.Equal("Erwin Rommel", rommel.Name);       // a plain name, not a key
        Assert.True(rommel.RecruitedByGame);              // recruited inside a date block
        Assert.False(rommel.ArmyLeader!.FieldMarshal);
        Assert.Equal(3, rommel.ArmyLeader.Planning);
        Assert.Equal("legacy_id = 703", rommel.ArmyLeader.ExtraScript);
        Assert.StartsWith("instance", rommel.ExtraScript);
    }

    // every entry of a block, order-free, so a re-export can be compared with the game's file
    private static string Canon(HOI4Builder.Core.Script.PdxValue value) => value switch
    {
        HOI4Builder.Core.Script.PdxScalar s => s.Text,
        HOI4Builder.Core.Script.PdxBlock b => "{" + string.Join(" ", b.Entries
            .Select(e => (e.Key ?? "") + "=" + Canon(e.Value)).OrderBy(x => x, StringComparer.Ordinal)) + "}",
        _ => "",
    };

    [Fact]
    public void ImportedCharactersExportAsTheGameHadThem()
    {
        var project = ProjectWithGameCharacters();
        ImportGer(project);

        var result = ModExporter.Export(project);

        var game = HOI4Builder.Core.Script.PdxParser.ParseFile(Path.Combine(project.GameInstallFolder!, "common", "characters", "GER.txt"));
        var mod = HOI4Builder.Core.Script.PdxParser.Parse(Read("common/characters/GER.txt"));
        Assert.Equal(Canon(game), Canon(mod));
        Assert.StartsWith(CountryExporter.GeneratedMarker, Read("common/characters/GER.txt"));

        // unchanged names need no localisation, and the game's history recruits them
        Assert.False(File.Exists(ModFile(CharacterExporter.LocalisationPath(project))));
        Assert.False(File.Exists(ModFile(CharacterExporter.ReplaceLocalisationPath(project))));
        Assert.False(File.Exists(ModFile(CharacterExporter.OnActionsPath(project))));
        Assert.DoesNotContain(result.Warnings, w => w.Contains("character"));
    }

    [Fact]
    public void RenamedGameCharactersGoToReplaceLocalisation()
    {
        var project = ProjectWithGameCharacters();
        var list = ImportGer(project);
        list[0].Name = "Der Führer";
        list[1].Name = "Rommel";

        ModExporter.Export(project);

        Assert.Contains("GER_adolf_hitler:0 \"Der Führer\"", Read(CharacterExporter.ReplaceLocalisationPath(project)));
        var file = Read("common/characters/GER.txt");
        Assert.Contains("name = GER_adolf_hitler", file);
        Assert.Contains("name = \"Rommel\"", file);
    }

    [Fact]
    public void ImportedCharactersSurviveSaveAndLoad()
    {
        var project = ProjectWithGameCharacters();
        ImportGer(project);
        var path = Path.Combine(_root, "p.hoi4proj");
        ProjectFile.Save(project, path);

        var loaded = ProjectFile.Load(path).Characters;

        Assert.Equal("GER.txt", loaded[0].GameFile);
        Assert.Equal("GER_adolf_hitler", loaded[0].NameKey);
        Assert.Equal("Adolf Hitler", loaded[0].GameName);
        Assert.True(loaded[0].RecruitedByGame);
        Assert.Contains("ai_will_do", loaded[0].Advisor!.ExtraScript);
        Assert.Equal("legacy_id = 703", loaded[1].ArmyLeader!.ExtraScript);
    }

    [Fact]
    public void DeletingAnImportedCharacterAndRecruitingTwiceWarn()
    {
        var project = ProjectWithGameCharacters();
        var list = ImportGer(project);
        project.Characters.Remove(list[1]);
        list[0].RecruitedAtStart = true;

        var warnings = CharacterIssues(project).Select(i => i.Message).ToList();

        Assert.Contains(warnings, w => w.StartsWith("The mod's common/characters/GER.txt replaces the game's") && w.Contains("GER_erwin_rommel"));
        Assert.Contains(warnings, w => w.Contains("recruited at start by the mod and by the game's history file"));
    }
}
