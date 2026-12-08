namespace HOI4Builder.Core.Tests;

// Pieces of a fake HOI4 install for export tests.
internal static class TestGame
{
    // common/names with ENG and CHI, the default sources for western European and Asian countries
    public static void WriteNames(string installFolder)
    {
        var dir = Path.Combine(installFolder, "common", "names");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "00_names.txt"),
            "ENG = {\n\tmale = { names = { Arthur George } }\n\tfemale = { names = { Mary } }\n" +
            "\tsurnames = { Smith Brown }\n\tcallsigns = { \"The King\" Eagle }\n\tprefix = o_operation\n}\n" +
            "CHI = {\n\tmale = { names = { Wei } }\n\tsurnames = { Li }\n}\n");
    }
}
