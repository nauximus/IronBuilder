using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// Reads a mod's own technologies, and the changes it makes to the game's.
public static class TechnologyImporter
{
    // the game's technology files, to tell them from a mod's own when there is no install to look at
    private static readonly HashSet<string> GameFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "air_techs.txt", "armor.txt", "artillery.txt", "bba_air_techs.txt", "electronic_mechanical_engineering.txt", "industry.txt", "infantry.txt",
        "MTG_naval.txt", "MTG_naval_Support.txt", "naval.txt", "NSB_armor.txt", "special_projects_tech.txt", "support.txt",
    };

    public static void Import(string folder, ModProject project, string? gameInstall, List<string> warnings)
    {
        var dir = Path.Combine(folder, GameTechnologies.Folder);
        if (!Directory.Exists(dir))
            return;

        var game = GameTechnologies.For(gameInstall ?? "");
        var sprites = new Lazy<IReadOnlyDictionary<string, string>>(() => GameSprites.ReadFresh(folder));
        foreach (var file in Directory.EnumerateFiles(dir, "*.txt").OrderBy(f => f, StringComparer.Ordinal))
        {
            var name = $"{GameTechnologies.Folder}/{Path.GetFileName(file)}";
            if (GameTechnologies.TryRead(file) is not { } text || GameTechnologies.ReadFile(text) is not { } found)
            {
                warnings.Add($"{name} could not be read, so its technologies were not imported.");
                continue;
            }
            if (!game.IsKnown && GameFiles.Contains(Path.GetFileName(file)))
            {
                warnings.Add($"{name} replaces a file of the game's. The game's own files were not found to compare it with, so it was not imported.");
                continue;
            }

            foreach (var tech in found.Where(t => GameLists.IsScriptId(t.Id) && project.Technologies.All(x => x.Id != t.Id)))
            {
                if (game.All.TryGetValue(tech.Id, out var original))
                {
                    if (Same(tech, original))
                        continue;
                    tech.IsGame = true;
                }
                else
                    ReadIcon(tech, folder, sprites.Value, gameInstall);
                project.Technologies.Add(tech);
            }
        }
    }

    private static bool Same(Technology a, Technology b) => PdxWriter.Write(a.Build()) == PdxWriter.Write(b.Build());

    private static void ReadIcon(Technology tech, string folder, IReadOnlyDictionary<string, string> sprites, string? gameInstall)
    {
        if (!sprites.TryGetValue(TechnologyExporter.SpriteOf(tech), out var texture))
            return;
        var file = Path.GetFullPath(Path.Combine(folder, texture.Replace('\\', '/')));
        if (File.Exists(file) && SpiritPictures.Extensions.Contains(Path.GetExtension(file).ToLowerInvariant()))
            tech.Image = file;
        // a picture of the game's
        else if (GameSprites.All(gameInstall).FirstOrDefault(s => s.Value.Equals(texture, StringComparison.OrdinalIgnoreCase)).Key is { } sprite)
            tech.Body.Add(tech.PictureKey, sprite);
    }
}
