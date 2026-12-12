using System.Text;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Map;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;


public sealed record ExportResult(
    string ModFolder,
    IReadOnlyList<string> Written,
    int Unchanged,
    IReadOnlyList<string> Warnings);

public static class ModExporter
{
    // descriptor and script files are written without a byte order mark, localisation files with one.
    private static readonly UTF8Encoding NoBom = new(false);
    private static readonly UTF8Encoding WithBom = new(true);

    public static ExportResult Export(ModProject project)
    {
        if (string.IsNullOrWhiteSpace(project.ExportFolder))
            throw new InvalidOperationException("Choose an export folder first.");

        var idError = ModIdRules.Validate(project.ModId);
        if (idError != null)
            throw new InvalidOperationException(idError);
        
        var root = Path.GetFullPath(project.ExportFolder);
        var modFolder = Path.Combine(root, project.ModId);
        Directory.CreateDirectory(modFolder);

        var written = new List<string>();
        var warnings = new List<string>();
        int unchanged = 0;
        ExportBackup.MoveOldBackups(modFolder, warnings);


        void Write(string path, string text, Encoding encoding)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            if (File.Exists(path))
            {
                if (File.ReadAllText(path) == text)
                {
                    unchanged++;
                    return;
                }

                ExportBackup.Copy(modFolder, path);
            }

            File.WriteAllText(path, text, encoding);
            written.Add(Path.GetRelativePath(root, path).Replace('\\', '/'));
        }

        foreach (var group in project.FocusTrees.GroupBy(t => t.SourceFile ?? DefaultFocusPath(t)))
        {
            if (project.ProtectedFiles.Contains(group.Key))
            {
                warnings.Add(
                    $"{group.Key} was not written: it also holds blocks the tool cannot keep yet " +
                    "(such as shared_focus). Copy that file from the original mod by hand.");
                continue;
            }

            var path = SafeCombine(modFolder, group.Key);
            Write(path, PdxWriter.Write(FocusTreeMapper.ToDocument(group)), NoBom);
        }

        var localisation = LocalisationText.English(FocusTexts(project).Texts);
        if (localisation != null)
        {
            Write(
                SafeCombine(modFolder, LocalisationText.PathFor(project, "focuses")),
                localisation,
                WithBom);
        }

        var existingTags = CountryExporter.LoadExistingTags(project, warnings);
        var countryFiles = CountryExporter.BuildFiles(project, existingTags, warnings);
        foreach (var file in countryFiles)
            Write(SafeCombine(modFolder, file.RelativePath), file.Text, file.Utf8Bom ? WithBom : NoBom);

        RetireStaleCountryFiles(project, modFolder, countryFiles, warnings);

        var characterFiles = CharacterExporter.BuildFiles(project, existingTags, warnings);
        foreach (var file in characterFiles)
            Write(SafeCombine(modFolder, file.RelativePath), file.Text, file.Utf8Bom ? WithBom : NoBom);

        RetireStaleCharacterFiles(project, modFolder, characterFiles, warnings);

        var spiritFiles = SpiritExporter.BuildFiles(project, existingTags, warnings);
        foreach (var file in spiritFiles)
            Write(SafeCombine(modFolder, file.RelativePath), file.Text, file.Utf8Bom ? WithBom : NoBom);

        RetireStaleGeneratedFiles(modFolder, SpiritExporter.PossibleFiles(project), spiritFiles, "no national spirits need it", warnings);

        foreach (var (files, possible, reason) in new[]
                 {
                     (DecisionExporter.BuildFiles(project, warnings), DecisionExporter.PossibleFiles(project), "no decisions need it"),
                     (EventExporter.BuildFiles(project, warnings), EventExporter.PossibleFiles(project), "no events need it"),
                     (ScenarioExporter.BuildFiles(project, warnings), ScenarioExporter.PossibleFiles(project), "no scenarios need it"),
                     (LawExporter.BuildFiles(project, warnings), LawExporter.PossibleFiles(project), "no laws need it"),
                     (TechnologyExporter.BuildFiles(project, warnings), TechnologyExporter.PossibleFiles(project), "no technologies need it"),
                     (BalanceExporter.BuildFiles(project, existingTags, warnings), BalanceExporter.PossibleFiles(project), "no balances of power need it"),
                     (FactionExporter.BuildFiles(project, existingTags, warnings), FactionExporter.PossibleFiles(project), "no factions need it"),
                     (EquipmentExporter.BuildFiles(project, warnings), EquipmentExporter.PossibleFiles(project), "no equipment needs it"),
                 })
        {
            foreach (var file in files)
                Write(SafeCombine(modFolder, file.RelativePath), file.Text, file.Utf8Bom ? WithBom : NoBom);
            RetireStaleGeneratedFiles(modFolder, possible, files, reason, warnings);
        }

