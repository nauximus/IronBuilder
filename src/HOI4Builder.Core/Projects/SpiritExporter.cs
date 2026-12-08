using System.Globalization;
using System.Text;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// Writes the project's national spirits:
//   common/ideas/<mod>_ideas.txt                    ideas = { country = { <id> = { ... } } }
//   localisation/english/<mod>_ideas_l_english.yml  <id> and <id>_desc
//   interface/<mod>_ideas.gfx                       GFX_idea_<id> for pictures chosen on this computer,
//                                                   copied to gfx/interface/ideas/<mod>/<id>.<ext>
//   common/on_actions/<mod>_spirits.txt             add_ideas for base-game countries at game start
// The mod's own countries get add_ideas in their history file (CountryExporter).
public static class SpiritExporter
{
    public static string IdeasPath(ModProject project) => $"common/ideas/{project.ModId}_ideas.txt";
    public static string LocalisationPath(ModProject project) => $"localisation/english/{project.ModId}_ideas_l_english.yml";
    public static string GfxPath(ModProject project) => $"interface/{project.ModId}_ideas.gfx";
    public static string OnActionsPath(ModProject project) => $"common/on_actions/{project.ModId}_spirits.txt";

    public static string PictureTarget(ModProject project, NationalSpirit spirit) =>
        $"gfx/interface/ideas/{project.ModId}/{spirit.Id}{Path.GetExtension(spirit.Picture.Trim()).ToLowerInvariant()}";

    public static IEnumerable<string> PossibleFiles(ModProject project) => new[]
    {
        IdeasPath(project), LocalisationPath(project), GfxPath(project), OnActionsPath(project),
    };

    // the spirits that are written: a usable id, the first of any duplicates, and not an id the game already has
    public static List<NationalSpirit> Exportable(ModProject project) =>
        project.Spirits
            .Where(s => GameLists.IsScriptId(s.Id))
            .GroupBy(s => s.Id)
            .Select(g => g.First())
            .Where(s => !GameSpirits.HasIdea(project.GameInstallFolder, s.Id))
            .ToList();

    // the ids a country starts with that can be written: the project's exported spirits and the game's ideas
    public static List<string> StartingIds(ModProject project, Country country)
    {
        var own = Exportable(project).Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        return country.StartingSpirits
            .Where(id => own.Contains(id) || GameSpirits.HasIdea(project.GameInstallFolder, id))
            .Distinct()
            .ToList();
    }

    public static IReadOnlyList<ExportFile> BuildFiles(ModProject project, IReadOnlySet<string> existingTags, List<string> warnings)
    {
        var files = new List<ExportFile>();
        var spirits = Exportable(project);

        foreach (var clash in project.Spirits.Where(s => GameLists.IsScriptId(s.Id)
                     && GameSpirits.HasIdea(project.GameInstallFolder, s.Id)).Select(s => s.Id).Distinct())
        {
            warnings.Add($"The national spirit {clash} was not exported: the game already has an idea with that id, " +
                         "and a second definition would clash. Give it another id.");
        }

        foreach (var country in project.Countries)
        {
            var written = StartingIds(project, country);
            var unknown = country.StartingSpirits.Where(id => !written.Contains(id)).Distinct().ToList();
            if (unknown.Count > 0)
                warnings.Add($"{country.Tag} starts with {string.Join(", ", unknown)}, which neither the project nor the game defines; left out of add_ideas.");
        }

        if (spirits.Count > 0)
        {
            files.Add(new ExportFile(IdeasPath(project), BuildIdeas(spirits, project, warnings), false));
            if (BuildLocalisation(spirits) is { } loc)
                files.Add(new ExportFile(LocalisationPath(project), loc, true));
            if (BuildGfx(project, spirits) is { } gfx)
                files.Add(new ExportFile(GfxPath(project), gfx, false));
        }

        if (BuildOnActions(project, existingTags) is { } onActions)
            files.Add(new ExportFile(OnActionsPath(project), onActions, false));

        return files;
    }

    // pictures chosen on this computer; a missing file is reported and the spirit keeps no picture
    public static IReadOnlyList<ExportCopy> PictureCopies(ModProject project, List<string> warnings)
    {
        var copies = new List<ExportCopy>();
        foreach (var s in Exportable(project).Where(s => s.HasLocalPicture))
        {
            var file = s.Picture.Trim();
            if (!File.Exists(file))
                warnings.Add($"The picture of {s.Id} was not found ({file}), so the spirit shows the game's placeholder.");
            else if (!SpiritPictures.Extensions.Contains(Path.GetExtension(file).ToLowerInvariant()))
                warnings.Add($"The picture of {s.Id} is not a .dds, .png or .tga file, which the game can't show; it was left out.");
            else
                copies.Add(new ExportCopy(file, PictureTarget(project, s)));
        }
        return copies;
    }

    private static bool PictureIsCopied(NationalSpirit s) =>
        s.HasLocalPicture && File.Exists(s.Picture.Trim())
        && SpiritPictures.Extensions.Contains(Path.GetExtension(s.Picture.Trim()).ToLowerInvariant());

    // the idea block, as export writes it; also shown on the page
    public static string Preview(ModProject project, NationalSpirit spirit) =>
        BuildIdea(spirit, new List<string>()).TrimEnd('\n');

    private static string BuildIdeas(IEnumerable<NationalSpirit> spirits, ModProject project, List<string> warnings)
    {
        var sb = new StringBuilder();
        sb.Append(CountryExporter.GeneratedMarker).Append('\n');
        sb.Append("ideas = {\n\tcountry = {\n");
        foreach (var s in spirits)
            sb.Append(BuildIdea(s, warnings));
        sb.Append("\t}\n}\n");
        return sb.ToString();
    }

