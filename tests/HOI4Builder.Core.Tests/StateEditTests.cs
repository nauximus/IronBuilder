using HOI4Builder.Core.Map;
using HOI4Builder.Core.Projects;
using Xunit;

namespace HOI4Builder.Core.Tests;

public sealed class StateEditTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "hoi4builder-state-tests-" + Guid.NewGuid().ToString("N"));

    public StateEditTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private const string Brandenburg = """
        state = {
            id = 64
            name = "STATE_64"
            manpower = 7265029
            state_category = megalopolis
            history = {
                owner = GER
                add_core_of = GER
                add_core_of = PRE
                victory_points = { 6521 50 }
                buildings = { infrastructure = 4 arms_factory = 5 }
                1939.1.1 = {
                    owner = SOV
                    buildings = { arms_factory = 10 }
                }
            }
            provinces = { 375 6521 }
        }
        """;

    // a game folder with two states (GER's Brandenburg and POL's Warsaw) and their tags
    private string Game()
    {
        var game = Path.Combine(_root, "game");
        Directory.CreateDirectory(Path.Combine(game, "history", "states"));
        Directory.CreateDirectory(Path.Combine(game, "common", "country_tags"));
        File.WriteAllText(Path.Combine(game, "history", "states", "64-Brandenburg.txt"), Brandenburg);
        File.WriteAllText(Path.Combine(game, "history", "states", "10-Warszawa.txt"),
            "state = { id = 10 name = \"STATE_10\" history = { owner = POL add_core_of = POL } provinces = { 1 } }");
        File.WriteAllText(Path.Combine(game, "common", "country_tags", "00_countries.txt"),
            "GER = \"countries/Germany.txt\"\nPOL = \"countries/Poland.txt\"\nSOV = \"countries/Soviet Union.txt\"\n");
        return game;
    }

    private ModProject Project()
    {
        var project = ModProject.CreateNew("Test Mod", "test_mod", "1.19.*", Path.Combine(_root, "mod"));
        project.GameInstallFolder = Game();
        return project;
    }

    private static StateInfo State(ModProject project, int id) => BaseGameIndex.For(project).States[id];

    // ---- the ownership value ----

    [Fact]
    public void OwnershipSortsDedupesAndDropsControllerEqualToOwner()
    {
        var o = new StateOwnership("GER", "GER", new[] { "PRE", "GER", "GER" }, new[] { "" });

        Assert.Null(o.Controller);
        Assert.Equal(new[] { "GER", "PRE" }, o.Cores);
        Assert.Empty(o.Claims);
        Assert.Equal(o, new StateOwnership("GER", null, new[] { "GER", "PRE" }, Array.Empty<string>()));
    }

    [Fact]
    public void ChangeStoresAnEditUndoRemovesIt()
    {
        var project = Project();
        var state = State(project, 64);

        var command = StateEditing.Change(project, state, o => o.WithOwner("POL"), "Give")!;
        project.History.Execute(command);

        Assert.Equal("POL", project.StateEdits[64].Owner);
        Assert.Equal(new[] { "GER", "PRE" }, project.StateEdits[64].Cores);   // cores kept

        project.History.Undo();
        Assert.Empty(project.StateEdits);

        project.History.Redo();
        Assert.Equal("POL", project.StateEdits[64].Owner);
    }

    [Fact]
    public void ChangingBackToTheGameValueRemovesTheEdit()
    {
        var project = Project();
        var state = State(project, 64);
        project.History.Execute(StateEditing.Change(project, state, o => o.WithClaim("POL", true), "Claim")!);

        project.History.Execute(StateEditing.Change(project, state, o => o.WithClaim("POL", false), "Unclaim")!);

        Assert.Empty(project.StateEdits);
    }

    [Fact]
    public void NoChangeGivesNoCommand()
    {
        var project = Project();
        Assert.Null(StateEditing.Change(project, State(project, 64), o => o.WithOwner("GER"), "Same"));
    }

    [Fact]
    public void ProjectFileKeepsStateEdits()
    {
        var project = Project();
        project.StateEdits[64] = new StateOwnership("POL", "SOV", new[] { "POL" }, new[] { "GER" });

        var loaded = ProjectFile.Deserialize(ProjectFile.Serialize(project));

        Assert.Equal(project.StateEdits[64], loaded.StateEdits[64]);
    }

    // ---- export ----

    [Fact]
    public void RewriteReplacesOnlyStartOwnership()
    {
        var text = StateExporter.Rewrite(Brandenburg, new StateOwnership("POL", "SOV", new[] { "POL" }, new[] { "GER" }));
        var state = StateFiles.Parse("64.txt", text, new List<string>())!;

        Assert.StartsWith(StateExporter.GeneratedMarker + "\n", text);
        Assert.Equal("POL", state.Owner);
        Assert.Equal("SOV", state.Controller);
        Assert.Equal(new[] { "POL" }, state.Cores);
        Assert.Equal(new[] { "GER" }, state.Claims);

        // the rest of the file is still there, including the dated block's own owner
        Assert.Contains("1939.1.1", text);
        Assert.Contains("owner = SOV", text);
        Assert.Contains("arms_factory = 10", text);
        Assert.Contains("victory_points", text);
        Assert.Contains("megalopolis", text);
        Assert.Equal(new[] { 375, 6521 }, state.Provinces);
    }

    [Fact]
    public void RewriteAddsAHistoryBlockWhenThereIsNone()
    {
        var text = StateExporter.Rewrite("state = { id = 5 provinces = { 1 } }", new StateOwnership("AAA", null, new[] { "AAA" }, Array.Empty<string>()));
        var state = StateFiles.Parse("5.txt", text, new List<string>())!;

        Assert.Equal("AAA", state.Owner);
        Assert.Equal(new[] { "AAA" }, state.Cores);
    }

    private string ModFile(string relative) =>
        Path.Combine(_root, "mod", "test_mod", relative.Replace('/', Path.DirectorySeparatorChar));

    [Fact]
    public void ExportWritesChangedStatesUnderTheGamesFileName()
    {
        var project = Project();
        project.StateEdits[64] = new StateOwnership("POL", null, new[] { "POL" }, Array.Empty<string>());

        var result = ModExporter.Export(project);

        Assert.Contains("test_mod/history/states/64-Brandenburg.txt", result.Written);
        Assert.False(File.Exists(ModFile("history/states/10-Warszawa.txt")));
        Assert.Equal("POL", StateFiles.Parse("64.txt", File.ReadAllText(ModFile("history/states/64-Brandenburg.txt")), new())!.Owner);
    }

    [Fact]
    public void RevertedStateIsRetiredOnTheNextExport()
    {
        var project = Project();
        project.StateEdits[64] = new StateOwnership("POL", null, Array.Empty<string>(), Array.Empty<string>());
        ModExporter.Export(project);

        project.StateEdits.Clear();
        var result = ModExporter.Export(project);

        Assert.False(File.Exists(ModFile("history/states/64-Brandenburg.txt")));
        Assert.True(File.Exists(ExportBackup.PathFor(ModFile(""), ModFile("history/states/64-Brandenburg.txt"))));
        Assert.Contains(result.Warnings, w => w.Contains("Retired history/states/64-Brandenburg.txt"));
    }

    [Fact]
    public void HandWrittenStateFilesAreLeftAlone()
    {
        var project = Project();
        var mine = ModFile("history/states/99-Mine.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(mine)!);
        File.WriteAllText(mine, "state = { id = 99 }");
        project.StateEdits[64] = new StateOwnership("POL", null, Array.Empty<string>(), Array.Empty<string>());

        ModExporter.Export(project);

        Assert.True(File.Exists(mine));
    }

    [Fact]
    public void EditOfAStateTheGameDoesNotHaveIsAWarning()
    {
        var project = Project();
        project.StateEdits[777] = new StateOwnership("POL", null, Array.Empty<string>(), Array.Empty<string>());

        var result = ModExporter.Export(project);

        Assert.Contains(result.Warnings, w => w.Contains("States 777"));
    }

    // ---- health ----

    private static IEnumerable<HealthIssue> Issues(ModProject project) => ProjectHealth.Evaluate(project).Issues;

    [Fact]
    public void NewCountryWithoutStatesIsWarned()
    {
        var project = Project();
        project.Countries.Add(new Country("TST", "Testland"));

        var issue = Assert.Single(Issues(project), i => i.Message.Contains("owns no states"));
        Assert.Equal(HealthArea.Map, issue.Target.Area);
        Assert.Equal("TST", issue.Target.CountryTag);

        project.StateEdits[10] = new StateOwnership("TST", null, Array.Empty<string>(), Array.Empty<string>());
        Assert.DoesNotContain(Issues(project), i => i.Message.Contains("owns no states"));
    }

    [Fact]
    public void BaseGameCountriesAreNotAskedToOwnStates()
    {
        var project = Project();
        project.Countries.Add(new Country("SOV", "SOV"));   // owns nothing at the start in this test game

        Assert.DoesNotContain(Issues(project), i => i.Message.Contains("owns no states"));
    }

    [Fact]
    public void CapitalOwnedBySomeoneElseIsWarned()
    {
        var project = Project();
        project.Countries.Add(new Country("TST", "Testland") { CapitalStateId = 64 });
        project.StateEdits[10] = new StateOwnership("TST", null, Array.Empty<string>(), Array.Empty<string>());

        var issue = Assert.Single(Issues(project), i => i.Message.Contains("capital"));
        Assert.Contains("owned by GER", issue.Message);
        Assert.Equal(64, issue.Target.StateId);
    }

    [Fact]
    public void EditsNamingUnknownCountriesAreWarned()
    {
        var project = Project();
        project.StateEdits[64] = new StateOwnership("GER", null, new[] { "XYZ" }, Array.Empty<string>());

        Assert.Single(Issues(project), i => i.Message.Contains("XYZ, which is not a country"));
    }
}