        var gameIdeologies = GameIdeologies.Load(project.GameInstallFolder, warnings);
        var ideologyFiles = IdeologyExporter.BuildFiles(project, gameIdeologies, warnings);
        foreach (var file in ideologyFiles)
            Write(SafeCombine(modFolder, file.RelativePath), file.Text, file.Utf8Bom ? WithBom : NoBom);

        RetireStaleIdeologyFiles(project, modFolder, ideologyFiles, warnings);

        // flags and portrait images are copied as they are
        foreach (var copy in CountryExporter.FlagCopies(project, existingTags, warnings)
                     .Concat(CharacterExporter.PortraitCopies(project, warnings))
                     .Concat(SpiritExporter.PictureCopies(project, warnings))
                     .Concat(DecisionExporter.PictureCopies(project))
                     .Concat(EventExporter.PictureCopies(project))
                     .Concat(ScenarioExporter.PictureCopies(project))
                     .Concat(LawExporter.PictureCopies(project))
                     .Concat(TechnologyExporter.PictureCopies(project))
                     .Concat(BalanceExporter.PictureCopies(project))
                     .Concat(FactionExporter.PictureCopies(project))
                     .Concat(EquipmentExporter.PictureCopies(project))
                     .Concat(ImportedMod.DefinesCopies(project, modFolder)))
        {
            var target = SafeCombine(modFolder, copy.RelativePath);
            var bytes = File.ReadAllBytes(copy.SourcePath);

            if (File.Exists(target))
            {
                if (File.ReadAllBytes(target).AsSpan().SequenceEqual(bytes))
                {
                    unchanged++;
                    continue;
                }

                ExportBackup.Copy(modFolder, target);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllBytes(target, bytes);
            written.Add(Path.GetRelativePath(root, target).Replace('\\', '/'));
        }

        // map edits need the whole map loaded with the edits applied
        MapExport? mapExport = null;
        if (!project.MapEdits.IsEmpty)
        {
            var folders = MapData.SourceFolders(project);
            try
            {
                var map = MapData.Load(folders, warnings);
                map.ApplyEdits(project.MapEdits);
                mapExport = MapExporter.Build(project, map, folders, warnings);
            }
            catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or IOException)
            {
                warnings.Add("The map changes were not exported: " + ex.Message);
            }
        }

        var stateProvinces = mapExport?.StateProvinces ?? new Dictionary<int, List<int>>();
        var stateFiles = project.StateEdits.Count == 0 && stateProvinces.Count == 0 && project.MapEdits.NewStates.Count == 0
            ? Array.Empty<ExportFile>()
            : StateExporter.BuildFiles(project, BaseGameIndex.For(project), warnings, stateProvinces);
        foreach (var file in stateFiles)
            Write(SafeCombine(modFolder, file.RelativePath), file.Text, file.Utf8Bom ? WithBom : NoBom);

        RetireStaleStateFiles(modFolder, stateFiles, warnings);

        // the new states' names file has a fixed name; it goes when no new states are left
        var stateNames = SafeCombine(modFolder, StateExporter.NameFilePath(project));
        if (project.MapEdits.NewStates.Count == 0 && File.Exists(stateNames))
        {
            ExportBackup.Move(modFolder, stateNames);
            warnings.Add($"Retired {StateExporter.NameFilePath(project)} (the project has no new states); a copy is in the backup folder.");
        }

