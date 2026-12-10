using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Projects;
using Xunit;

namespace HOI4Builder.Core.Tests;

public sealed class ProjectHealthTests
{
    private static ModProject Clean()
    {
        var project = ModProject.CreateNew("Test Mod", "test_mod", "1.19.*", Path.GetTempPath());
        project.GameInstallFolder = Path.GetTempPath();   // any existing folder
        project.Countries.Add(new Country("TST", "Testland"));
        project.FocusTrees.Add(Tree("tst_tree", "TST", ("A", 0, 0), ("B", 1, 1)));
        return project;
    }

    private static FocusTree Tree(string id, string? tag, params (string Id, int X, int Y)[] focuses)
    {
        var tree = new FocusTree { Id = id, Country = tag is null ? null : CountryAssignment.Build(tag) };
        foreach (var (focusId, x, y) in focuses)
            tree.Focuses.Add(new Focus { Id = focusId, Name = focusId, X = x, Y = y });
        return tree;
    }

    private static HealthIssue Only(ModProject project, string fragment)
    {
        var matches = ProjectHealth.Evaluate(project).Issues.Where(i => i.Message.Contains(fragment)).ToList();
        return Assert.Single(matches);
    }

    [Fact]
    public void CleanProjectHasNoIssues()
    {
        var report = ProjectHealth.Evaluate(Clean());

        Assert.Empty(report.Issues);
        Assert.Equal(1 + 1 + 2, report.AuthoredItems);
    }

    [Fact]
    public void MissingExportFolderBlocksExport()
    {
        var project = Clean();
        project.ExportFolder = null;

        var issue = Only(project, "export folder");
        Assert.Equal(HealthSeverity.Error, issue.Severity);
        Assert.Equal(HealthArea.Settings, issue.Target.Area);
    }

    [Fact]
    public void InstallFolderIsOnlyCheckedWhenSet()
    {
        var project = Clean();
        Assert.DoesNotContain(ProjectHealth.Evaluate(project).Issues, i => i.Message.Contains("install folder"));

        project.GameInstallFolder = Path.Combine(Path.GetTempPath(), "no-such-hoi4-" + Guid.NewGuid());
        Assert.Equal(HealthSeverity.Warning, Only(project, "install folder").Severity);
    }

    [Fact]
    public void CountriesWithoutInstallFolderWarnAboutBaseGameTags()
    {
        var project = Clean();
        project.GameInstallFolder = null;

        Assert.Equal(HealthArea.Settings, Only(project, "treats every country as new").Target.Area);

        project.Countries.Clear();
        Assert.DoesNotContain(ProjectHealth.Evaluate(project).Issues, i => i.Message.Contains("treats every country"));
    }

    [Fact]
    public void ErrorsAreListedBeforeWarnings()
    {
        var project = Clean();
        project.GameVersion = "";       // warning, found first
        project.Name = "";              // error

        var issues = ProjectHealth.Evaluate(project).Issues;
        Assert.Equal(HealthSeverity.Error, issues[0].Severity);
        Assert.Equal(HealthSeverity.Warning, issues[^1].Severity);
    }

    [Fact]
    public void DuplicateAndInvalidTagsAreErrorsOnTheCountry()
    {
        var project = Clean();
        project.Countries.Add(new Country("TST", "Copy"));
        project.Countries.Add(new Country("ab", "Bad"));

        var duplicate = Only(project, "used by 2 countries");
        Assert.Equal(HealthSeverity.Error, duplicate.Severity);
        Assert.Equal(new HealthTarget(HealthArea.Country, "TST"), duplicate.Target);

        Assert.Equal(HealthSeverity.Error, Only(project, "ab:").Severity);
    }

    [Fact]
    public void PartyPopularityMustAddUpTo100()
    {
        var project = Clean();
        var country = project.Countries[0];
        country.PartyPopularity["democratic"] = 60;
        country.PartyPopularity["fascism"] = 30;

        Assert.Contains("90%", Only(project, "party popularity").Message);

        country.PartyPopularity["communism"] = 10;
        Assert.Empty(ProjectHealth.Evaluate(project).Issues);
    }

    [Fact]
    public void UnknownRulingIdeologyIsAWarning()
    {
        var project = Clean();
        project.Countries[0].RulingIdeology = "monarchist";

        Assert.Equal(HealthSeverity.Warning, Only(project, "monarchist").Severity);
    }

