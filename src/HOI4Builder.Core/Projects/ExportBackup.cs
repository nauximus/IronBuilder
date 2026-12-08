namespace HOI4Builder.Core.Projects;

// Copies of files export replaced or retired. They go in "<mod id>_backup" next to the mod folder,
// keeping their paths: the game reads every file in its script folders whatever the extension,
// so a "file.txt.bak" left in common/ideologies is loaded as a second copy of the ideologies.
public static class ExportBackup
{
    public static string FolderFor(string modFolder)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(modFolder));
        return Path.Combine(Path.GetDirectoryName(full)!, Path.GetFileName(full) + "_backup");
    }

    // A file inside the mod keeps its path; one beside it (the launcher's <mod id>.mod) goes
    // at the top of the backup folder, since its relative path ("../x.mod") would point back at itself.
    public static string PathFor(string modFolder, string file)
    {
        var relative = Path.GetRelativePath(modFolder, file);
        if (relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) || Path.IsPathRooted(relative))
            relative = Path.GetFileName(file);
        return Path.Combine(FolderFor(modFolder), relative);
    }

    public static void Copy(string modFolder, string file)
    {
        var backup = PathFor(modFolder, file);
        Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
        File.Copy(file, backup, overwrite: true);
    }

    public static void Move(string modFolder, string file)
    {
        var backup = PathFor(modFolder, file);
        Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
        File.Move(file, backup, overwrite: true);
    }

    // Earlier exports left "<file>.bak" next to the file; move those into the backup folder.
    public static void MoveOldBackups(string modFolder, List<string> warnings)
    {
        if (!Directory.Exists(modFolder))
            return;

        var old = Directory.EnumerateFiles(modFolder, "*.bak", SearchOption.AllDirectories).ToList();

        // and the launcher file's copy beside the mod folder
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(modFolder));
        var launcherBackup = full + ".mod.bak";
        if (File.Exists(launcherBackup))
            old.Add(launcherBackup);
        foreach (var file in old)
        {
            var backup = PathFor(modFolder, file[..^".bak".Length]);
            Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
            File.Move(file, backup, overwrite: true);
        }

        if (old.Count > 0)
            warnings.Add($"Moved {old.Count} old .bak file(s) out of the mod into {Path.GetFileName(FolderFor(modFolder))}: " +
                         "the game loads every file in its folders, .bak ones included.");
    }
}