        var texts = new List<TextGroup>
        {
            CountryExporter.Texts(project, existingTags),
            CharacterExporter.Texts(project, replace: false),
            CharacterExporter.Texts(project, replace: true),
            StateExporter.Texts(project),
            FocusTexts(project),
            SpiritExporter.Texts(project),
            DecisionExporter.Texts(project),
            EventExporter.Texts(project),
            ScenarioExporter.Texts(project),
            LawExporter.Texts(project),
            BalanceExporter.Texts(project),
            TechnologyExporter.Texts(project),
            FactionExporter.Texts(project),
            EquipmentExporter.Texts(project),
        };
        texts.AddRange(IdeologyExporter.Texts(project, gameIdeologies, ideologyFiles));
        var textFiles = LocalisationExporter.BuildFiles(project, texts, warnings);
        foreach (var file in textFiles)
            Write(SafeCombine(modFolder, file.RelativePath), file.Text, file.Utf8Bom ? WithBom : NoBom);

        RetireStaleGeneratedFiles(modFolder, LocalisationExporter.PossibleFiles(project), textFiles, "no text needs it", warnings);

        if (mapExport != null)
        {
            foreach (var file in mapExport.TextFiles)
                Write(SafeCombine(modFolder, file.RelativePath), file.Text, NoBom);

            foreach (var (relative, writeTo) in mapExport.BinaryFiles)
            {
                var path = SafeCombine(modFolder, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using var buffer = new MemoryStream();
                writeTo(buffer);
                var bytes = buffer.ToArray();

                if (File.Exists(path))
                {
                    if (FilesEqual(path, bytes))
                    {
                        unchanged++;
                        continue;
                    }
                    // keep a copy of a file this tool did not write (e.g. a hand-made map)
                    if (!ReadMapManifest(modFolder).Contains(relative))
                        ExportBackup.Copy(modFolder, path);
                }

                File.WriteAllBytes(path, bytes);
                written.Add(Path.GetRelativePath(root, path).Replace('\\', '/'));
            }
        }

        RetireStaleMapFiles(modFolder, mapExport?.AllPaths.ToList() ?? new List<string>(), warnings);

        // last, because which lines it can have depends on the files that are there
        var left = new List<string>();
        var replacePaths = ImportedMod.ReplacePaths(project, modFolder, left);
        if (left.Count > 0)
            warnings.Add($"{left.Count} of the imported mod's replace_path lines were left out of the descriptor ({string.Join(", ", left.Take(5))}{(left.Count > 5 ? ", ..." : "")}): " +
                         "they make the game skip its own files there, and the imported mod's files that take their place are not all in the exported mod. Copy those files into it to get the lines back.");
        Write(Path.Combine(modFolder, "descriptor.mod"), BuildDescriptor(project, null, replacePaths), NoBom);
        Write(Path.Combine(root, project.ModId + ".mod"),
            BuildDescriptor(project, LauncherPath(root, modFolder, project.ModId), replacePaths), NoBom);

        return new ExportResult(modFolder, written, unchanged, warnings);
    }

    // The map files this exporter wrote last time are listed in the mod folder, so files that
    // are no longer needed (all map edits undone) can be retired, and a file not on the list
    // is backed up before it is first replaced.
    private const string MapManifest = "ironbuilder_map_files.txt";

    private static HashSet<string> ReadMapManifest(string modFolder)
    {
        var path = Path.Combine(modFolder, MapManifest);
        return File.Exists(path)
            ? File.ReadAllLines(path).Where(l => l.Length > 0).ToHashSet(StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);
    }

    private static void RetireStaleMapFiles(string modFolder, List<string> current, List<string> warnings)
    {
        var previous = ReadMapManifest(modFolder);
        foreach (var relative in previous.Except(current))
        {
            var file = SafeCombine(modFolder, relative);
            if (!File.Exists(file))
                continue;
            ExportBackup.Move(modFolder, file);
            warnings.Add($"Retired {relative} (the map no longer changes it); a copy is in the backup folder.");
        }

        var manifest = Path.Combine(modFolder, MapManifest);
        if (current.Count == 0)
            File.Delete(manifest);
        else
            File.WriteAllLines(manifest, current.OrderBy(p => p, StringComparer.Ordinal));
    }

