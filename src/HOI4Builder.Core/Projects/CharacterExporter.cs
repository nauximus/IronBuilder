using System.Globalization;
using System.Text;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// Builds the game files for the project's characters:
//   common/characters/<TAG>.txt                          one file per country
//   localisation/english/<mod>_characters_l_english.yml  their names
//   common/on_actions/<mod>_characters.txt               recruits base-game countries' characters
//   gfx/leaders/<TAG>/<id>_<kind>.<ext>                  portrait images chosen on this computer
// A mod country's history file recruits its characters (CountryExporter adds recruit_character
// lines). For a country that already exists in the game the file is named <TAG>_<mod>.txt, so it
// sits beside the game's own <TAG>.txt instead of replacing every character in it, and its
// characters are recruited by an on_startup on-action, since its history file is not rewritten.
// Characters imported from the game go back into a file with the game's name (ENG.txt), which
// replaces the game's file, so every character of that file has to be in the project; a name
// changed there is written to a localisation "replace" file, which wins over the game's text.
public static class CharacterExporter
{
    public static string LocalisationPath(ModProject project) =>
        $"localisation/english/{project.ModId}_characters_l_english.yml";

    // renamed characters imported from the game: their name keys already exist in the game
    public static string ReplaceLocalisationPath(ModProject project) =>
        $"localisation/english/replace/{project.ModId}_characters_l_english.yml";

    // characters that export writes: a usable id and owner, and at least one role
    public static string OnActionsPath(ModProject project) =>
        $"common/on_actions/{project.ModId}_characters.txt";

    public static readonly IReadOnlyList<string> PortraitExtensions = new[] { ".dds", ".png", ".tga" };

    // a portrait that names a file on this computer (copied on export) rather than a sprite or mod path
    public static bool IsLocalFile(string? portrait) =>
        !string.IsNullOrWhiteSpace(portrait) && Path.IsPathRooted(portrait.Trim());

    // where export puts a portrait chosen on this computer, e.g. gfx/leaders/TST/TST_john_civilian_large.dds
    public static string PortraitTarget(Character c, string kind, string localFile) =>
        $"gfx/leaders/{c.CountryTag}/{c.Id}_{kind}{Path.GetExtension(localFile.Trim()).ToLowerInvariant()}";

    // a game character may have its roles only inside instance blocks (kept as script), and has
    // to stay in the file that replaces the game's anyway
    public static bool IsExportable(Character c) =>
        c.HasUsableId && CountryTagRules.Validate(c.CountryTag) is null && (c.HasAnyRole || c.IsFromGame);

    public static IEnumerable<Character> ExportableOf(ModProject project, string tag) =>
        project.Characters
            .Where(c => c.CountryTag == tag && IsExportable(c))
            .GroupBy(c => c.Id).Select(g => g.First());   // health check reports duplicates

    public static string FileNameFor(ModProject project, string tag, IReadOnlySet<string> existingTags) =>
        existingTags.Contains(tag) ? $"{tag}_{project.ModId}.txt" : $"{tag}.txt";

    // the file one character is written to
    public static string FileNameFor(ModProject project, Character c, IReadOnlySet<string> existingTags) =>
        c.IsFromGame ? c.GameFile : FileNameFor(project, c.CountryTag, existingTags);

    public static IReadOnlyList<ExportFile> BuildFiles(
        ModProject project, IReadOnlySet<string> existingTags, List<string> warnings)
    {
        var files = new List<ExportFile>();

        var skipped = project.Characters.Where(c => !IsExportable(c)).Select(c => c.Id).ToList();
        if (skipped.Count > 0)
        {
            warnings.Add($"{skipped.Count} character(s) were not exported because they have no role, " +
                         $"no valid id or no owner country: {string.Join(", ", skipped.Take(5))}{(skipped.Count > 5 ? ", ..." : "")}.");
        }

        var byFile = project.Characters.Where(IsExportable)
            .GroupBy(c => c.Id).Select(g => g.First())   // health check reports duplicates
            .GroupBy(c => FileNameFor(project, c, existingTags))
            .OrderBy(g => g.Key, StringComparer.Ordinal);

        foreach (var file in byFile)
        {
            files.Add(new ExportFile(
                $"common/characters/{file.Key}",
                BuildCharacterFile(file, warnings),
                false));
        }

        if (BuildOnActions(project, existingTags) is { } onActions)
            files.Add(new ExportFile(OnActionsPath(project), onActions, false));

        var loc = BuildLocalisation(project, replace: false);
        if (loc != null)
            files.Add(new ExportFile(LocalisationPath(project), loc, true));

        var replaceLoc = BuildLocalisation(project, replace: true);
        if (replaceLoc != null)
            files.Add(new ExportFile(ReplaceLocalisationPath(project), replaceLoc, true));

        return files;
    }

