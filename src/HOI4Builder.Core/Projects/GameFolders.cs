using System.Text.Json;
using System.Text.RegularExpressions;

namespace HOI4Builder.Core.Projects;

/// <summary>
/// Finds the Hearts of Iron IV install folder and the game's local mod folder on this computer,
/// so new projects don't have to be pointed at them by hand.
/// </summary>
public static class GameFolders
{
    public const string GameFolderName = "Hearts of Iron IV";

    /// <summary>True when the folder looks like a HOI4 install (it has the game's script folders).</summary>
    public static bool IsInstall(string? folder) =>
        !string.IsNullOrWhiteSpace(folder)
        && Directory.Exists(Path.Combine(folder, "common", "country_tags"))
        && Directory.Exists(Path.Combine(folder, "history"));

    /// <summary>The HOI4 install folder, or null when none was found.</summary>
    public static string? DetectInstall() => DetectInstall(SteamRoots(), OtherInstallCandidates());

    public static string? DetectInstall(IEnumerable<string> steamRoots, IEnumerable<string> otherCandidates)
    {
        var candidates = steamRoots
            .SelectMany(SteamLibraries)
            .Select(lib => Path.Combine(lib, "steamapps", "common", GameFolderName))
            .Concat(otherCandidates);

        foreach (var candidate in candidates)
            if (IsInstall(candidate))
                return Path.GetFullPath(candidate);

        return null;
    }

    /// <summary>A Steam install folder plus every extra library listed in its libraryfolders.vdf.</summary>
    public static IReadOnlyList<string> SteamLibraries(string steamRoot)
    {
        var result = new List<string>();
        if (!Directory.Exists(steamRoot))
            return result;

        result.Add(steamRoot);

        var vdf = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(vdf))
            return result;

        try
        {
            foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\""))
            {
                var path = m.Groups[1].Value.Replace("\\\\", "\\");
                if (!result.Any(p => SamePath(p, path)))
                    result.Add(path);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        return result;
    }

    /// <summary>
    /// The game's local "mod" folder (where the launcher looks for .mod files), or null when the
    /// game's user data folder doesn't exist. The mod folder itself may not exist yet; export creates it.
    /// </summary>
    public static string? DetectModFolder(string? installFolder = null) =>
        DetectModFolder(installFolder, UserDataCandidates());

    public static string? DetectModFolder(string? installFolder, IEnumerable<string> userDataCandidates)
    {
        var fromLauncher = LauncherDataPath(installFolder);
        var candidates = fromLauncher is null ? userDataCandidates : userDataCandidates.Prepend(fromLauncher);

        foreach (var data in candidates)
            if (Directory.Exists(data))
                return Path.Combine(Path.GetFullPath(data), "mod");

        return null;
    }

    /// <summary>The game version in descriptor form ("1.20.*") from the install's launcher-settings.json.</summary>
    public static string? DetectGameVersion(string? installFolder)
    {
        var raw = ReadLauncherSetting(installFolder, "rawVersion");
        if (raw is null)
            return null;

        var parts = raw.Split('.');
        return parts.Length >= 2 && parts.Take(2).All(p => p.Length > 0 && p.All(char.IsDigit))
            ? $"{parts[0]}.{parts[1]}.*"
            : null;
    }

    /// <summary>
    /// Fills a project's blank install and export folders from what is found on this computer.
    /// It is not an undoable edit: the values are defaults, found again the next time if not saved.
    /// Returns a short line for each folder it filled.
    /// </summary>
    public static IReadOnlyList<string> FillMissing(ModProject project) =>
        FillMissing(project, DetectInstall, DetectModFolder);

    public static IReadOnlyList<string> FillMissing(
        ModProject project, Func<string?> detectInstall, Func<string?, string?> detectModFolder)
    {
        var filled = new List<string>();

        if (string.IsNullOrWhiteSpace(project.GameInstallFolder) && detectInstall() is { } install)
        {
            project.GameInstallFolder = install;
            filled.Add($"HOI4 install folder: {install}");
        }

        if (string.IsNullOrWhiteSpace(project.ExportFolder) && detectModFolder(project.GameInstallFolder) is { } mods)
        {
            project.ExportFolder = mods;
            filled.Add($"export folder: {mods}");
        }

        return filled;
    }

    // ---- where to look ----

    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    private static string XdgDataHome =>
        Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } xdg
            ? xdg
            : Path.Combine(Home, ".local", "share");

    private static string Documents =>
        OperatingSystem.IsWindows()
            ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
            : Path.Combine(Home, "Documents");

    private static IEnumerable<string> SteamRoots()
    {
        if (OperatingSystem.IsWindows())
        {
            if (WindowsSteamPath() is { } fromRegistry)
                yield return fromRegistry;

            foreach (var pf in new[] { "ProgramFiles(x86)", "ProgramFiles" })
                if (Environment.GetEnvironmentVariable(pf) is { Length: > 0 } dir)
                    yield return Path.Combine(dir, "Steam");
        }
        else if (OperatingSystem.IsMacOS())
        {
            yield return Path.Combine(Home, "Library", "Application Support", "Steam");
        }
        else
        {
            yield return Path.Combine(XdgDataHome, "Steam");
            yield return Path.Combine(Home, ".steam", "steam");
            yield return Path.Combine(Home, ".steam", "root");
            yield return Path.Combine(Home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam");
            yield return Path.Combine(Home, "snap", "steam", "common", ".local", "share", "Steam");
        }
    }

    private static string? WindowsSteamPath()
    {
        if (!OperatingSystem.IsWindows())
            return null;

        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            return key?.GetValue("SteamPath") as string;
        }
        catch (Exception)
        {
            return null;
        }
    }

    // installs outside Steam (GOG and similar)
    private static IEnumerable<string> OtherInstallCandidates()
    {
        if (OperatingSystem.IsWindows())
        {
            yield return Path.Combine(@"C:\GOG Games", GameFolderName);
            if (Environment.GetEnvironmentVariable("ProgramFiles(x86)") is { Length: > 0 } pf)
                yield return Path.Combine(pf, "GOG Galaxy", "Games", GameFolderName);
        }
        else if (OperatingSystem.IsMacOS())
        {
            yield return Path.Combine("/Applications", GameFolderName);
        }
        else
        {
            yield return Path.Combine(Home, "GOG Games", GameFolderName);
        }
    }

    private static IEnumerable<string> UserDataCandidates()
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS())
            yield return Path.Combine(XdgDataHome, "Paradox Interactive", GameFolderName);

        yield return Path.Combine(Documents, "Paradox Interactive", GameFolderName);
    }

    // the launcher names the user data folder in launcher-settings.json, e.g.
    // "gameDataPath": "$LINUX_DATA_HOME/Paradox Interactive/Hearts of Iron IV"
    private static string? LauncherDataPath(string? installFolder)
    {
        var path = ReadLauncherSetting(installFolder, "gameDataPath");
        if (path is null)
            return null;

        path = path
            .Replace("$LINUX_DATA_HOME", XdgDataHome)
            .Replace("%USER_DOCUMENTS%", Documents)
            .Replace("$USER_DOCUMENTS", Documents);

        // an unknown placeholder means we can't trust the result
        return path.Contains('$') || path.Contains('%') ? null : path.Replace('/', Path.DirectorySeparatorChar);
    }

    private static string? ReadLauncherSetting(string? installFolder, string key)
    {
        if (string.IsNullOrWhiteSpace(installFolder))
            return null;

        var file = Path.Combine(installFolder, "launcher-settings.json");
        if (!File.Exists(file))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file),
                new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            return doc.RootElement.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
