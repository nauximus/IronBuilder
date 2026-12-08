using HOI4Builder.Core.Map;
using HOI4Builder.Core.Projects;
using Xunit;

namespace HOI4Builder.Core.Tests;

// Map editing on a tiny 4x2 test map:
//   row 0: 1 1 2 3
//   row 1: 1 1 2 3
// 1 and 2 are land in state 1, 3 is sea; all are in strategic region 1.
public sealed class MapEditTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "hoi4builder-mapedit-tests-" + Guid.NewGuid().ToString("N"));

    public MapEditTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private const int Red = 0xFF0000, Green = 0x00FF00, Blue = 0x0000FF;

    private static byte[] Bmp24(int[][] rows)
    {
        using var ms = new MemoryStream();
        int h = rows.Length, w = rows[0].Length;
        BmpWriter.Write24(ms, w, h, i => rows[i / w][i % w]);
        return ms.ToArray();
    }

    // an 8-bit bitmap with a 256-entry grey palette
    private static byte[] Bmp8(byte[][] rows)
    {
        int h = rows.Length, w = rows[0].Length, stride = (w + 3) & ~3;
        using var ms = new MemoryStream();
        using var b = new BinaryWriter(ms);
        int offset = 54 + 1024;
        b.Write((byte)'B'); b.Write((byte)'M'); b.Write(offset + stride * h); b.Write(0); b.Write(offset);
        b.Write(40); b.Write(w); b.Write(h); b.Write((short)1); b.Write((short)8); b.Write(0); b.Write(stride * h);
        b.Write(2835); b.Write(2835); b.Write(256); b.Write(0);
        for (int i = 0; i < 256; i++) { b.Write((byte)i); b.Write((byte)i); b.Write((byte)i); b.Write((byte)0); }
        for (int y = h - 1; y >= 0; y--)
        {
            b.Write(rows[y]);
            for (int p = w; p < stride; p++) b.Write((byte)0);
        }
        return ms.ToArray();
    }

    private string Game()
    {
        var game = Path.Combine(_root, "game");
        foreach (var d in new[] { "map/strategicregions", "history/states", "common/country_tags", "common/terrain" })
            Directory.CreateDirectory(Path.Combine(game, d));

        File.WriteAllBytes(Path.Combine(game, "map", "provinces.bmp"),
            Bmp24(new[] { new[] { Red, Red, Green, Blue }, new[] { Red, Red, Green, Blue } }));
        File.WriteAllBytes(Path.Combine(game, "map", "terrain.bmp"),
            Bmp8(new[] { new byte[] { 0, 0, 1, 15 }, new byte[] { 0, 0, 1, 15 } }));
        File.WriteAllText(Path.Combine(game, "map", "definition.csv"),
            "0;0;0;0;land;false;unknown;0\n1;255;0;0;land;false;plains;1\n2;0;255;0;land;true;forest;1\n3;0;0;255;sea;true;ocean;0\n");
        File.WriteAllText(Path.Combine(game, "map", "unitstacks.txt"),
            "1;0;0.50;10.00;1.50;0.00;0.00\n2;0;2.50;10.00;1.50;0.00;0.00\n3;0;3.50;10.00;1.50;0.00;0.00\n");
        File.WriteAllText(Path.Combine(game, "map", "strategicregions", "1-Test.txt"),
            "strategic_region = { id = 1 name = \"R1\" provinces = { 1 2 3 } weather = { } }");
        File.WriteAllText(Path.Combine(game, "history", "states", "1-Alpha.txt"),
            "state = { id = 1 name = \"STATE_1\" history = { owner = AAA victory_points = { 2 5 } } provinces = { 1 2 } }");
        File.WriteAllText(Path.Combine(game, "history", "states", "2-Beta.txt"),
            "state = { id = 2 name = \"STATE_2\" history = { owner = AAA } provinces = { } }");
        File.WriteAllText(Path.Combine(game, "common", "country_tags", "00_countries.txt"), "AAA = \"countries/A.txt\"\n");
        File.WriteAllText(Path.Combine(game, "common", "terrain", "00_terrain.txt"),
            "categories = { plains = { color = { 255 129 66 } } forest = { color = { 89 199 85 } } ocean = { color = { 40 83 176 } is_water = yes } }\n" +
            "terrain = { t0 = { type = plains color = { 0 } } t1 = { type = forest color = { 1 } } t15 = { type = ocean color = { 15 } } }");
        return game;
    }

    private (ModProject Project, MapData Map) Setup()
    {
        var project = ModProject.CreateNew("Test Mod", "test_mod", "1.19.*", Path.Combine(_root, "mod"));
        project.GameInstallFolder = Game();
        var map = MapData.Load(MapData.SourceFolders(project), new List<string>());
        return (project, map);
    }

    private static void Run(ModProject project, MapData map, Editing.IEditCommand? command)
    {
        Assert.NotNull(command);
        project.History.Execute(command!);
        map.ApplyEdits(project.MapEdits);
    }

    private static ushort[] Row(MapData map, int y) => map.Provinces.Ids.Skip(y * 4).Take(4).ToArray();

    [Fact]
    public void LoadReadsTerrainAndRegions()
    {
        var (_, map) = Setup();

        Assert.Equal(new byte[] { 0, 0, 1, 15 }, map.Terrain!.Indexes.Take(4).ToArray());
        Assert.Equal(3, map.TerrainTypes.Textures.Count);
        Assert.True(map.TerrainTypes.Find("ocean")!.IsWater);
        Assert.Equal(1, map.RegionOfProvince(3)!.Id);
    }

    [Fact]
    public void BrushStrokeIsOneUndoableStep()
    {
        var (project, map) = Setup();
        var stroke = new PixelStroke(map, project.MapEdits, terrain: false);
        stroke.Brush(1, 0, 0, 2);

        Run(project, map, stroke.Finish("Brush"));
        Assert.Equal(new ushort[] { 1, 2, 2, 3 }, Row(map, 0));
        Assert.Single(project.MapEdits.ProvinceTiles);

        project.History.Undo();
        map.ApplyEdits(project.MapEdits);
        Assert.Equal(new ushort[] { 1, 1, 2, 3 }, Row(map, 0));
        Assert.Empty(project.MapEdits.ProvinceTiles);
    }

    [Fact]
    public void PaintingBackToTheGameStoresNoTile()
    {
        var (project, map) = Setup();
        var a = new PixelStroke(map, project.MapEdits, false);
        a.Brush(1, 0, 0, 2);
        Run(project, map, a.Finish("Brush"));

        var b = new PixelStroke(map, project.MapEdits, false);
        b.Brush(1, 0, 0, 1);
        Run(project, map, b.Finish("Brush back"));

        Assert.Empty(project.MapEdits.ProvinceTiles);
    }

    [Fact]
    public void FillReplacesTheConnectedArea()
    {
        var (project, map) = Setup();
        var stroke = new PixelStroke(map, project.MapEdits, false);

        Assert.Equal(4, stroke.Fill(0, 0, 2));
        Run(project, map, stroke.Finish("Fill"));

        Assert.Equal(new ushort[] { 2, 2, 2, 3 }, Row(map, 1));
    }

    [Fact]
    public void MergeFreesTheIdForTheNextNewProvince()
    {
        var (project, map) = Setup();
        var stroke = new PixelStroke(map, project.MapEdits, false);
        stroke.Replace(2, 1);
        Run(project, map, stroke.Finish("Merge"));

        Assert.Equal(0, map.Provinces.PixelCounts[2]);
        Assert.Equal(2, MapOperations.NextProvinceId(map));
    }

    [Fact]
    public void NewProvinceGetsTheNextIdAStateAndARegion()
    {
        var (project, map) = Setup();

        var (id, command) = MapOperations.NewProvince(project, map, ProvinceKind.Land, "plains", 1, 2, 1, new Random(1));
        Run(project, map, command);

        Assert.Equal(4, id);
        Assert.Equal("plains", map.DefinitionById[4]!.Terrain);
        Assert.Equal(2, map.StateOfProvince(4)!.Id);
        Assert.Equal(1, map.RegionOfProvince(4)!.Id);
        Assert.NotEqual(map.DefinitionById[1]!.ColorKey, map.DefinitionById[4]!.ColorKey);

        project.History.Undo();
        map.ApplyEdits(project.MapEdits);
        Assert.Empty(project.MapEdits.Definitions);
        Assert.Null(map.StateOfProvince(4));
    }

    [Fact]
    public void TerrainTypeChangeIsStoredOnlyWhileDifferent()
    {
        var (project, map) = Setup();
        var row = map.DefinitionById[1]!;

        Run(project, map, MapOperations.SetDefinition(map, project.MapEdits, row with { Terrain = "forest" }, "Terrain"));
        Assert.Equal("forest", map.DefinitionById[1]!.Terrain);

        Run(project, map, MapOperations.SetDefinition(map, project.MapEdits, row, "Terrain back"));
        Assert.Empty(project.MapEdits.Definitions);
    }

    [Fact]
    public void ProjectFileKeepsMapEdits()
    {
        var (project, map) = Setup();
        var stroke = new PixelStroke(map, project.MapEdits, false);
        stroke.Brush(1, 1, 0, 2);
        Run(project, map, stroke.Finish("Brush"));
        var terrain = new PixelStroke(map, project.MapEdits, true);
        terrain.Brush(0, 0, 0, 1);
        Run(project, map, terrain.Finish("Terrain"));
        Run(project, map, MapOperations.NewProvince(project, map, ProvinceKind.Land, "forest", 1, 2, 1, new Random(2)).Command);

        var loaded = ProjectFile.Deserialize(ProjectFile.Serialize(project));

        Assert.Equal(project.MapEdits.ProvinceTiles[0], loaded.MapEdits.ProvinceTiles[0]);
        Assert.Equal(project.MapEdits.TerrainTiles[0], loaded.MapEdits.TerrainTiles[0]);
        Assert.Equal(project.MapEdits.Definitions[4], loaded.MapEdits.Definitions[4]);
        Assert.Equal(2, loaded.MapEdits.ProvinceState[4]);
    }

    private string ModFile(string relative) =>
        Path.Combine(_root, "mod", "test_mod", relative.Replace('/', Path.DirectorySeparatorChar));

    [Fact]
    public void ExportWritesTheMapFilesForANewProvince()
    {
        var (project, map) = Setup();
        var (id, command) = MapOperations.NewProvince(project, map, ProvinceKind.Land, "forest", 1, 2, 1, new Random(3));
        Run(project, map, command);
        var stroke = new PixelStroke(map, project.MapEdits, false);
        stroke.Brush(0, 1, 0, id);   // bottom-left pixel becomes province 4
        Run(project, map, stroke.Finish("Paint"));

        var result = ModExporter.Export(project);

        // provinces.bmp reads back with the new province where it was painted
        var defs = ProvinceDefinitions.Parse(File.ReadAllText(ModFile("map/definition.csv")), new List<string>());
        Assert.Equal(new[] { 1, 2, 3, 4 }, defs.Select(d => d.Id));
        var exported = ProvinceMap.Build(BmpImage.Read(ModFile("map/provinces.bmp")), defs, new List<string>());
        Assert.Equal(new ushort[] { 1, 1, 2, 3, 4, 1, 2, 3 }, exported.Ids);

        // the province joined state 2 and kept region 1
        Assert.Contains(4, StateFiles.Parse("2.txt", File.ReadAllText(ModFile("history/states/2-Beta.txt")), new())!.Provinces);
        Assert.Contains("4", File.ReadAllText(ModFile("map/strategicregions/1-Test.txt")));

        // a unit position was made for it, inside it (z counts from the bottom)
        var stack = File.ReadAllLines(ModFile("map/unitstacks.txt")).First(l => l.StartsWith("4;0;"));
        Assert.Equal("4;0;0.00;10.00;0.00;0.00;0.00", stack);
        Assert.Contains(result.Warnings, w => w.Contains("Generated unit positions for 1"));
    }

    [Fact]
    public void ExportWarnsAboutAFreedIdAndStateLeftovers()
    {
        var (project, map) = Setup();
        var stroke = new PixelStroke(map, project.MapEdits, false);
        stroke.Replace(2, 1);
        Run(project, map, stroke.Finish("Merge"));
        var move = MapOperations.OverrideCommands(map, project.MapEdits, 2, 2, null).Single();
        Run(project, map, move);

        var result = ModExporter.Export(project);

        Assert.Contains(result.Warnings, w => w.Contains("Provinces 2 have no pixels"));
        Assert.Contains(result.Warnings, w => w.Contains("province 2") && w.Contains("is not part of it"));
    }

    [Fact]
    public void ExportWritesPaintedTerrainWithTheOriginalPalette()
    {
        var (project, map) = Setup();
        var stroke = new PixelStroke(map, project.MapEdits, true);
        stroke.Brush(0, 0, 0, 1);
        Run(project, map, stroke.Finish("Terrain"));

        ModExporter.Export(project);

        var image = IndexedImage.Read(ModFile("map/terrain.bmp"));
        Assert.Equal(new byte[] { 1, 0, 1, 15 }, image.Indexes.Take(4).ToArray());
        Assert.Equal(IndexedImage.Read(Path.Combine(_root, "game", "map", "terrain.bmp")).Palette, image.Palette);
        Assert.False(File.Exists(ModFile("map/provinces.bmp")));
    }

    [Fact]
    public void UndoingAllMapEditsRetiresTheMapFiles()
    {
        var (project, map) = Setup();
        var stroke = new PixelStroke(map, project.MapEdits, true);
        stroke.Brush(0, 0, 0, 1);
        Run(project, map, stroke.Finish("Terrain"));
        ModExporter.Export(project);

        project.History.Undo();
        var result = ModExporter.Export(project);

        Assert.False(File.Exists(ModFile("map/terrain.bmp")));
        Assert.True(File.Exists(ExportBackup.PathFor(ModFile(""), ModFile("map/terrain.bmp"))));
        Assert.Contains(result.Warnings, w => w.Contains("Retired map/terrain.bmp"));
    }
    // ---- new states ----

    [Fact]
    public void NewStateTakesTheProvinceAndUndoes()
    {
        var (project, map) = Setup();
        var (id, command) = StateOperations.CreateState(project, map, 2, "AAA", "Gamma");
        Run(project, map, command);

        Assert.Equal(3, id);
        var state = map.StateOfProvince(2)!;
        Assert.Equal(3, state.Id);
        Assert.True(state.IsNew);
        Assert.Equal("Gamma", state.Name);
        Assert.Equal(new[] { 1 }, map.ProvincesOf(map.States.First(s => s.Id == 1)));
        Assert.Equal("AAA", StateEditing.Effective(project, state)!.Owner);

        project.History.Undo();
        map.ApplyEdits(project.MapEdits);
        Assert.Equal(1, map.StateOfProvince(2)!.Id);
        Assert.Empty(project.MapEdits.NewStates);
        Assert.DoesNotContain(map.States, s => s.IsNew);
    }

    [Fact]
    public void DeletingANewStateRenumbersTheOnesAfterIt()
    {
        var (project, map) = Setup();
        Run(project, map, StateOperations.CreateState(project, map, 2, "AAA", "Gamma").Command);
        Run(project, map, StateOperations.CreateState(project, map, 1, "AAA", "Delta").Command);
        var delta = map.StateOfProvince(1)!;
        Run(project, map, StateEditing.Change(project, delta, o => o.WithOwner("BBB"), "Give"));

        Run(project, map, StateOperations.Delete(project, 3));

        var renumbered = Assert.Single(project.MapEdits.NewStates);
        Assert.Equal(3, renumbered.Key);
        Assert.Equal(new NewState(3, "Delta", "rural", 1000, "AAA"), renumbered.Value);
        Assert.Equal(3, project.MapEdits.ProvinceState[1]);
        Assert.False(project.MapEdits.ProvinceState.ContainsKey(2));   // back in state 1
        Assert.Equal(1, map.StateOfProvince(2)!.Id);
        Assert.Equal("BBB", project.StateEdits[3].Owner);
        Assert.False(project.StateEdits.ContainsKey(4));

        project.History.Undo();
        map.ApplyEdits(project.MapEdits);
        Assert.Equal(2, project.MapEdits.NewStates.Count);
        Assert.Equal(4, map.StateOfProvince(1)!.Id);
        Assert.Equal("BBB", project.StateEdits[4].Owner);
    }

    [Fact]
    public void ProjectFileKeepsNewStates()
    {
        var (project, map) = Setup();
        Run(project, map, StateOperations.CreateState(project, map, 2, "AAA", "Gamma").Command);
        Run(project, map, StateOperations.Update(project, project.MapEdits.NewStates[3] with { Category = "city", Manpower = 5000 }, "Edit"));

        var loaded = ProjectFile.Deserialize(ProjectFile.Serialize(project));

        Assert.Equal(new NewState(3, "Gamma", "city", 5000, "AAA"), loaded.MapEdits.NewStates[3]);
        Assert.Equal(3, loaded.MapEdits.ProvinceState[2]);
    }

    [Fact]
    public void ExportWritesTheNewStateAndItsNameThenRetiresThem()
    {
        var (project, map) = Setup();
        Run(project, map, StateOperations.CreateState(project, map, 2, "AAA", "Gamma").Command);

        var result = ModExporter.Export(project);

        var state = StateFiles.Parse("3-Gamma.txt", File.ReadAllText(ModFile("history/states/3-Gamma.txt")), new())!;
        Assert.Equal(3, state.Id);
        Assert.Equal("STATE_3", state.NameKey);
        Assert.Equal("AAA", state.Owner);
        Assert.Equal(new[] { "AAA" }, state.Cores);
        Assert.Equal(new[] { 2 }, state.Provinces);
        Assert.Equal(new[] { 1 }, StateFiles.Parse("1.txt", File.ReadAllText(ModFile("history/states/1-Alpha.txt")), new())!.Provinces);
        Assert.Contains(result.Warnings, w => w.Contains("province 2") && w.Contains("is not part of it"));

        var names = File.ReadAllBytes(ModFile("localisation/english/test_mod_states_l_english.yml"));
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, names.Take(3));
        Assert.Contains(" STATE_3:0 \"Gamma\"", System.Text.Encoding.UTF8.GetString(names));

        // deleting the state takes its files away again
        Run(project, map, StateOperations.Delete(project, 3));
        ModExporter.Export(project);
        Assert.False(File.Exists(ModFile("history/states/3-Gamma.txt")));
        Assert.False(File.Exists(ModFile("localisation/english/test_mod_states_l_english.yml")));
    }

    [Fact]
    public void HealthWarnsAboutANewStateWithoutProvinces()
    {
        var (project, map) = Setup();
        Run(project, map, StateOperations.CreateState(project, map, 2, "AAA", "Gamma").Command);
        Assert.DoesNotContain(ProjectHealth.Evaluate(project).Issues, i => i.Message.Contains("Gamma"));

        Run(project, map, MapOperations.OverrideCommands(map, project.MapEdits, 2, 1, null).Single());

        var issue = Assert.Single(ProjectHealth.Evaluate(project).Issues, i => i.Message.Contains("Gamma"));
        Assert.Equal(3, issue.Target.StateId);
    }
    [Fact]
    public void DrawnBorderTakesLandProvincesMostlyInside()
    {
        var (project, map) = Setup();
        (double, double)[] Box(double x0, double x1) => new[] { (x0, 0.0), (x1, 0.0), (x1, 2.0), (x0, 2.0) };

        Assert.Equal(new[] { 1 }, StateOperations.LandProvincesInside(map, Box(0, 2)));
        Assert.Equal(new[] { 1, 2 }, StateOperations.LandProvincesInside(map, Box(0, 4)));   // 3 is sea
        Assert.Empty(StateOperations.LandProvincesInside(map, Box(0, 1)));                   // only half of 1

        var (id, command) = StateOperations.CreateState(project, map, new[] { 1, 2 }, "AAA");
        Run(project, map, command);
        Assert.Equal(new[] { 1, 2 }, map.ProvincesOf(map.States.First(s => s.Id == id)));
        Assert.Empty(map.ProvincesOf(map.States.First(s => s.Id == 1)));
    }
    [Fact]
    public void DrawnProvinceCutsThePixelsInsideAndUndoes()
    {
        var (project, map) = Setup();
        var outline = new[] { (0.0, 0.0), (1.0, 0.0), (1.0, 2.0), (0.0, 2.0) };

        var drawn = MapOperations.DrawProvince(project, map, outline, ProvinceKind.Land, new Random(4))!.Value;
        Run(project, map, drawn.Command);

        Assert.Equal(4, drawn.Id);
        Assert.Equal(new ushort[] { 4, 1, 2, 3 }, Row(map, 0));
        Assert.Equal(new ushort[] { 4, 1, 2, 3 }, Row(map, 1));
        Assert.Empty(drawn.Covered);
        var d = map.DefinitionById[4]!;
        Assert.Equal(("plains", 1, ProvinceKind.Land), (d.Terrain, d.Continent, d.Kind));   // taken from province 1
        Assert.Null(map.StateOfProvince(4));            // drawn provinces join no state
        Assert.Equal(1, map.RegionOfProvince(4)!.Id);

        project.History.Undo();
        map.ApplyEdits(project.MapEdits);
        Assert.Equal(new ushort[] { 1, 1, 2, 3 }, Row(map, 0));
        Assert.Empty(project.MapEdits.Definitions);
    }

    [Fact]
    public void DrawnProvinceReportsProvincesItCoversCompletely()
    {
        var (project, map) = Setup();
        var outline = new[] { (2.0, 0.0), (3.0, 0.0), (3.0, 2.0), (2.0, 2.0) };

        var drawn = MapOperations.DrawProvince(project, map, outline, ProvinceKind.Land, new Random(5))!.Value;
        Run(project, map, drawn.Command);

        Assert.Equal(new[] { 2 }, drawn.Covered);
        Assert.Equal("forest", map.DefinitionById[drawn.Id]!.Terrain);
        Assert.Null(MapOperations.DrawProvince(project, map, new[] { (0.2, 0.2), (0.4, 0.2), (0.3, 0.4) }, ProvinceKind.Land, new Random(6)));
    }
    // ---- building positions ----

    [Fact]
    public void ExportGivesANewProvinceItsBuildingPositions()
    {
        var (project, map) = Setup();
        var (id, command) = MapOperations.NewProvince(project, map, ProvinceKind.Land, "forest", 1, 2, 1, new Random(3));
        Run(project, map, command);
        var stroke = new PixelStroke(map, project.MapEdits, false);
        stroke.Brush(0, 1, 0, id);
        Run(project, map, stroke.Finish("Paint"));

        ModExporter.Export(project);

        var lines = File.ReadAllLines(ModFile("map/buildings.txt"));
        Assert.Equal(
            new[] { "2;bunker;0.00;10.00;0.00;0.00;0", "2;special_project_facility_spawn;0.00;10.00;0.00;0.00;0", "2;supply_node;0.00;10.00;0.00;0.00;0" },
            lines.Where(l => l.Contains(";0.00;10.00;0.00;")).OrderBy(l => l));
    }

    [Fact]
    public void ExportMovesBuildingPositionsWithANewState()
    {
        var (project, map) = Setup();
        File.WriteAllText(Path.Combine(_root, "game", "map", "buildings.txt"),
            "1;arms_factory;0.00;11.00;1.00;0.50;0\n" +      // province 1
            "1;bunker;2.00;10.20;1.00;0.00;0\n" +            // province 2
            "1;naval_base_spawn;2.00;9.50;0.00;1.00;3\n");   // province 2, by the sea
        Run(project, map, StateOperations.CreateState(project, map, 2, "AAA", "Gamma").Command);

        ModExporter.Export(project);

        var lines = File.ReadAllLines(ModFile("map/buildings.txt"));
        Assert.Contains("1;arms_factory;0.00;11.00;1.00;0.50;0", lines);           // unchanged line kept as it was
        Assert.Contains("3;bunker;2.00;10.20;1.00;0.00;0", lines);                 // follows its province
        Assert.Contains("3;naval_base_spawn;2.00;9.50;0.00;1.00;3", lines);
        Assert.Single(lines, l => l.StartsWith("3;arms_factory;2.00;"));           // the new state gets its own
    }
    // ---- heightmap and rivers ----

    private void CoastFiles(byte[] riverRow0)
    {
        var map = Path.Combine(_root, "game", "map");
        File.WriteAllBytes(Path.Combine(map, "heightmap.bmp"), Bmp8(new[] { new byte[] { 100, 100, 100, 88 }, new byte[] { 100, 100, 100, 88 } }));
        File.WriteAllBytes(Path.Combine(map, "rivers.bmp"), Bmp8(new[] { riverRow0, new byte[] { 255, 255, 255, 254 } }));
    }

    [Fact]
    public void NewWaterLowersTheGroundAndRemovesRivers()
    {
        var (project, map) = Setup();
        CoastFiles(new byte[] { 255, 3, 255, 254 });
        var outline = new[] { (0.0, 0.0), (2.0, 0.0), (2.0, 2.0), (0.0, 2.0) };
        Run(project, map, MapOperations.DrawProvince(project, map, outline, ProvinceKind.Sea, new Random(7))!.Value.Command);

        var result = ModExporter.Export(project);

        Assert.Equal(new byte[] { 90, 90, 100, 88 }, IndexedImage.Read(ModFile("map/heightmap.bmp")).Indexes.Take(4));
        Assert.Equal(new byte[] { 254, 254, 255, 254 }, IndexedImage.Read(ModFile("map/rivers.bmp")).Indexes.Take(4));
        Assert.Contains(result.Warnings, w => w.Contains("1 river pixels under new water were removed"));
    }

    [Fact]
    public void NewLandRaisesTheGroundAndWarnsAboutRiversRunningIntoIt()
    {
        var (project, map) = Setup();
        CoastFiles(new byte[] { 255, 255, 3, 254 });
        var outline = new[] { (3.0, 0.0), (4.0, 0.0), (4.0, 2.0), (3.0, 2.0) };
        Run(project, map, MapOperations.DrawProvince(project, map, outline, ProvinceKind.Land, new Random(8))!.Value.Command);

        var result = ModExporter.Export(project);

        Assert.Equal(new byte[] { 100, 100, 100, 97, 100, 100, 100, 97 }, IndexedImage.Read(ModFile("map/heightmap.bmp")).Indexes);
        Assert.Equal(new byte[] { 255, 255, 3, 255 }, IndexedImage.Read(ModFile("map/rivers.bmp")).Indexes.Take(4));
        Assert.Contains(result.Warnings, w => w.Contains("Rivers run into new land at 1 pixels"));
    }

    [Fact]
    public void LandOnlyEditsLeaveHeightmapAndRiversAlone()
    {
        var (project, map) = Setup();
        CoastFiles(new byte[] { 255, 3, 255, 254 });
        var stroke = new PixelStroke(map, project.MapEdits, false);
        stroke.Brush(1, 0, 0, 2);
        Run(project, map, stroke.Finish("Brush"));

        ModExporter.Export(project);

        Assert.False(File.Exists(ModFile("map/heightmap.bmp")));
        Assert.False(File.Exists(ModFile("map/rivers.bmp")));
    }
    // ---- X-crossings ----

    // rows become 1 1 2 3 / 1 3 4 3: provinces 1, 2, 3 and 4 meet at the block from (1, 0)
    private (ModProject Project, MapData Map) WithCrossing()
    {
        var (project, map) = Setup();
        var (id, command) = MapOperations.NewProvince(project, map, ProvinceKind.Land, "plains", 1, 1, 1, new Random(9));
        Run(project, map, command);
        var stroke = new PixelStroke(map, project.MapEdits, false);
        stroke.Brush(1, 1, 0, 3);
        stroke.Brush(2, 1, 0, id);
        Run(project, map, stroke.Finish("Paint"));
        return (project, map);
    }

    [Fact]
    public void FindsFourProvincesMeetingAtAPoint()
    {
        var (project, map) = WithCrossing();

        Assert.Equal(new[] { (1, 0) }, XCrossings.InEdits(map, project.MapEdits));
        Assert.Contains(ModExporter.Export(project).Warnings, w => w.Contains("1 X-crossings") && w.Contains("(1, 0)"));
    }

    [Fact]
    public void FixMovesOnePixelAndUndoes()
    {
        var (project, map) = WithCrossing();

        Run(project, map, XCrossings.Fix(map, project.MapEdits));

        Assert.Empty(XCrossings.InEdits(map, project.MapEdits));
        Assert.Equal(new ushort[] { 1, 3, 2, 3 }, Row(map, 1));
        Assert.Null(XCrossings.Fix(map, project.MapEdits));

        project.History.Undo();
        map.ApplyEdits(project.MapEdits);
        Assert.Single(XCrossings.InEdits(map, project.MapEdits));
    }
    [Fact]
    public void CurrentProvincesFollowProvinceMovesWithoutAMap()
    {
        var (project, map) = Setup();
        var alpha = map.States.First(s => s.Id == 1);
        Run(project, map, StateOperations.CreateState(project, map, 2, "AAA", "Gamma").Command);
        var gamma = map.States.First(s => s.Id == 3);

        Assert.Equal(new[] { 1 }, StateCatalog.CurrentProvinces(project, alpha));
        Assert.Equal(new[] { 2 }, StateCatalog.CurrentProvinces(project, gamma));

        project.History.Undo();
        Assert.Equal(new[] { 1, 2 }, StateCatalog.CurrentProvinces(project, alpha));
    }
}