    // Base-game countries keep their own history file, so their characters are recruited when
    // the game starts instead.
    private static string? BuildOnActions(ModProject project, IReadOnlySet<string> existingTags)
    {
        var byTag = project.Characters.Where(IsExportable).Select(c => c.CountryTag)
            .Where(existingTags.Contains).Distinct().OrderBy(t => t, StringComparer.Ordinal)
            .Select(tag => (tag, ids: RecruitIds(project, tag).ToList()))
            .Where(x => x.ids.Count > 0)
            .ToList();
        if (byTag.Count == 0)
            return null;

        var sb = new StringBuilder();
        sb.Append(CountryExporter.GeneratedMarker).Append('\n');
        sb.Append("on_actions = {\n\ton_startup = {\n\t\teffect = {\n");
        foreach (var (tag, ids) in byTag)
        {
            sb.Append($"\t\t\t{tag} = {{\n");
            foreach (var id in ids)
                sb.Append($"\t\t\t\trecruit_character = {id}\n");
            sb.Append("\t\t\t}\n");
        }
        sb.Append("\t\t}\n\t}\n}\n");
        return sb.ToString();
    }

    // Portrait images chosen on this computer, copied into gfx/leaders. Missing files are
    // reported and their portrait line is left out.
    public static IReadOnlyList<ExportCopy> PortraitCopies(ModProject project, List<string> warnings)
    {
        var copies = new List<ExportCopy>();
        foreach (var c in project.Characters.Where(IsExportable).GroupBy(c => c.Id).Select(g => g.First()))
        {
            foreach (var (kind, file) in PortraitSlots(c.Portraits))
            {
                if (!IsLocalFile(file))
                    continue;
                if (File.Exists(file.Trim()))
                    copies.Add(new ExportCopy(file.Trim(), PortraitTarget(c, kind, file)));
                else
                    warnings.Add($"{c.Id}: the portrait file {file.Trim()} was not found, so its {kind.Replace('_', ' ')} portrait was left out.");
            }
        }
        return copies;
    }

    private static IEnumerable<(string Kind, string File)> PortraitSlots(CharacterPortraits p) => new[]
    {
        ("civilian_large", p.CivilianLarge), ("civilian_small", p.CivilianSmall),
        ("army_large", p.ArmyLarge), ("army_small", p.ArmySmall),
        ("navy_large", p.NavyLarge), ("navy_small", p.NavySmall),
    };

    // recruit_character lines for the country's history file
    public static IEnumerable<string> RecruitIds(ModProject project, string tag) =>
        ExportableOf(project, tag).Where(c => c.RecruitedAtStart).Select(c => c.Id);

    // The character file export would write for one character, for previewing in the editor.
    public static string Preview(Character character) =>
        BuildCharacterFile(new[] { character }, new List<string>());

    private static string BuildCharacterFile(IEnumerable<Character> characters, List<string> warnings)
    {
        var sb = new StringBuilder();
        sb.Append(CountryExporter.GeneratedMarker).Append('\n');
        sb.Append("characters = {\n");

        bool first = true;
        foreach (var c in characters)
        {
            if (!first)
                sb.Append('\n');
            first = false;
            WriteCharacter(sb, c, warnings);
        }

        sb.Append("}\n");
        return sb.ToString();
    }

