using HOI4Builder.Core.Map;
using Xunit;

namespace HOI4Builder.Core.Tests;

public sealed class MapDataTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "hoi4builder-map-tests-" + Guid.NewGuid().ToString("N"));

    public MapDataTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    // A 24-bit BMP from rows of 0xRRGGBB values, top row first.
    private static byte[] Bmp(int[][] rows, bool bottomUp = true)
    {
        int height = rows.Length, width = rows[0].Length;
        int stride = (width * 3 + 3) & ~3;
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write((byte)'B'); w.Write((byte)'M');
        w.Write(54 + stride * height); w.Write(0); w.Write(54);
        w.Write(40); w.Write(width); w.Write(bottomUp ? height : -height);
        w.Write((short)1); w.Write((short)24); w.Write(0); w.Write(stride * height);
        w.Write(2835); w.Write(2835); w.Write(0); w.Write(0);

        for (int i = 0; i < height; i++)
        {
            var row = rows[bottomUp ? height - 1 - i : i];
            foreach (var c in row)
            {
                w.Write((byte)(c & 0xFF)); w.Write((byte)((c >> 8) & 0xFF)); w.Write((byte)((c >> 16) & 0xFF));
            }
            for (int p = width * 3; p < stride; p++)
                w.Write((byte)0);
        }
        return ms.ToArray();
    }

    private const int Red = 0xFF0000, Green = 0x00FF00, Blue = 0x0000FF, Grey = 0x808080;

    private const string Definitions =
        "0;0;0;0;land;false;unknown;0\n" +
        "1;255;0;0;land;false;plains;1\n" +
        "2;0;255;0;land;true;forest;1\n" +
        "3;0;0;255;sea;true;ocean;0\n";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BmpReadsRowsTopDownWhicheverWayTheyAreStored(bool bottomUp)
    {
        // width 3 needs row padding (9 bytes -> 12)
        var bytes = Bmp(new[] { new[] { Red, Green, Blue }, new[] { Blue, Blue, Red } }, bottomUp);

        var image = BmpImage.Read(new MemoryStream(bytes));

        Assert.Equal(3, image.Width);
        Assert.Equal(2, image.Height);
        Assert.Equal(new[] { Red, Green, Blue, Blue, Blue, Red }, image.Pixels);
    }

    [Fact]
    public void DefinitionsParseKindTerrainAndSkipProvinceZero()
    {
        var warnings = new List<string>();
        var defs = ProvinceDefinitions.Parse(Definitions + "bad;line\n", warnings);

        Assert.Equal(new[] { 1, 2, 3 }, defs.Select(d => d.Id));
        Assert.Equal(ProvinceKind.Sea, defs[2].Kind);
        Assert.True(defs[1].Coastal);
        Assert.Equal("forest", defs[1].Terrain);
        Assert.Single(warnings);
    }

    [Fact]
    public void ProvinceMapTurnsColoursIntoIdsAndCountsUnknownPixels()
    {
        var warnings = new List<string>();
        var image = BmpImage.Read(new MemoryStream(Bmp(new[] { new[] { Red, Green, Grey }, new[] { Blue, Blue, Red } })));

        var map = ProvinceMap.Build(image, ProvinceDefinitions.Parse(Definitions, warnings), warnings);

        Assert.Equal(new ushort[] { 1, 2, 0, 3, 3, 1 }, map.Ids);
        Assert.Equal(3, map.MaxId);
        Assert.Equal(2, map.IdAt(1, 0));
        Assert.Equal(0, map.IdAt(-1, 0));
        Assert.Contains(warnings, w => w.StartsWith("1 pixels"));
    }

    [Fact]
    public void StateFileReadsStartOwnershipButNotDatedBlocks()
    {
        const string text = """
            state = {
                id = 7
                name = "STATE_7"
                manpower = 12345
                state_category = town
                history = {
                    owner = AAA
                    controller = BBB
                    add_core_of = AAA
                    add_core_of = CCC
                    add_claim_by = BBB
                    1939.1.1 = {
                        owner = DDD
                        add_core_of = DDD
                    }
                }
                provinces = { 1 2 }
            }
            """;
        var warnings = new List<string>();

        var state = StateFiles.Parse("7-Test.txt", text, warnings)!;

        Assert.Empty(warnings);
        Assert.Equal(7, state.Id);
        Assert.Equal("STATE_7", state.NameKey);
        Assert.Equal(12345, state.Manpower);
        Assert.Equal("town", state.Category);
        Assert.Equal("AAA", state.Owner);
        Assert.Equal("BBB", state.Controller);
        Assert.Equal(new[] { "AAA", "CCC" }, state.Cores);
        Assert.Equal(new[] { "BBB" }, state.Claims);
        Assert.Equal(new[] { 1, 2 }, state.Provinces);
    }

    [Fact]
    public void BrokenStateFileIsReportedNotThrown()
    {
        var warnings = new List<string>();
        Assert.Null(StateFiles.Parse("1-Broken.txt", "state = { id = 1 ", warnings));
        Assert.Single(warnings);
    }

    private string WriteGame(string folder, string stateOwner = "AAA")
    {
        var dir = Path.Combine(_root, folder);
        Directory.CreateDirectory(Path.Combine(dir, "map"));
        Directory.CreateDirectory(Path.Combine(dir, "history", "states"));
        Directory.CreateDirectory(Path.Combine(dir, "common", "country_tags"));
        Directory.CreateDirectory(Path.Combine(dir, "common", "countries"));
        Directory.CreateDirectory(Path.Combine(dir, "localisation", "english"));

        File.WriteAllBytes(Path.Combine(dir, "map", "provinces.bmp"),
            Bmp(new[] { new[] { Red, Green, Blue }, new[] { Red, Green, Blue } }));
        File.WriteAllText(Path.Combine(dir, "map", "definition.csv"), Definitions);
        File.WriteAllText(Path.Combine(dir, "history", "states", "1-Alpha.txt"),
            $"state = {{ id = 1 name = \"STATE_1\" history = {{ owner = {stateOwner} add_core_of = {stateOwner} }} provinces = {{ 1 2 }} }}");
        File.WriteAllText(Path.Combine(dir, "common", "country_tags", "00_countries.txt"), "AAA = \"countries/Alpha.txt\"\n");
        File.WriteAllText(Path.Combine(dir, "common", "countries", "Alpha.txt"), "color = { 10 20 30 }\n");
        File.WriteAllText(Path.Combine(dir, "localisation", "english", "state_names_l_english.yml"),
            "﻿l_english:\n STATE_1:0 \"Alphaland\"\n");
        return dir;
    }

    [Fact]
    public void LoadPutsEverythingTogether()
    {
        var warnings = new List<string>();
        var map = MapData.Load(new[] { WriteGame("game") }, warnings);

        Assert.Empty(warnings);
        var state = Assert.Single(map.States);
        Assert.Equal("Alphaland", state.Name);
        Assert.Same(state, map.StateOfProvince(2));
        Assert.Null(map.StateOfProvince(3));
        Assert.Equal(new Core.Projects.Rgb(10, 20, 30), map.CountryColors["AAA"]);
    }

    [Fact]
    public void LaterFoldersOverrideStateFilesByName()
    {
        var game = WriteGame("game");
        var mod = Path.Combine(_root, "mod");
        Directory.CreateDirectory(Path.Combine(mod, "history", "states"));
        File.WriteAllText(Path.Combine(mod, "history", "states", "1-Alpha.txt"),
            "state = { id = 1 name = \"STATE_1\" history = { owner = ZZZ } provinces = { 1 2 } }");

        var map = MapData.Load(new[] { game, mod }, new List<string>());

        Assert.Equal("ZZZ", Assert.Single(map.States).Owner);
    }

    [Fact]
    public void LoadWithoutAMapExplainsWhatIsMissing()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => MapData.Load(new[] { _root }, new List<string>()));
        Assert.Contains("install folder", ex.Message);
    }

    [Fact]
    public void RendererDrawsFillsBordersAndHighlight()
    {
        var warnings = new List<string>();
        var image = BmpImage.Read(new MemoryStream(Bmp(new[] { new[] { Red, Red, Green }, new[] { Red, Red, Green } })));
        var map = ProvinceMap.Build(image, ProvinceDefinitions.Parse(Definitions, warnings), warnings);

        int fill1 = MapRenderer.Argb(100, 100, 100), fill2 = MapRenderer.Argb(200, 0, 0);
        var colors = new[] { 0, fill1, fill2, 0 };
        var pixels = new int[6];

        // provinces 1 and 2 in different major groups: the edge pixel of 1 becomes a border
        MapRenderer.Render(map, new MapStyle(colors) { MajorGroup = new[] { 0, 1, 2, 3 } }, pixels);
        Assert.Equal(fill1, pixels[0]);
        Assert.Equal(unchecked((int)0xFF101010), pixels[1]);
        Assert.Equal(fill2, pixels[2]);

        // highlighting province 1 lightens it and outlines the edge
        MapRenderer.Render(map, new MapStyle(colors) { Highlight = new[] { false, true, false, false } }, pixels);
        Assert.Equal(MapRenderer.Mix(fill1, unchecked((int)0xFFFFFFFF), 0.35), pixels[0]);
        Assert.Equal(unchecked((int)0xFFFFD36B), pixels[1]);
    }
}
