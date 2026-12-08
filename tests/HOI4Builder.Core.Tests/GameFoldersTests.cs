using HOI4Builder.Core.Projects;
using Xunit;

namespace HOI4Builder.Core.Tests;

public sealed class GameFoldersTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "hoi4builder-folder-tests-" + Guid.NewGuid().ToString("N"));

    public GameFoldersTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private string Dir(params string[] parts)
    {
        var path = Path.Combine(new[] { _root }.Concat(parts).ToArray());
        Directory.CreateDirectory(path);
        return path;
    }

    private string FakeInstall(string library)
    {
        var install = Dir(library, "steamapps", "common", "Hearts of Iron IV");
        Dir(library, "steamapps", "common", "Hearts of Iron IV", "common", "country_tags");
        Dir(library, "steamapps", "common", "Hearts of Iron IV", "history");
        return install;
    }

    [Fact]
    public void FindsTheGameInTheMainSteamLibrary()
    {
        var steam = Dir("steam");
        var install = FakeInstall("steam");

        Assert.Equal(install, GameFolders.DetectInstall(new[] { steam }, Array.Empty<string>()));
    }

    [Fact]
    public void FindsTheGameInAnExtraLibraryFromLibraryFoldersVdf()
    {
        var steam = Dir("steam", "steamapps");
        var other = Path.Combine(_root, "games");
        var install = FakeInstall("games");
        File.WriteAllText(Path.Combine(steam, "libraryfolders.vdf"),
            "\"libraryfolders\"\n{\n\t\"0\"\n\t{\n\t\t\"path\"\t\t\"" + Path.Combine(_root, "steam") + "\"\n\t}\n" +
            "\t\"1\"\n\t{\n\t\t\"path\"\t\t\"" + other + "\"\n\t}\n}\n");

        Assert.Equal(install, GameFolders.DetectInstall(new[] { Path.Combine(_root, "steam") }, Array.Empty<string>()));
    }

    [Fact]
    public void AFolderWithoutGameFilesIsNotAnInstall()
    {
        var steam = Dir("steam");
        Dir("steam", "steamapps", "common", "Hearts of Iron IV");   // left behind after uninstalling

        Assert.Null(GameFolders.DetectInstall(new[] { steam, Path.Combine(_root, "missing") }, Array.Empty<string>()));
    }

    [Fact]
    public void FallsBackToOtherInstallFolders()
    {
        var gog = Dir("gog", "Hearts of Iron IV");
        Dir("gog", "Hearts of Iron IV", "common", "country_tags");
        Dir("gog", "Hearts of Iron IV", "history");

        Assert.Equal(gog, GameFolders.DetectInstall(Array.Empty<string>(), new[] { gog }));
    }

    [Fact]
    public void ModFolderComesFromTheUserDataFolder()
    {
        var data = Dir("docs", "Paradox Interactive", "Hearts of Iron IV");

        Assert.Equal(Path.Combine(data, "mod"),
            GameFolders.DetectModFolder(null, new[] { Path.Combine(_root, "nope"), data }));
    }

    [Fact]
    public void NoModFolderWhenTheGameWasNeverStarted()
    {
        Assert.Null(GameFolders.DetectModFolder(null, new[] { Path.Combine(_root, "nope") }));
    }

    [Fact]
    public void ModFolderFollowsTheLauncherSettings()
    {
        var install = FakeInstall("steam");
        var data = Dir("elsewhere", "HOI4 data");
        File.WriteAllText(Path.Combine(install, "launcher-settings.json"),
            "{ \"gameDataPath\": \"" + data.Replace("\\", "\\\\") + "\", \"rawVersion\": \"1.20.1.0\" }");

        Assert.Equal(Path.Combine(data, "mod"), GameFolders.DetectModFolder(install, Array.Empty<string>()));
    }

    [Theory]
    [InlineData("1.20.1.0", "1.20.*")]
    [InlineData("1.16", "1.16.*")]
    [InlineData("beta", null)]
    public void GameVersionComesFromTheLauncherSettings(string raw, string? expected)
    {
        var install = FakeInstall("steam");
        File.WriteAllText(Path.Combine(install, "launcher-settings.json"), "{ \"rawVersion\": \"" + raw + "\" }");

        Assert.Equal(expected, GameFolders.DetectGameVersion(install));
    }

    [Fact]
    public void NoGameVersionWithoutLauncherSettings()
    {
        Assert.Null(GameFolders.DetectGameVersion(FakeInstall("steam")));
        Assert.Null(GameFolders.DetectGameVersion(null));
    }

    [Fact]
    public void FillMissingOnlyFillsBlankFolders()
    {
        var project = ModProject.CreateNew("Test", "test_mod", "1.20.*", "/my/exports");

        var filled = GameFolders.FillMissing(project, () => "/games/hoi4", _ => "/data/mod");

        Assert.Equal("/games/hoi4", project.GameInstallFolder);
        Assert.Equal("/my/exports", project.ExportFolder);
        Assert.Single(filled);
        Assert.False(project.History.IsDirty);
    }

    [Fact]
    public void FillMissingFindsTheModFolderFromTheDetectedInstall()
    {
        var project = ModProject.CreateNew("Test", "test_mod", "1.20.*", null);
        string? askedWith = null;

        GameFolders.FillMissing(project, () => "/games/hoi4", install => { askedWith = install; return "/data/mod"; });

        Assert.Equal("/games/hoi4", askedWith);
        Assert.Equal("/data/mod", project.ExportFolder);
    }

    [Fact]
    public void FillMissingLeavesFoldersBlankWhenNothingIsFound()
    {
        var project = ModProject.CreateNew("Test", "test_mod", "1.20.*", null);

        Assert.Empty(GameFolders.FillMissing(project, () => null, _ => null));
        Assert.Null(project.GameInstallFolder);
        Assert.Null(project.ExportFolder);
    }

    [Fact]
    public void ThisComputersInstallIsFoundWhenPresent()
    {
        // only meaningful on a machine with HOI4; elsewhere it just must not throw
        var install = GameFolders.DetectInstall();
        if (install is not null)
            Assert.True(GameFolders.IsInstall(install));
    }
}