    [Fact]
    public void SubjectsAreChecked()
    {
        var project = Clean();
        var subjects = project.Countries[0].Subjects;
        subjects.Add(new SubjectRelation { TargetTag = "TST" });
        subjects.Add(new SubjectRelation { TargetTag = "GHO" });
        subjects.Add(new SubjectRelation { TargetTag = "GHO" });

        Assert.Equal(HealthSeverity.Error, Only(project, "its own subject").Severity);
        Assert.Equal(2, ProjectHealth.Evaluate(project).Issues.Count(i => i.Message.Contains("GHO, which is not a country")));
        Assert.Equal(HealthSeverity.Warning, Only(project, "more than once").Severity);
    }

    [Fact]
    public void UnassignedAndEmptyTreesAreWarningsOnTheTree()
    {
        var project = Clean();
        project.FocusTrees.Add(Tree("loose", null));

        var unassigned = Only(project, "not assigned");
        Assert.Equal(new HealthTarget(HealthArea.FocusTree, null, "loose"), unassigned.Target);
        Assert.Equal(HealthSeverity.Warning, Only(project, "has no focuses").Severity);
    }

    [Fact]
    public void DuplicateIdsAreFound()
    {
        var project = Clean();
        var tree = project.FocusTrees[0];
        tree.Focuses.Add(new Focus { Id = "A", X = 5, Y = 5 });
        project.FocusTrees.Add(Tree("tst_tree", "TST", ("C", 0, 0)));
        project.FocusTrees.Add(Tree("other", "TST", ("B", 0, 0)));

        Assert.Equal(HealthSeverity.Error, Only(project, "A appears more than once").Severity);
        Assert.Equal(HealthSeverity.Error, Only(project, "used by 2 trees").Severity);
        Assert.Equal(HealthSeverity.Warning, Only(project, "unique across trees").Severity);
    }

    [Fact]
    public void BrokenLinksAreWarnings()
    {
        var project = Clean();
        var b = project.FocusTrees[0].Focuses[1];
        b.Prerequisites.Add(new List<string> { "MISSING" });
        b.MutuallyExclusive.Add("GONE");
        b.RelativePositionId = "NOWHERE";

        Assert.Equal(HealthSeverity.Warning, Only(project, "requires MISSING").Severity);
        Assert.Equal(HealthSeverity.Warning, Only(project, "exclusive with GONE").Severity);
        Assert.Equal(HealthSeverity.Warning, Only(project, "relative to NOWHERE").Severity);
    }

    [Fact]
    public void LinksToSharedFocusesAreNotFlagged()
    {
        var project = Clean();
        var tree = project.FocusTrees[0];
        tree.SharedFocusIds.Add("SHARED_start");
        tree.Focuses[1].Prerequisites.Add(new List<string> { "SHARED_start" });

        Assert.Empty(ProjectHealth.Evaluate(project).Issues);
    }

    [Fact]
    public void SelfExclusionIsAnError()
    {
        var project = Clean();
        project.FocusTrees[0].Focuses[0].MutuallyExclusive.Add("A");

        Assert.Equal(HealthSeverity.Error, Only(project, "exclusive with itself").Severity);
    }

    [Fact]
    public void PrerequisiteLoopsAreErrorsForEveryFocusInTheLoop()
    {
        var project = Clean();
        var tree = project.FocusTrees[0];
        tree.Focuses.Add(new Focus { Id = "C", X = 2, Y = 2 });
        tree.Focuses[0].Prerequisites.Add(new List<string> { "C" });   // A needs C
        tree.Focuses[1].Prerequisites.Add(new List<string> { "A" });   // B needs A
        tree.Focuses[2].Prerequisites.Add(new List<string> { "B" });   // C needs B

        var loops = ProjectHealth.Evaluate(project).Issues.Where(i => i.Message.Contains("prerequisite loop")).ToList();
        Assert.Equal(3, loops.Count);
        Assert.All(loops, i => Assert.Equal(HealthSeverity.Error, i.Severity));
    }

    [Fact]
    public void ChainWithoutLoopIsFine()
    {
        var project = Clean();
        project.FocusTrees[0].Focuses[1].Prerequisites.Add(new List<string> { "A" });

        Assert.Empty(ProjectHealth.Evaluate(project).Issues);
    }

    [Fact]
    public void OverlappingFocusesAreAWarning()
    {
        var project = Clean();
        project.FocusTrees[0].Focuses[1].X = 0;
        project.FocusTrees[0].Focuses[1].Y = 0;

        Assert.Contains("A, B", Only(project, "overlap").Message);
    }

    [Fact]
    public void ProtectedSourceFileIsAWarning()
    {
        var project = Clean();
        project.FocusTrees[0].SourceFile = "common/national_focus/tst.txt";
        project.ProtectedFiles.Add("common/national_focus/tst.txt");

        Assert.Equal(HealthSeverity.Warning, Only(project, "will not be exported").Severity);
    }
}