    private static void WriteCharacter(StringBuilder sb, Character c, List<string> warnings)
    {
        sb.Append($"\t{c.Id} = {{\n");
        if (NameValue(c) is { } name)
            sb.Append($"\t\tname = {name}\n");

        // missing image files are left out, which may leave nothing to write
        var p = c.Portraits;
        var portraits = new StringBuilder();
        WritePortrait(portraits, c, "civilian", p.CivilianLarge, p.CivilianSmall);
        WritePortrait(portraits, c, "army", p.ArmyLarge, p.ArmySmall);
        WritePortrait(portraits, c, "navy", p.NavyLarge, p.NavySmall);
        if (portraits.Length > 0)
            sb.Append("\t\tportraits = {\n").Append(portraits).Append("\t\t}\n");

        if (c.Leader is { } leader)
        {
            sb.Append("\t\tcountry_leader = {\n");
            if (!Blank(leader.SubIdeology))
                sb.Append($"\t\t\tideology = {leader.SubIdeology.Trim()}\n");
            WriteTraits(sb, leader.Traits);
            if (leader.Expire is { } expire)
                sb.Append($"\t\t\texpire = \"{expire.ToString("yyyy.M.d", CultureInfo.InvariantCulture)}.1\"\n");
            sb.Append("\t\t\tid = -1\n");
            WriteExtra(sb, leader.ExtraScript, 3, $"{c.Id}'s other country leader script", warnings);
            sb.Append("\t\t}\n");
        }

        if (c.Advisor is { } advisor)
        {
            sb.Append("\t\tadvisor = {\n");
            sb.Append($"\t\t\tslot = {advisor.Slot.Trim()}\n");
            sb.Append($"\t\t\tidea_token = {(Blank(advisor.IdeaToken) ? c.Id : advisor.IdeaToken.Trim())}\n");
            if (!Blank(advisor.Ledger))
                sb.Append($"\t\t\tledger = {advisor.Ledger.Trim()}\n");
            if (advisor.Cost is { } cost)
                sb.Append($"\t\t\tcost = {cost}\n");

            // the game's own advisors keep what they had; new ones may only be hired by their owner
            var allowed = ScriptOrNull(advisor.AllowedScript, $"{c.Id}'s advisor 'allowed' script", warnings)
                          ?? (c.IsFromGame ? null : $"original_tag = {c.CountryTag}");
            if (allowed != null)
                WriteBlock(sb, "allowed", allowed);

            if (ScriptOrNull(advisor.AvailableScript, $"{c.Id}'s advisor 'available' script", warnings) is { } available)
                WriteBlock(sb, "available", available);

            WriteTraits(sb, advisor.Traits);
            WriteExtra(sb, advisor.ExtraScript, 3, $"{c.Id}'s other advisor script", warnings);
            sb.Append("\t\t}\n");
        }

        if (c.ArmyLeader is { } army)
        {
            sb.Append(army.FieldMarshal ? "\t\tfield_marshal = {\n" : "\t\tcorps_commander = {\n");
            WriteTraits(sb, army.Traits);
            sb.Append($"\t\t\tskill = {army.Skill}\n");
            sb.Append($"\t\t\tattack_skill = {army.Attack}\n");
            sb.Append($"\t\t\tdefense_skill = {army.Defense}\n");
            sb.Append($"\t\t\tplanning_skill = {army.Planning}\n");
            sb.Append($"\t\t\tlogistics_skill = {army.Logistics}\n");
            WriteExtra(sb, army.ExtraScript, 3, $"{c.Id}'s other general script", warnings);
            sb.Append("\t\t}\n");
        }

        if (c.NavyLeader is { } navy)
        {
            sb.Append("\t\tnavy_leader = {\n");
            WriteTraits(sb, navy.Traits);
            sb.Append($"\t\t\tskill = {navy.Skill}\n");
            sb.Append($"\t\t\tattack_skill = {navy.Attack}\n");
            sb.Append($"\t\t\tdefense_skill = {navy.Defense}\n");
            sb.Append($"\t\t\tmaneuvering_skill = {navy.Maneuvering}\n");
            sb.Append($"\t\t\tcoordination_skill = {navy.Coordination}\n");
            WriteExtra(sb, navy.ExtraScript, 3, $"{c.Id}'s other admiral script", warnings);
            sb.Append("\t\t}\n");
        }

        WriteExtra(sb, c.ExtraScript, 2, $"{c.Id}'s other script", warnings);
        sb.Append("\t}\n");
    }

    private static void WritePortrait(StringBuilder sb, Character c, string kind, string large, string small)
    {
        var l = PortraitPath(c, kind + "_large", large);
        var s = PortraitPath(c, kind + "_small", small);
        if (l is null && s is null)
            return;

        sb.Append($"\t\t\t{kind} = {{\n");
        if (l != null)
            sb.Append($"\t\t\t\tlarge = \"{l}\"\n");
        if (s != null)
            sb.Append($"\t\t\t\tsmall = \"{s}\"\n");
        sb.Append("\t\t\t}\n");
    }

