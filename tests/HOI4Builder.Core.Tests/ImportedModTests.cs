using HOI4Builder.Core.Projects;
using HOI4Builder.Core.Script;
using Xunit;

namespace HOI4Builder.Core.Tests;

public sealed class ImportedModTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "hoi4builder-imported-tests-" + Guid.NewGuid().ToString("N"));

    public ImportedModTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Put(string relative, string text)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private string Descriptor => File.ReadAllText(Path.Combine(_root, "out", "theirs", "descriptor.mod"));
    private string Out(string relative) => Path.Combine("out", "theirs", relative);

    private ModProject Import(string paths)
    {
        Put("theirs/descriptor.mod", "name=\"Theirs\"\n" + string.Concat(paths.Split(' ').Select(p => $"replace_path=\"{p}\"\n")));
        var project = ModImporter.ImportFolder(Path.Combine(_root, "theirs")).Project;
        project.ExportFolder = Path.Combine(_root, "out");
        return project;
    }

    // ---------------- Unclosed files ----------------

    [Fact]
    public void AFileWithoutItsLastBraceIsRead()
    {
        var file = Put("a.txt", "ideas = {\n\tcountry = {\n\t\tone = { a = yes }\n\t}\n\tother = {\n\t\ttwo = { b = yes }\n\t}\n# end");
        var ideas = PdxParser.ParseFile(file).GetBlock("ideas")!;
        Assert.Equal(new[] { "country", "other" }, ideas.Entries.Select(e => e.Key));
        Assert.NotNull(ideas.GetBlock("other")!.Find("two"));

        // script typed in the app still has to be complete
        Assert.False(PdxParser.TryParse("a = { b = yes", out _, out _));
    }

    [Theory]
    [InlineData("a = { } }")]
    [InlineData("a = { b = ")]
    public void AFileThatIsWrongOtherwiseIsNot(string text) =>
        Assert.Throws<PdxParseException>(() => PdxParser.ParseFile(Put("a.txt", text)));

    [Fact]
    public void SpiritsOfAnUnclosedFileAreKnown()
    {
        Put("hoi4/common/ideas/SOV.txt", "ideas = { country = { SOV_idea = { } }");
        Assert.True(GameSpirits.HasIdea(Path.Combine(_root, "hoi4"), "SOV_idea"));
    }

    // ---------------- replace_path ----------------

    [Fact]
    public void ReplacePathsAreKeptAndSaved()
    {
        var project = Import("history/units tests/ common/bookmarks ../outside history/units");
        Assert.Equal(new[] { "history/units", "tests" }, project.ReplacePaths);
        Assert.Equal(project.ReplacePaths, ProjectFile.Deserialize(ProjectFile.Serialize(project)).ReplacePaths);
    }

    [Fact]
    public void AReplacePathNeedsItsFiles()
    {
        Put("theirs/history/units/a.txt", "x");
        Put("theirs/history/units/b.txt", "x");
        var project = Import("history/units tests");

        var result = ModExporter.Export(project);
        Assert.DoesNotContain("history/units", Descriptor);
        Assert.Contains("replace_path=\"tests\"\n", Descriptor);      // the imported mod has nothing there either
        Assert.Contains(result.Warnings, w => w.Contains("1 of the imported mod's replace_path lines") && w.Contains("history/units"));

        Put(Out("history/units/a.txt"), "x");
        ModExporter.Export(project);
        Assert.DoesNotContain("history/units", Descriptor);

        Put(Out("history/units/b.txt"), "x");
        result = ModExporter.Export(project);
        Assert.Contains("replace_path=\"history/units\"\n", Descriptor);
        Assert.Contains("replace_path=\"history/units\"\n", File.ReadAllText(Path.Combine(_root, "out", "theirs.mod")));
        Assert.DoesNotContain(result.Warnings, w => w.Contains("replace_path"));
    }

    [Fact]
    public void ReplacePathsAreLeftOutWhenTheModIsGoneOrABaseMod()
    {
        var project = Import("tests");
        project.isSubmod = true;
        Assert.Empty(ImportedMod.ReplacePaths(project, _root));

        project.isSubmod = false;
        project.ImportFromFolder = Path.Combine(_root, "gone");
        var left = new List<string>();
        Assert.Empty(ImportedMod.ReplacePaths(project, _root, left));
        Assert.Equal(new[] { "tests" }, left);
    }

    // ---------------- Defines ----------------

    [Fact]
    public void DefinesAreCopied()
    {
        Put("theirs/common/defines/x_defines.lua", "NDefines.NGame.START_DATE = \"1952.1.1.12\"");
        Put("theirs/common/defines/notes.md", "x");
        var project = Import("tests");
        ModExporter.Export(project);

        var copy = Path.Combine(_root, Out("common/defines/x_defines.lua"));
        Assert.Contains("1952.1.1.12", File.ReadAllText(copy));
        Assert.False(File.Exists(Path.Combine(_root, Out("common/defines/notes.md"))));

        // one that was edited in the mod stays
        File.WriteAllText(copy, "edited");
        ModExporter.Export(project);
        Assert.Equal("edited", File.ReadAllText(copy));

        project.isSubmod = true;
        File.Delete(copy);
        ModExporter.Export(project);
        Assert.False(File.Exists(copy));
    }
}
