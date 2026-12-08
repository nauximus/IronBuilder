using System.Text;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// The game's own ideology definitions and their localisation, read from the install folder.
public sealed record GameIdeologies(IReadOnlyList<IdeologyGroup> Groups, IReadOnlyDictionary<string, string> Localisation)
{
    public IdeologyGroup? Find(string id) => Groups.FirstOrDefault(g => g.Id == id);

    public static GameIdeologies? Load(string? installFolder, List<string> warnings)
    {
        if (string.IsNullOrWhiteSpace(installFolder))
            return null;

        var dir = Path.Combine(installFolder, "common", "ideologies");
        if (!Directory.Exists(dir))
            return null;

        var groups = new List<IdeologyGroup>();
        foreach (var file in Directory.EnumerateFiles(dir, "*.txt").OrderBy(f => f, StringComparer.Ordinal))
        {
            try
            {
                groups.AddRange(IdeologyMapper.Read(PdxParser.ParseFile(file)));
            }
            catch (Exception ex) when (ex is PdxParseException or IOException or UnauthorizedAccessException)
            {
                warnings.Add($"Could not read the game's {Path.GetFileName(file)}: {ex.Message}");
            }
        }

        var loc = LocalisationReader.ReadFolder(installFolder, "english", warnings);
        IdeologyMapper.ApplyLocalisation(groups, loc);
        return new GameIdeologies(groups, loc);
    }

    private static readonly object CacheLock = new();
    private static (string Key, IReadOnlyList<IdeologyGroup> Groups)? _cache;

    // Only the definitions (no localisation), cached until the game's files change: cheap enough
    // for the health checks, which run after every edit. Null without a readable install folder.
    public static IReadOnlyList<IdeologyGroup>? LoadDefinitions(string? installFolder)
    {
        if (string.IsNullOrWhiteSpace(installFolder))
            return null;

        var dir = Path.Combine(installFolder, "common", "ideologies");
        if (!Directory.Exists(dir))
            return null;

        var files = Directory.EnumerateFiles(dir, "*.txt").OrderBy(f => f, StringComparer.Ordinal).ToList();
        var key = string.Join("|", files.Select(f => f + "@" + File.GetLastWriteTimeUtc(f).Ticks));

        lock (CacheLock)
        {
            if (_cache is { } cached && cached.Key == key)
                return cached.Groups;
        }

        var groups = new List<IdeologyGroup>();
        foreach (var file in files)
        {
            try
            {
                groups.AddRange(IdeologyMapper.Read(PdxParser.ParseFile(file)));
            }
            catch (Exception ex) when (ex is PdxParseException or IOException or UnauthorizedAccessException) { }
        }

        lock (CacheLock)
            _cache = (key, groups);
        return groups;
    }
}

// Writes the project's ideologies:
//  - ideologies the game doesn't have go into common/ideologies/<mod>_ideologies.txt, which the
//    game loads next to its own file, so nothing of the game's is replaced;
//  - only when a base-game ideology was changed is common/ideologies/00_ideologies.txt written.
//    It has the game's file name, so it replaces the game's file and has to hold every ideology.
//  - names go into localisation; changed names of base-game ideologies go into the "replace"
//    folder, which is the only way to override the game's own text.
public static class IdeologyExporter
{
    public const string GameFileName = "00_ideologies.txt";