    // A file on this computer becomes its copy under gfx/leaders (null when it is missing);
    // anything else is a sprite name or mod path, written as it is. The game wants forward
    // slashes, and quotes would end the string.
    private static string? PortraitPath(Character c, string kind, string text)
    {
        if (Blank(text))
            return null;
        if (IsLocalFile(text))
            return File.Exists(text.Trim()) ? PortraitTarget(c, kind, text) : null;
        return text.Trim().Replace('\\', '/').Replace("\"", "");
    }

    private static void WriteTraits(StringBuilder sb, IEnumerable<string> traits)
    {
        var list = traits.Where(GameLists.IsScriptId).Distinct().ToList();
        if (list.Count > 0)
            sb.Append($"\t\t\ttraits = {{ {string.Join(" ", list)} }}\n");
    }

    // own characters: name = <id>, the key of their localised name. Game characters keep the
    // game's key; a game character with a plain-text name gets the (possibly changed) text.
    // A game character without a name line uses its id as the key, and keeps having none.
    private static string? NameValue(Character c)
    {
        if (!c.IsFromGame)
            return c.Id;
        if (Blank(c.NameKey))
            return null;
        if (GameLists.IsScriptId(c.NameKey))
            return c.NameKey;
        var text = c.Name == c.GameName || Blank(c.Name) ? c.NameKey : c.Name.Trim();
        return $"\"{text.Replace("\"", "")}\"";
    }

    // a game character renamed in the editor, whose name is a localisation key
    private static bool NeedsReplaceLocalisation(Character c) =>
        c.IsFromGame && GameLists.IsScriptId(NameKeyOf(c)) && !Blank(c.Name) && c.Name != c.GameName;

    // the localisation key of a game character's name
    private static string NameKeyOf(Character c) => Blank(c.NameKey) ? c.Id : c.NameKey;

    // script the editor does not model, indented to sit inside the block
    private static void WriteExtra(StringBuilder sb, string script, int depth, string what, List<string> warnings)
    {
        if (ScriptOrNull(script, what, warnings) is not { } text)
            return;
        var indent = new string('\t', depth);
        foreach (var line in text.Replace("\r\n", "\n").Split('\n'))
        {
            if (line.Trim().Length > 0)
                sb.Append(indent).Append(line.TrimEnd()).Append('\n');
        }
    }

    private static void WriteBlock(StringBuilder sb, string key, string script)
    {
        sb.Append($"\t\t\t{key} = {{\n");
        foreach (var line in script.Replace("\r\n", "\n").Split('\n'))
        {
            if (line.Trim().Length > 0)
                sb.Append("\t\t\t\t").Append(line.TrimEnd()).Append('\n');
        }
        sb.Append("\t\t\t}\n");
    }

    // the script when it is filled in and parses; otherwise null (with a warning if it was broken)
    private static string? ScriptOrNull(string script, string what, List<string> warnings)
    {
        if (Blank(script))
            return null;

        if (PdxParser.TryParse(script, out _, out var error))
            return script.Trim();

        warnings.Add($"{what} was left out because it does not parse: {error.Message}");
        return null;
    }

    private static string? BuildLocalisation(ModProject project, bool replace)
    {
        var lines = new List<string> { "l_english:" };
        foreach (var c in project.Characters.Where(IsExportable).GroupBy(c => c.Id).Select(g => g.First())
                     .OrderBy(c => c.CountryTag, StringComparer.Ordinal))
        {
            if (!replace && !c.IsFromGame && !Blank(c.Name))
                lines.Add($" {c.Id}:0 \"{Loc(c.Name)}\"");
            else if (replace && NeedsReplaceLocalisation(c))
                lines.Add($" {NameKeyOf(c)}:0 \"{Loc(c.Name)}\"");
        }

        return lines.Count == 1 ? null : string.Join("\n", lines) + "\n";
    }

    private static bool Blank(string? text) => string.IsNullOrWhiteSpace(text);

    private static string Loc(string text) =>
        text.Trim().Replace("\r\n", "\n").Replace("\n", "\\n").Replace("\"", "\\\"");
}
