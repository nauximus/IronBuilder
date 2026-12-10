namespace HOI4Builder.Core.Projects;

// What export carries over from the mod a project was imported from, beyond what the project holds:
// its descriptor's replace_path lines and its common/defines files. A submod's base mod is loaded by
// the game itself, so nothing of it is carried over.
public static class ImportedMod
{
    private const string Defines = "common/defines";

    private static string? Folder(ModProject project) =>
        !project.isSubmod && !string.IsNullOrWhiteSpace(project.ImportFromFolder) && Directory.Exists(project.ImportFromFolder)
            ? project.ImportFromFolder : null;

    // a folder inside the game's; it comes from a file someone else wrote
    public static bool IsValidPath(string path) =>
        path.Length > 0 && !path.Contains('"') && !Path.IsPathRooted(path) && !path.Split('/', '\\').Any(p => p is "" or "." or "..");

    // The replace_path lines of the exported mod. One makes the game skip a folder of its own, so an
    // imported one is only written when every file the imported mod has in that folder is in the
    // exported mod too. left gets the others.
    public static List<string> ReplacePaths(ModProject project, string? modFolder, List<string>? left = null)
    {
        var paths = new List<string>();

        // the scenarios' own setting decides on this one
        if (ScenarioExporter.HidesGame(project))
            paths.Add(ScenarioExporter.BookmarkFolder);
        if (project.isSubmod)
            return paths;

        var source = Folder(project);
        foreach (var path in project.ReplacePaths.Where(p => p != ScenarioExporter.BookmarkFolder && IsValidPath(p)).Distinct())
        {
            if (source != null && modFolder != null && Files(source, path).All(f => File.Exists(Path.Combine(modFolder, path, f))))
                paths.Add(path);
            else
                left?.Add(path);
        }
        return paths;
    }

    private static IEnumerable<string> Files(string folder, string path)
    {
        var dir = Path.Combine(folder, path);
        return Directory.Exists(dir) ? Directory.EnumerateFiles(dir).Select(f => Path.GetFileName(f)!) : Enumerable.Empty<string>();
    }

    // the defines files the exported mod lacks; one that is there may have been edited, so it is kept
    public static IEnumerable<ExportCopy> DefinesCopies(ModProject project, string modFolder) =>
        Folder(project) is not { } source ? Array.Empty<ExportCopy>()
            : Files(source, Defines).Where(f => Path.GetExtension(f).Equals(".lua", StringComparison.OrdinalIgnoreCase))
                .Where(f => !File.Exists(Path.Combine(modFolder, Defines, f)))
                .OrderBy(f => f, StringComparer.Ordinal)
                .Select(f => new ExportCopy(Path.Combine(source, Defines, f), $"{Defines}/{f}")).ToList();
}