    public static IReadOnlyList<ExportFile> BuildFiles(ModProject project, GameIdeologies? game, List<string> warnings)
    {
        var files = new List<ExportFile>();

        // In the game: compared with the game's own definition. Without an install folder the
        // built-in ids count as the game's. A built-in id the project only knows by id (bare)
        // and the game doesn't have is nothing to write.
        bool InGame(string id) => game is null ? IdeologyGroup.VanillaIds.Contains(id) : game.Find(id) is not null;

        var own = project.Ideologies.Where(g => !InGame(g.Id) && !(g.IsVanilla && g.IsBare)).ToList();
        var baseInProject = project.Ideologies.Where(g => InGame(g.Id)).ToList();

        var changed = new List<string>();
        if (game is not null)
        {
            foreach (var g in baseInProject.Where(g => !g.IsBare))
            {
                var original = game.Find(g.Id)!;
                if (IdeologyMapper.Normalize(g) != IdeologyMapper.Normalize(original))
                    changed.Add(g.Id);
            }
        }
        else if (baseInProject.Any(g => !g.IsBare))
        {
            warnings.Add("Changes to base-game ideologies were not exported: set the HOI4 install folder so export can compare them with the game's.");
        }

        // A group whose sub-ideologies can't be picked at random makes the game crash when it
        // generates a leader for it, so such a file is never written.
        var unpickable = project.Ideologies
            .Where(g => !g.IsBare && (own.Contains(g) || changed.Contains(g.Id)))
            .Where(g => !g.SubIdeologies.Any(s => s.CanBeRandomlySelected))
            .Select(g => g.Id)
            .ToList();
        if (unpickable.Count > 0)
        {
            warnings.Add($"Ideologies were not exported: no sub-ideology of {string.Join(", ", unpickable)} can be picked at random, " +
                         "and the game crashes when it generates a leader for such an ideology. Allow random selection on at least one of them.");
            return files;
        }

        if (changed.Count > 0)
        {
            // replace the game's file: every base ideology (the project's version, or the game's
            // when the project only knows it by id), then the mod's own
            var all = game!.Groups
                .Select(g => project.FindIdeology(g.Id) is { IsBare: false } mine ? mine : g)
                .Concat(own)
                .ToList();

            files.Add(new ExportFile($"common/ideologies/{GameFileName}",
                IdeologyMapper.Write(all, CountryExporter.GeneratedMarker), false));

            warnings.Add($"{string.Join(", ", changed)} differ from the game's, so the mod replaces the game's {GameFileName}. " +
                         "Game updates to ideologies won't reach this mod until it is exported again from a fresh copy.");
        }
        else if (own.Count > 0)
        {
            files.Add(new ExportFile($"common/ideologies/{project.ModId}_ideologies.txt",
                IdeologyMapper.Write(own, CountryExporter.GeneratedMarker), false));
        }

        if (own.Count > 0)
        {
            files.Add(new ExportFile($"localisation/english/{project.ModId}_ideologies_l_english.yml",
                BuildOwnLocalisation(own), true));
        }

        if (game is not null && BuildReplacedLocalisation(baseInProject, game) is { } replaced)
        {
            files.Add(new ExportFile($"localisation/english/replace/{project.ModId}_ideologies_l_english.yml",
                replaced, true));
        }

        return files;
    }

    // every file name this exporter may write; the ones not written this time are retired
    public static IEnumerable<string> PossibleFiles(ModProject project) => new[]
    {
        $"common/ideologies/{GameFileName}",
        $"common/ideologies/{project.ModId}_ideologies.txt",
        $"localisation/english/{project.ModId}_ideologies_l_english.yml",
        $"localisation/english/replace/{project.ModId}_ideologies_l_english.yml",
    };

    private static string BuildOwnLocalisation(IEnumerable<IdeologyGroup> groups)
    {
        var lines = new List<string> { "l_english:" };
        foreach (var g in groups)
        {
            var name = Blank(g.Name) ? g.Id : g.Name;
            var noun = Blank(g.Noun) ? name : g.Noun;

            Line(lines, g.Id, name);
            Line(lines, g.Id + "_noun", noun);
            if (!Blank(g.Description))
                Line(lines, g.Id + "_desc", g.Description);

            // the game shows these for the ideology's drift and acceptance modifiers
            Line(lines, g.Id + "_drift", $"Daily {noun} Support");
            Line(lines, g.Id + "_acceptance", $"Acceptance of {name} Diplomacy");

            foreach (var s in g.SubIdeologies)
            {
                Line(lines, s.Id, Blank(s.Name) ? s.Id : s.Name);
                if (!Blank(s.Description))
                    Line(lines, s.Id + "_desc", s.Description);
            }
        }

        return string.Join("\n", lines) + "\n";
    }

    // only the texts that differ from the game's; null when there are none
    private static string? BuildReplacedLocalisation(IEnumerable<IdeologyGroup> groups, GameIdeologies game)
    {
        var lines = new List<string> { "l_english:" };

        void Changed(string key, string value)
        {
            if (!Blank(value) && game.Localisation.GetValueOrDefault(key) != value)
                Line(lines, key, value);
        }

        foreach (var g in groups.Where(g => !g.IsBare))
        {
            Changed(g.Id, g.Name);
            Changed(g.Id + "_noun", g.Noun);
            Changed(g.Id + "_desc", g.Description);
            foreach (var s in g.SubIdeologies)
            {
                Changed(s.Id, s.Name);
                Changed(s.Id + "_desc", s.Description);
            }
        }

        return lines.Count == 1 ? null : string.Join("\n", lines) + "\n";
    }

    private static void Line(List<string> lines, string key, string text) =>
        lines.Add($" {key}:0 \"{text.Trim().Replace("\r\n", "\n").Replace("\n", "\\n").Replace("\"", "\\\"")}\"");

    private static bool Blank(string? text) => string.IsNullOrWhiteSpace(text);
}
