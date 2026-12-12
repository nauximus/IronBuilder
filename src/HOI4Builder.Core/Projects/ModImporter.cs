using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

public sealed record ImportResult(ModProject Project, IReadOnlyList<string> Warnings);

public static class ModImporter
{
    // gameInstall: the game's folder, to tell what the mod changes of it
    public static ImportResult ImportFolder(string folder, string? gameInstall = null)
    {
        if (!Directory.Exists(folder))
            throw new DirectoryNotFoundException($"The folder '{folder}' does not exist." );
        
        var warnings = new List<string>();
        string folderName = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));

        ModDescriptor? descriptor = null;
        var descriptorPath = Path.Combine(folder, "descriptor.mod");

        if (File.Exists(descriptorPath))
        {
            try
            {
                descriptor = ModDescriptor.Parse(File.ReadAllText(descriptorPath));
            }
            catch (PdxParseException ex)
            {
                warnings.Add($"descriptor.mod could not be read: {ex.Message}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                warnings.Add($"descriptor.mod could not be read: {ex.Message}");
            }
        }
        else
        {
            warnings.Add("No descriptor.mod was found, so the folder name is used as the mod name.");
        }

        var descriptorName = descriptor?.Name;

        var project = new ModProject
        {
            Name = string.IsNullOrWhiteSpace(descriptorName) ? folderName : descriptorName,
            ModId = ModIdRules.FromName(folderName),
            GameVersion = descriptor?.SupportedVersion ?? ModProject.DefaultGameVersion,
            ModVersion = descriptor?.Version,
            ImportFromFolder = folder,
        };

        if (descriptor != null)
        {
            project.Tags.AddRange(descriptor.Tags);

            // hiding the game's scenarios is a setting of the project's own
            project.ReplacePaths.AddRange(descriptor.ReplacePaths.Distinct()
                .Where(p => p != ScenarioExporter.BookmarkFolder && ImportedMod.IsValidPath(p)));
        }
        
        CountryImporter.Import(folder, project, warnings);
        ImportFocusFiles(folder, project, warnings);
        project.EnsureCountriesForTrees();
        var scenarioKeys = ScenarioImporter.Import(folder, project, descriptor?.ReplacePaths.Contains(ScenarioExporter.BookmarkFolder) == true, warnings);
        LawImporter.Import(folder, project, warnings);
        TechnologyImporter.Import(folder, project, gameInstall, warnings);
        EquipmentImporter.Import(folder, project, gameInstall, warnings);
        BalanceImporter.Import(folder, project, warnings);
        FactionImporter.Import(folder, project, warnings);
        LocalisationImporter.Import(folder, project, warnings);
        ScenarioImporter.MoveTexts(project, scenarioKeys);

        return new ImportResult(project, warnings);
    }

    private static void ImportFocusFiles(string folder, ModProject project, List<string> warnings)
    {
        var focusDir = Path.Combine(folder, "common", "national_focus");
        if (!Directory.Exists(focusDir))
            return;
        
        var files = Directory.GetFiles(focusDir, "*.txt").OrderBy(f => f, StringComparer.Ordinal);

        foreach (var file in files)
        {
            string relative = Path.GetRelativePath(folder, file).Replace('\\', '/');

            try
            {
                var root = PdxParser.Parse(File.ReadAllText(file));

                foreach (var tree in FocusTreeMapper.ReadTrees(root))
                {
                    tree.SourceFile = relative;
                    project.FocusTrees.Add(tree);
                }

                var skipped = root.Entries
                    .Where(e => e.Key is not null and not "focus_tree")
                    .Select(e => e.Key!)
                    .ToList();
                
                if (skipped.Count > 0)
                {
                    project.ProtectedFiles.Add(relative);
                    warnings.Add(
                        $"{relative}: {skipped.Count} top-level entries other than focus_tree" +
                        $"({string.Join(", ", skipped.Distinct())}) were not imported.");
                }
            }
            catch (PdxParseException ex)
            {
                warnings.Add($"{relative}: {ex.Message}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                warnings.Add($"{relative}: could not be read ({ex.Message})");
            }
        }
    }
}