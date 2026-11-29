using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace HOI4Builder.Core.Projects;

public sealed record Checkpoint(string Path, DateTime CreatedUtc, string Label, long SizeBytes);

public static class ProjectCheckpoints
{
    private const string FolderSuffix = ".checkpoints";
    private const string StampFormat = "yyyyMMdd-HHmmss";
    private const string DefaultLabel = "Checkpoint";
    private static readonly Regex DuplicateSuffix = new(@" \(\d+\)$", RegexOptions.Compiled);

    // mod.modpr -> same dir/mod.modpr.checkpoints
    public static string FolderFor(string projectFilePath)
    {
        var full = Path.GetFullPath(projectFilePath);
        return Path.Combine(
            Path.GetDirectoryName(full)!, 
            Path.GetFileNameWithoutExtension(full) + FolderSuffix);
    }

    public static Checkpoint Create(ModProject project, string? label)
    {
        if (project.FilePath is null)
            throw new InvalidOperationException("Save the project before creating checkpoints.");

        var folder = FolderFor(project.FilePath);
        Directory.CreateDirectory(folder);

        var stamp = DateTime.UtcNow.ToString(StampFormat, CultureInfo.InvariantCulture);
        var baseName = $"{stamp}_{Sanitize(label)}";
        var path = Path.Combine(folder, $"{baseName}" + ProjectFile.Extension);

        for (int n = 2; File.Exists(path); n++)
            path = Path.Combine(folder, $"{baseName} ({n}){ProjectFile.Extension}");

        File.WriteAllText(path, ProjectFile.Serialize(project), new UTF8Encoding(false));
        return Read(path);
    }

    public static IReadOnlyList<Checkpoint> List(string projectFilePath)
    {
        var folder = FolderFor(projectFilePath);
        if (!Directory.Exists(folder))
            return Array.Empty<Checkpoint>();

        return Directory.EnumerateFiles(folder, "*" + ProjectFile.Extension)
            .Select(Read)
            .OrderByDescending(c => c.CreatedUtc)
            .ThenByDescending(c => c.Path, StringComparer.Ordinal)
            .ToList();
    }

    public static void Delete(string checkpointPath) => File.Delete(checkpointPath);

    // returns the project to open
    public static ModProject Restore(ModProject current, string checkpointPath)
    {
        if (current.FilePath is null)
            throw new InvalidOperationException("Save the project before restoring checkpoints.");
        
        var restored = ProjectFile.Load(checkpointPath); // throws before anything is touched if damaged

        Create(current, "Before restore");

        restored.FilePath = current.FilePath;
        return restored;
    }

    private static Checkpoint Read(string path)
    {
        var stem = Path.GetFileNameWithoutExtension(path);
        int split = stem.IndexOf('_');

        var stamp = split > 0 ? stem[..split] : "";
        var label = split > 0 ? stem[(split + 1)..] : stem;
        label = DuplicateSuffix.Replace(label, ""); // "Label (2)" -> "Label"

        var created = DateTime.TryParseExact(
            stamp, StampFormat, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed)
            ? parsed
            : File.GetLastWriteTimeUtc(path);

        return new Checkpoint(path, created, label, new FileInfo(path).Length);
    }

    private static string Sanitize(string? label)
    {
        var text = string.IsNullOrEmpty(label) ? DefaultLabel : label.Trim();

        var sb = new StringBuilder();
        foreach (char c in text)
            sb.Append(char.IsControl(c) || "\\/:*?\"<>|".IndexOf(c) >= 0 ? '-' : c);
        
        var result = sb.ToString().Trim().TrimEnd('.');
        if (result.Length > 60)
            result = result[..60].TrimEnd();

        return result.Length == 0 ? DefaultLabel : result;
    }
}