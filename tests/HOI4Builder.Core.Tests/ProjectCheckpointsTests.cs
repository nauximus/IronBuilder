using HOI4Builder.Core.Projects;
using Xunit;

namespace HOI4Builder.Core.Tests;

public sealed class ProjectCheckpointsTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "hoi4builder-checkpoints-" + Guid.NewGuid().ToString("N"));

    public ProjectCheckpointsTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private ModProject SavedProject(string name = "Test Mod")
    {
        var project = ModProject.CreateNew(name, "test_mod", "1.19.*", Path.Combine(_root, "out"));
        project.Countries.Add(new Country("TST", "Testland"));
        ProjectFile.Save(project, Path.Combine(_root, "mod.modpr"));
        return project;
    }

    [Fact]
    public void FolderSitsNextToProjectFile()
    {
        var folder = ProjectCheckpoints.FolderFor(Path.Combine(_root, "mod.modpr"));
        Assert.Equal(Path.Combine(_root, "mod.checkpoints"), folder);
    }

    [Fact]
    public void CreateRequiresSavedProject()
    {
        var project = ModProject.CreateNew("Unsaved", "unsaved", "1.19.*", _root);
        Assert.Throws<InvalidOperationException>(() => ProjectCheckpoints.Create(project, "x"));
    }

    [Fact]
    public void ListIsEmptyWhenNoFolder()
    {
        Assert.Empty(ProjectCheckpoints.List(Path.Combine(_root, "mod.modpr")));
    }

    [Fact]
    public void CreateWritesLoadableSnapshotWithLabel()
    {
        var project = SavedProject();

        var checkpoint = ProjectCheckpoints.Create(project, "Before focus rework");

        Assert.Equal("Before focus rework", checkpoint.Label);
        Assert.True(checkpoint.SizeBytes > 0);
        Assert.True((DateTime.UtcNow - checkpoint.CreatedUtc).Duration() < TimeSpan.FromMinutes(1));

        var loaded = ProjectFile.Load(checkpoint.Path);
        Assert.Equal("Test Mod", loaded.Name);
        Assert.Equal("TST", Assert.Single(loaded.Countries).Tag);
    }

    [Fact]
    public void SnapshotIncludesUnsavedChanges()
    {
        var project = SavedProject();
        project.Countries.Add(new Country("NEW", "Newland")); // not saved to mod.modpr

        var checkpoint = ProjectCheckpoints.Create(project, null);

        Assert.Equal(2, ProjectFile.Load(checkpoint.Path).Countries.Count);
        Assert.Single(ProjectFile.Load(project.FilePath!).Countries);
    }

    [Theory]
    [InlineData(null, "Checkpoint")]
    [InlineData("   ", "Checkpoint")]
    [InlineData("a/b:c*d", "a-b-c-d")]
    [InlineData("trailing dots...", "trailing dots")]
    public void LabelsAreSanitized(string? label, string expected)
    {
        var checkpoint = ProjectCheckpoints.Create(SavedProject(), label);
        Assert.Equal(expected, checkpoint.Label);
    }

    [Fact]
    public void LongLabelsAreTrimmed()
    {
        var checkpoint = ProjectCheckpoints.Create(SavedProject(), new string('x', 200));
        Assert.Equal(60, checkpoint.Label.Length);
    }

    [Fact]
    public void SameLabelInSameSecondGetsDistinctFilesButSameLabel()
    {
        var project = SavedProject();

        var first = ProjectCheckpoints.Create(project, "Same");
        var second = ProjectCheckpoints.Create(project, "Same");

        Assert.NotEqual(first.Path, second.Path);
        Assert.Equal("Same", second.Label);
        Assert.Equal(2, ProjectCheckpoints.List(project.FilePath!).Count);
    }

    [Fact]
    public void ListIsNewestFirst()
    {
        var project = SavedProject();
        var folder = ProjectCheckpoints.FolderFor(project.FilePath!);
        Directory.CreateDirectory(folder);

        File.WriteAllText(Path.Combine(folder, "20240101-120000_Old.modpr"), ProjectFile.Serialize(project));
        File.WriteAllText(Path.Combine(folder, "20250601-080000_New.modpr"), ProjectFile.Serialize(project));

        var list = ProjectCheckpoints.List(project.FilePath!);

        Assert.Equal(new[] { "New", "Old" }, list.Select(c => c.Label));
        Assert.Equal(new DateTime(2025, 6, 1, 8, 0, 0, DateTimeKind.Utc), list[0].CreatedUtc);
    }

    [Fact]
    public void DeleteRemovesCheckpoint()
    {
        var project = SavedProject();
        var checkpoint = ProjectCheckpoints.Create(project, "Gone");

        ProjectCheckpoints.Delete(checkpoint.Path);

        Assert.Empty(ProjectCheckpoints.List(project.FilePath!));
    }

    [Fact]
    public void RestoreReturnsSnapshotAtProjectPathAndBacksUpCurrent()
    {
        var project = SavedProject("Original");
        var checkpoint = ProjectCheckpoints.Create(project, "Good state");

        project.Name = "Broken";
        var restored = ProjectCheckpoints.Restore(project, checkpoint.Path);

        Assert.Equal("Original", restored.Name);
        Assert.Equal(project.FilePath, restored.FilePath);

        var backup = Assert.Single(ProjectCheckpoints.List(project.FilePath!), c => c.Label == "Before restore");
        Assert.Equal("Broken", ProjectFile.Load(backup.Path).Name);
    }

    [Fact]
    public void RestoreOfDamagedCheckpointThrowsWithoutBackingUp()
    {
        var project = SavedProject();
        var folder = ProjectCheckpoints.FolderFor(project.FilePath!);
        Directory.CreateDirectory(folder);
        var damaged = Path.Combine(folder, "20250101-000000_Damaged.modpr");
        File.WriteAllText(damaged, "{ not json");

        Assert.Throws<ProjectFileException>(() => ProjectCheckpoints.Restore(project, damaged));
        Assert.DoesNotContain(ProjectCheckpoints.List(project.FilePath!), c => c.Label == "Before restore");
    }
}