    private static bool FilesEqual(string path, byte[] bytes)
    {
        var info = new FileInfo(path);
        return info.Length == bytes.Length && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes);
    }

    // A state the project no longer changes keeps its old override in the mod, which would
    // still replace the game's file. Only files carrying the generated marker are retired.
    private static void RetireStaleStateFiles(string modFolder, IReadOnlyList<ExportFile> current, List<string> warnings)
    {
        var dir = SafeCombine(modFolder, "history/states");
        if (!Directory.Exists(dir))
            return;

        var keep = current.Select(f => Path.GetFullPath(SafeCombine(modFolder, f.RelativePath))).ToHashSet(StringComparer.Ordinal);

        foreach (var file in Directory.EnumerateFiles(dir, "*.txt").ToList())
        {
            if (keep.Contains(Path.GetFullPath(file)))
                continue;

            bool generated;
            using (var reader = new StreamReader(file))
                generated = reader.ReadLine() == StateExporter.GeneratedMarker;

            if (!generated)
                continue;

            ExportBackup.Move(modFolder, file);
            warnings.Add($"Retired history/states/{Path.GetFileName(file)} (the state is back to the game's version, renamed or deleted); a copy is in the backup folder.");
        }
    }

    // A renamed or removed country leaves its old files behind, and the game would load two
    // history files for one tag. Only files this exporter generated are touched; they are
    // moved to the backup folder next to the mod (which the game never reads) rather than deleted.
    private static void RetireStaleCountryFiles(
        ModProject project, string modFolder, IReadOnlyList<ExportFile> current, List<string> warnings)
    {
        var keep = new HashSet<string>(
            current.Select(f => Path.GetFullPath(SafeCombine(modFolder, f.RelativePath))),
            StringComparer.Ordinal);

        var candidates = new List<string>();
        foreach (var dir in new[] { "common/countries", "history/countries", "history/units" })
        {
            var full = SafeCombine(modFolder, dir);
            if (!Directory.Exists(full))
                continue;

            foreach (var file in Directory.EnumerateFiles(full, "*.txt"))
            {
                using var reader = new StreamReader(file);
                if (reader.ReadLine() == CountryExporter.GeneratedMarker)
                    candidates.Add(file);
            }
        }

        // the tag list and localisation have fixed names; they go when no own countries are left
        candidates.Add(SafeCombine(modFolder, $"common/country_tags/{project.ModId}_countries.txt"));
        candidates.Add(SafeCombine(modFolder, LocalisationText.PathFor(project, "countries")));
        candidates.Add(SafeCombine(modFolder, CountryNames.FilePath(project)));

        foreach (var file in candidates.Where(f => File.Exists(f) && !keep.Contains(Path.GetFullPath(f))))
        {
            ExportBackup.Move(modFolder, file);
            warnings.Add($"Retired {Path.GetRelativePath(modFolder, file).Replace('\\', '/')} (its country was renamed or removed, or no longer needs it); a copy is in the backup folder.");
        }
    }

    // Character files of countries that no longer have characters, and the names file once
    // no characters are left. Only files carrying the generated marker are retired.
    // Fixed-name files that were not written this time. Script files are only retired when they
    // carry the generated marker; localisation is always ours.
    private static void RetireStaleGeneratedFiles(
        string modFolder, IEnumerable<string> possible, IReadOnlyList<ExportFile> current, string reason, List<string> warnings)
    {
        var keep = current.Select(f => f.RelativePath).ToHashSet(StringComparer.Ordinal);
        foreach (var relative in possible.Where(p => !keep.Contains(p)))
        {
            var file = SafeCombine(modFolder, relative);
            if (!File.Exists(file))
                continue;

            if (!relative.EndsWith(".yml", StringComparison.Ordinal))
            {
                using var reader = new StreamReader(file);
                if (reader.ReadLine() != CountryExporter.GeneratedMarker)
                    continue;
            }

            ExportBackup.Move(modFolder, file);
            warnings.Add($"Retired {relative} ({reason}); a copy is in the backup folder.");
        }
    }

    private static void RetireStaleCharacterFiles(
        ModProject project, string modFolder, IReadOnlyList<ExportFile> current, List<string> warnings)
    {
        var keep = current.Select(f => Path.GetFullPath(SafeCombine(modFolder, f.RelativePath))).ToHashSet(StringComparer.Ordinal);
        var candidates = new List<string>();

        var dir = SafeCombine(modFolder, "common/characters");
        if (Directory.Exists(dir))
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*.txt"))
            {
                using var reader = new StreamReader(file);
                if (reader.ReadLine() == CountryExporter.GeneratedMarker)
                    candidates.Add(file);
            }
        }

        candidates.Add(SafeCombine(modFolder, CharacterExporter.LocalisationPath(project)));
        candidates.Add(SafeCombine(modFolder, CharacterExporter.ReplaceLocalisationPath(project)));

        var onActions = SafeCombine(modFolder, CharacterExporter.OnActionsPath(project));
        if (File.Exists(onActions))
        {
            using var reader = new StreamReader(onActions);
            if (reader.ReadLine() == CountryExporter.GeneratedMarker)
                candidates.Add(onActions);
        }

        foreach (var file in candidates.Where(f => File.Exists(f) && !keep.Contains(Path.GetFullPath(f))))
        {
            ExportBackup.Move(modFolder, file);
            warnings.Add($"Retired {Path.GetRelativePath(modFolder, file).Replace('\\', '/')} (its characters were removed or moved); a copy is in the backup folder.");
        }
    }

    // Ideology files this exporter wrote before but not this time (e.g. the mod stopped changing
    // a base-game ideology). 00_ideologies.txt has the game's own name, so it is only retired
    // when it carries the generated marker; a hand-written copy is left alone.
    private static void RetireStaleIdeologyFiles(
        ModProject project, string modFolder, IReadOnlyList<ExportFile> current, List<string> warnings)
    {
        var keep = current.Select(f => f.RelativePath).ToHashSet(StringComparer.Ordinal);

        foreach (var relative in IdeologyExporter.PossibleFiles(project).Where(p => !keep.Contains(p)))
        {
            var file = SafeCombine(modFolder, relative);
            if (!File.Exists(file))
                continue;

            if (relative.EndsWith(IdeologyExporter.GameFileName, StringComparison.Ordinal))
            {
                using var reader = new StreamReader(file);
                if (reader.ReadLine() != CountryExporter.GeneratedMarker)
                    continue;
            }

            ExportBackup.Move(modFolder, file);
            warnings.Add($"Retired {relative} (no longer needed); a copy is in the backup folder.");
        }
    }

    private static string DefaultFocusPath(FocusTree tree) =>
        $"common/national_focus/{ModIdRules.FromName(tree.Id)}.txt";

    // the launcher accepts mod/<id> when the export folder is the game's mod folder
    private static string LauncherPath(string root, string modFolder, string modId) =>
        string.Equals(Path.GetFileName(root.TrimEnd('/', '\\')), "mod", StringComparison.OrdinalIgnoreCase)
        ? "mod/" + modId
        : modFolder.Replace('\\', '/');

    public static string BuildDescriptor(ModProject project, string? launcherPath, IEnumerable<string>? replacePaths = null)
    {
        var sb = new StringBuilder();
        sb.Append("version=").Append(Quote(project.ModVersion ?? "1.0")).Append('\n');

        if (project.Tags.Count > 0)
        {
            sb.Append("tags={\n");
            foreach (var tag in project.Tags)
                sb.Append('\t').Append(Quote(tag)).Append('\n');
            sb.Append("}\n");
        }

        sb.Append("name=").Append(Quote(project.Name)).Append('\n');
        sb.Append("supported_version=").Append(Quote(project.GameVersion)).Append('\n');

        foreach (var path in replacePaths ?? Array.Empty<string>())
            sb.Append("replace_path=").Append(Quote(path)).Append('\n');

        if (launcherPath != null)
            sb.Append("path=").Append(Quote(launcherPath)).Append('\n');

        return sb.ToString();
    }

    private static string Quote(string text) => "\"" + text.Replace("\"", "'") + "\"";

    private static TextGroup FocusTexts(ModProject project) => new("focuses", false,
        project.FocusTrees.SelectMany(t => t.Focuses, (t, f) => ModTexts.Of(t, f)).SelectMany(x => x).ToList());

    // a project file is untrusted input. stored path must never lead outside the mod folder.
    private static string SafeCombine(string folder, string relative)
    {
        var full = Path.GetFullPath(Path.Combine(folder, relative.Replace('/', Path.DirectorySeparatorChar)));
        var prefix = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

        if (!full.StartsWith(prefix, StringComparison.Ordinal))
            throw new InvalidDataException($"The path '{relative}' points outside the mod folder.");
        
        return full;
    }
}