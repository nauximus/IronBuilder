using System.Text;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// Writes the project's equipment:
//   common/units/equipment/<mod>_equipment.txt          the mod's own types and archetypes
//   common/units/equipment/<a file of the game's>       the whole file, with the game equipment the project changes
//   interface/<mod>_equipment.gfx                       GFX_<id>_medium, for pictures chosen on this computer
//   localisation/english/<mod>_equipment_l_english.yml  <id>, <id>_short and <id>_desc
// and, in each exported country's history file, the designs it starts with.
public static class EquipmentExporter
{
    public const string Folder = "common/units/equipment";

    public static string FilePath(ModProject project) => $"{Folder}/{project.ModId}_equipment.txt";
    public static string LocalisationPath(ModProject project) => LocalisationText.PathFor(project, "equipment");
    public static string GfxPath(ModProject project) => $"interface/{project.ModId}_equipment.gfx";
    public static string SpriteOf(EquipmentType item) => $"GFX_{item.Id}_medium";

    // only those carrying the generated marker are ever retired
    public static IEnumerable<string> PossibleFiles(ModProject project) =>
        new[] { FilePath(project), LocalisationPath(project), GfxPath(project) }.Concat(GameForces.Base(project).EquipmentFilePaths).Distinct();

    // why an equipment type is not exported, or null
    public static string? Problem(ModProject project, EquipmentType item)
    {
        if (!GameLists.IsScriptId(item.Id))
            return $"The equipment id '{item.Id}' should use only letters, digits, underscores, dots and dashes; it is not exported.";
        if (project.Equipment.First(e => e.Id == item.Id) != item)
            return $"The equipment id {item.Id} is used more than once; only the first is exported.";
        var game = GameForces.Base(project);
        if (item.IsGame)
            return game.Equipment(item.Id) is { File: not null } ? null
                : game.IsEquipment(item.Id) ? $"{item.Id} is a copy the game makes of another airframe, so the change to it is not exported. Change the airframe it copies."
                : game.HasEquipment ? $"The game has no equipment {item.Id}, so the change to it is not exported."
                : $"The game's files were not found, so the change to its equipment {item.Id} is not exported.";
        return game.IsEquipment(item.Id) ? $"The game already has equipment {item.Id}, so the one with that id is not exported. Give it another id." : null;
    }

    private static List<EquipmentType> Exportable(ModProject project, bool isGame) =>
        project.Equipment.Where(e => e.IsGame == isGame && Problem(project, e) is null).ToList();

    public static TextGroup Texts(ModProject project)
    {
        var game = GameForces.Base(project);
        return new("equipment", false, Exportable(project, false).SelectMany(e => ModTexts.Of(e))
            .Concat(Exportable(project, true).SelectMany(e => ModTexts.Of(e, game.NameOf))).ToList());
    }

    public static IReadOnlyList<ExportFile> BuildFiles(ModProject project, List<string> warnings)
    {
        var files = new List<ExportFile>();
        if (project.Equipment.Count == 0)
            return files;

        warnings.AddRange(project.Equipment.Select(e => Problem(project, e)).OfType<string>());
        var own = Exportable(project, false);
        var changed = Exportable(project, true);
        warnings.AddRange(own.Concat(changed).Select(ItemExport.ImageProblem).OfType<string>());

        if (own.Count > 0)
            files.Add(new ExportFile(FilePath(project), ItemExport.Document(BuildFile(own)), false));
        if (LocalisationText.English(Texts(project).Texts) is { } localisation)
            files.Add(new ExportFile(LocalisationPath(project), localisation, true));
        if (ItemExport.Gfx(own.Concat(changed).Where(ItemExport.HasImage).Select(e => (SpriteOf(e), ImageTarget(project, e)))) is { } gfx)
            files.Add(new ExportFile(GfxPath(project), gfx, false));

        var game = GameForces.Base(project);
        foreach (var group in changed.GroupBy(e => game.Equipment(e.Id)!.File!))
        {
            var path = group.Key;
            if (Original(project, path, out var handMade) is not { } text)
                continue;
            if (handMade)
            {
                warnings.Add($"The mod has its own {path}, which is kept as it is, so changes to the game's equipment in it are not exported ({string.Join(", ", group.Select(e => e.Id))}).");
                continue;
            }
            // an imported mod's own equipment moves to the mod's own file
            var blocks = own.ToDictionary(e => e.Id, _ => (PdxBlock?)null, StringComparer.Ordinal);
            foreach (var e in group)
                blocks[e.Id] = Script(e);
            files.Add(new ExportFile(path, CountryExporter.GeneratedMarker + "\n" + TechnologyText.Replace(text, blocks, "equipments"), false));
            warnings.Add($"{path} is written whole, with {string.Join(", ", group.Select(e => e.Id))} changed. Other mods that change that file clash with this one.");
        }
        return files;
    }