    private static string BuildIdea(NationalSpirit s, List<string> warnings)
    {
        var sb = new StringBuilder();
        sb.Append($"\t\t{s.Id} = {{\n");

        // a local picture is registered as GFX_idea_<id>, so picture = <id>
        if (s.HasLocalPicture)
        {
            if (PictureIsCopied(s))
                sb.Append($"\t\t\tpicture = {s.Id}\n");
        }
        else if (!string.IsNullOrWhiteSpace(s.Picture))
            sb.Append($"\t\t\tpicture = {SpiritPictures.SpriteKey(s.Picture)}\n");

        if (ScriptOrNull(s.AllowedScript, $"The allowed script of {s.Id}", warnings) is { } allowed)
            WriteBlock(sb, "allowed", allowed);

        if (s.RemovalCost is { } cost)
            sb.Append($"\t\t\tremoval_cost = {Number(cost)}\n");

        var modifiers = s.Modifiers.Where(m => !string.IsNullOrWhiteSpace(m.Key)).ToList();
        var bad = modifiers.Where(m => !m.HasNumber).ToList();
        foreach (var m in bad)
            warnings.Add($"The modifier {m.Key} of {s.Id} was left out: '{m.Value}' is not a number.");
        var good = modifiers.Except(bad).ToList();
        if (good.Count > 0)
        {
            sb.Append("\t\t\tmodifier = {\n");
            foreach (var m in good)
            {
                m.TryGetNumber(out var v);
                sb.Append($"\t\t\t\t{m.Key.Trim()} = {Number(v)}\n");
            }
            sb.Append("\t\t\t}\n");
        }

        if (ScriptOrNull(s.ExtraScript, $"The advanced script of {s.Id}", warnings) is { } extra)
        {
            foreach (var line in extra.Replace("\r\n", "\n").Split('\n'))
                if (line.Trim().Length > 0)
                    sb.Append("\t\t\t").Append(line.TrimEnd()).Append('\n');
        }

        sb.Append("\t\t}\n");
        return sb.ToString();
    }

    private static string? BuildLocalisation(IEnumerable<NationalSpirit> spirits)
    {
        var lines = new List<string> { "l_english:" };
        foreach (var s in spirits)
        {
            if (!Blank(s.Name))
                lines.Add($" {s.Id}:0 \"{Loc(s.Name)}\"");
            if (!Blank(s.Description))
                lines.Add($" {s.Id}_desc:0 \"{Loc(s.Description)}\"");
        }
        return lines.Count == 1 ? null : string.Join("\n", lines) + "\n";
    }

    private static string? BuildGfx(ModProject project, IEnumerable<NationalSpirit> spirits)
    {
        var withPictures = spirits.Where(PictureIsCopied).ToList();
        if (withPictures.Count == 0)
            return null;

        var sb = new StringBuilder();
        sb.Append(CountryExporter.GeneratedMarker).Append('\n');
        sb.Append("spriteTypes = {\n");
        foreach (var s in withPictures)
        {
            sb.Append("\tspriteType = {\n");
            sb.Append($"\t\tname = \"GFX_idea_{s.Id}\"\n");
            sb.Append($"\t\ttexturefile = \"{PictureTarget(project, s)}\"\n");
            sb.Append("\t}\n");
        }
        sb.Append("}\n");
        return sb.ToString();
    }

    // base-game countries keep their own history file, so their starting spirits are added when the game starts
    private static string? BuildOnActions(ModProject project, IReadOnlySet<string> existingTags)
    {
        var byTag = project.Countries
            .Where(c => existingTags.Contains(c.Tag))
            .Select(c => (c.Tag, Ids: StartingIds(project, c)))
            .Where(x => x.Ids.Count > 0)
            .GroupBy(x => x.Tag).Select(g => g.First())
            .OrderBy(x => x.Tag, StringComparer.Ordinal)
            .ToList();
        if (byTag.Count == 0)
            return null;

        var sb = new StringBuilder();
        sb.Append(CountryExporter.GeneratedMarker).Append('\n');
        sb.Append("on_actions = {\n\ton_startup = {\n\t\teffect = {\n");
        foreach (var (tag, ids) in byTag)
            sb.Append($"\t\t\t{tag} = {{\n\t\t\t\tadd_ideas = {{ {string.Join(" ", ids)} }}\n\t\t\t}}\n");
        sb.Append("\t\t}\n\t}\n}\n");
        return sb.ToString();
    }

    private static void WriteBlock(StringBuilder sb, string key, string script)
    {
        sb.Append($"\t\t\t{key} = {{\n");
        foreach (var line in script.Replace("\r\n", "\n").Split('\n'))
            if (line.Trim().Length > 0)
                sb.Append("\t\t\t\t").Append(line.TrimEnd()).Append('\n');
        sb.Append("\t\t\t}\n");
    }

    private static string? ScriptOrNull(string script, string what, List<string> warnings)
    {
        if (Blank(script))
            return null;
        if (PdxParser.TryParse(script, out _, out var error))
            return script.Trim();
        warnings.Add($"{what} was left out because it does not parse: {error.Message}");
        return null;
    }

    private static string Number(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    private static bool Blank(string? text) => string.IsNullOrWhiteSpace(text);

    private static string Loc(string text) =>
        text.Trim().Replace("\r\n", "\n").Replace("\n", "\\n").Replace("\"", "\\\"");
}
