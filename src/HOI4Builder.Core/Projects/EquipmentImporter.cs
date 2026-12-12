using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// Reads a mod's own equipment, the changes it makes to the game's, and the designs its countries
// start with.
public static class EquipmentImporter
{
    public static void Import(string folder, ModProject project, string? gameInstall, List<string> warnings)
    {
        var dir = Path.Combine(folder, EquipmentExporter.Folder);
        if (!Directory.Exists(dir))
            return;

        var game = GameForces.Of(gameInstall ?? "");
        if (!game.HasEquipment)
            warnings.Add("The game's equipment files were not found, so all of the mod's equipment was imported as its own.");
        var sprites = new Lazy<IReadOnlyDictionary<string, string>>(() => GameSprites.ReadFresh(folder));
        foreach (var file in Directory.EnumerateFiles(dir, "*.txt").OrderBy(f => f, StringComparer.Ordinal))
        {
            var name = $"{EquipmentExporter.Folder}/{Path.GetFileName(file)}";
            PdxBlock root;
            try
            {
                root = PdxParser.ParseFile(file);
            }
            catch (Exception ex) when (ex is PdxParseException or IOException or UnauthorizedAccessException)
            {
                warnings.Add($"{name} could not be read, so its equipment was not imported: {ex.Message}");
                continue;
            }

            if (root.Entries.Any(e => e.Key is not "equipments"))
                warnings.Add($"{name} has more than equipment blocks (such as duplicate_archetypes); only the equipment was imported.");

            foreach (var entry in root.FindAll("equipments").Select(e => e.Value).OfType<PdxBlock>().SelectMany(b => b.Entries))
            {
                if (entry is not { Key: { } id, Value: PdxBlock body } || !GameLists.IsScriptId(id) || project.Equipment.Any(e => e.Id == id))
                    continue;
                var item = EquipmentType.Read(id, body);
                if (game.Equipment(id) is { } original)
                {
                    if (PdxWriter.Write(original.Body) == PdxWriter.Write(body))
                        continue;
                    if (original.File is null)
                    {
                        warnings.Add($"{name} changes {id}, a copy the game makes of another airframe; that change was not imported.");
                        continue;
                    }
                    item.IsGame = true;
                }
                ReadPicture(item, folder, sprites.Value);
                project.Equipment.Add(item);
            }
        }
    }

    // a picture of the mod's own becomes an image file of this computer's
    private static void ReadPicture(EquipmentType item, string folder, IReadOnlyDictionary<string, string> sprites)
    {
        var picture = ItemScript.GetField(item, item.PictureKey);
        if (!sprites.TryGetValue($"GFX_{(picture.Length > 0 ? picture : item.Id)}_medium", out var texture))
            return;
        var file = Path.GetFullPath(Path.Combine(folder, texture.Replace('\\', '/')));
        if (!File.Exists(file) || !SpiritPictures.Extensions.Contains(Path.GetExtension(file).ToLowerInvariant()))
            return;
        item.Image = file;
        if (picture.Length > 0)
            ItemScript.SetField(item, item.PictureKey, "", "").Do();
    }

    // Takes the designs out of a country's history entries: create_equipment_variant blocks, alone
    // or in an if that only checks a DLC.
    public static void ReadVariants(Country country, PdxBlock history)
    {
        for (int i = 0; i < history.Entries.Count; i++)
        {
            var entry = history.Entries[i];
            if (entry.Operator != PdxOperator.Equal || entry.Value is not PdxBlock block)
                continue;
            if (entry.Key == "create_equipment_variant")
            {
                if (EquipmentVariant.Read(block) is { } variant)
                {
                    country.Variants.Add(variant);
                    history.Entries.RemoveAt(i--);
                }
            }
            else if (entry.Key == "if" && IsDlcCheck(block.GetBlock("limit"))
                     && !entry.LeadingComments.Any(c => ("#" + c).Contains(ForcesExporter.DesignNote.TrimStart('#').Trim(), StringComparison.Ordinal))
                     && block.Entries.All(e => e.Key == "limit" || e is { Key: "create_equipment_variant", Value: PdxBlock })
                     && block.Entries.Count > 1)
            {
                var variants = block.FindAll("create_equipment_variant").Select(e => EquipmentVariant.Read((PdxBlock)e.Value)).ToList();
                if (variants.Any(v => v is null))
                    continue;
                country.Variants.AddRange(variants!);
                history.Entries.RemoveAt(i--);
            }
        }
    }

    // limit = { has_dlc = "..." }, or NOT = { has_dlc = "..." }
    private static bool IsDlcCheck(PdxBlock? limit) =>
        limit is { Entries.Count: 1 } && limit.Entries[0] switch
        {
            { Key: "has_dlc", Value: PdxScalar } => true,
            { Key: "NOT" or "not", Value: PdxBlock { Entries.Count: 1 } not } => not.Entries[0] is { Key: "has_dlc", Value: PdxScalar },
            _ => false,
        };
}
