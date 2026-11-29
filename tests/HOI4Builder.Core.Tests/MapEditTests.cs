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
        Assert.Contains(result.Warnings, w => w.Contains("province 2") && w.Contains("no longer part of it"));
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
        Assert.True(File.Exists(ModFile("map/terrain.bmp.bak")));
        Assert.Contains(result.Warnings, w => w.Contains("Retired map/terrain.bmp"));
    }
}