    // A file of the game's to change: one the mod folder has that this tool didn't write, else the
    // imported mod's, else the game's.
    private static string? Original(ModProject project, string path, out bool handMade)
    {
        string? Read(string? folder) => string.IsNullOrWhiteSpace(folder) ? null
            : GameTechnologies.TryRead(Path.Combine(folder, path)) is { } text
              && !text.StartsWith(CountryExporter.GeneratedMarker, StringComparison.Ordinal) ? text : null;

        var own = string.IsNullOrWhiteSpace(project.ExportFolder) ? null : Read(Path.Combine(project.ExportFolder, project.ModId));
        handMade = own != null;
        return own ?? Read(project.ImportFromFolder) ?? Read(project.GameInstallFolder);
    }

    public static IEnumerable<ExportCopy> PictureCopies(ModProject project) =>
        Exportable(project, false).Concat(Exportable(project, true)).Where(ItemExport.HasImage)
            .Select(e => new ExportCopy(e.Image, ImageTarget(project, e))).ToList();

    private static string ImageTarget(ModProject project, EquipmentType item) =>
        $"gfx/interface/equipment/{project.ModId}/{item.Id}{Path.GetExtension(item.Image).ToLowerInvariant()}";

    private static PdxBlock BuildFile(IEnumerable<EquipmentType> items)
    {
        var root = new PdxBlock();
        var block = root.AddBlock("equipments");
        foreach (var item in items)
            block.Entries.Add(new PdxEntry(item.Id, Script(item)));
        return root;
    }

    // the block; a picture chosen on this computer is the sprite GFX_<id>_medium, which picture = <id> names
    private static PdxBlock Script(EquipmentType item)
    {
        var block = new PdxBlock();
        if (ItemExport.HasImage(item))
            block.Add(item.PictureKey, item.Id);
        block.Entries.AddRange(item.Body.Entries.Where(e => !ItemExport.HasImage(item) || e.Key != item.PictureKey));
        block.DanglingComments.AddRange(item.Body.DanglingComments);
        return block;
    }

    // as export writes it; also shown on the page
    public static string Preview(EquipmentType item) => ItemExport.Single(item.Id, Script(item));

    // ---------------- Variants ----------------

    // why a variant is left out, or null
    public static string? VariantProblem(ModProject project, Country country, EquipmentVariant variant)
    {
        if (variant.Name.Trim().Length == 0)
            return $"A design of {country.Tag}'s for {(variant.Type.Length > 0 ? variant.Type : "no equipment")} has no name, so it is left out.";
        if (!ProjectEquipment.Exists(project, variant.Type) && GameForces.Base(project).HasEquipment)
            return $"{country.Tag}'s design {variant.Name} is of {(variant.Type.Length > 0 ? variant.Type : "no equipment")}, which the game doesn't have, so it is left out.";
        if (ProjectEquipment.IsRepeat(country, variant))
            return $"{country.Tag} has two designs named {variant.Name} of {variant.Type}; only the first is exported.";
        if (variant.Script.Trim().Length > 0 && !PdxParser.TryParse(variant.Script, out _, out var error))
            return $"The script of {country.Tag}'s design {variant.Name} does not parse, so it is left out: {error.Message}";
        return null;
    }

    // The history lines that make the country's designs; empty without any.
    public static string History(ModProject project, Country country, List<string>? warnings = null)
    {
        if (country.Variants.Count == 0)
            return "";
        var written = new List<(EquipmentVariant Variant, (string Dlc, bool Without)? When)>();
        foreach (var v in country.Variants)
        {
            if (VariantProblem(project, country, v) is { } problem)
                warnings?.Add(problem);
            else
                written.Add((v, ProjectEquipment.VariantCondition(project, v.Type)));
        }

        var sb = new StringBuilder();
        foreach (var group in written.GroupBy(w => w.When).OrderBy(g => g.Key is null ? 0 : g.Key.Value.Without ? 2 : 1))
        {
            var depth = 0;
            if (group.Key is { } when)
            {
                sb.Append(when.Without
                    ? $"if = {{\n\tlimit = {{ NOT = {{ has_dlc = \"{when.Dlc}\" }} }}\n"
                    : $"if = {{\n\tlimit = {{ has_dlc = \"{when.Dlc}\" }}\n");
                depth = 1;
            }
            foreach (var (v, _) in group)
            {
                var root = new PdxBlock();
                root.Entries.Add(new PdxEntry("create_equipment_variant", v.Build()));
                foreach (var line in PdxWriter.Write(root).TrimEnd('\n').Split('\n'))
                    sb.Append('\t', line.Length == 0 ? 0 : depth).Append(line).Append('\n');
            }
            if (depth > 0)
                sb.Append("}\n");
        }
        return sb.ToString();
    }
}
