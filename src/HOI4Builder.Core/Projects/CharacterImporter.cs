using System.Collections.Concurrent;
using System.Globalization;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// Reads a base-game country's characters from the install: common/characters/<TAG>.txt.
// What the editor models (name, portraits, the first role block of each kind and its usual
// fields) becomes editable; everything else is kept as script and written back as it is, so
// the exported file can replace the game's without losing anything.
//
// The game's history file recruits these characters, so they are imported as not recruited by
// the mod (RecruitedByGame says whether the game does).
public static class CharacterImporter
{
    private static readonly string[] DateFormats = { "yyyy.M.d", "yyyy.M.d.H" };

    public static string GameFileFor(string tag) => $"{tag}.txt";

    // the game's character file for the tag, or null when the game has none
    public static string? GameFilePath(string? installFolder, string tag)
    {
        if (string.IsNullOrWhiteSpace(installFolder))
            return null;
        var path = Path.Combine(installFolder, "common", "characters", GameFileFor(tag));
        return File.Exists(path) ? path : null;
    }

    private static readonly ConcurrentDictionary<string, (DateTime Stamp, IReadOnlyList<string> Ids)> IdCache = new();

    // ids the game file defines, in file order; empty when it is missing or broken. The page
    // asks after every edit, so the answer is kept until the file changes.
    public static IReadOnlyList<string> GameIds(string? installFolder, string tag)
    {
        if (GameFilePath(installFolder, tag) is not { } path)
            return Array.Empty<string>();

        var stamp = File.GetLastWriteTimeUtc(path);
        if (IdCache.TryGetValue(path, out var hit) && hit.Stamp == stamp)
            return hit.Ids;

        IReadOnlyList<string> ids;
        try
        {
            ids = CharacterBlocks(PdxParser.ParseFile(path)).Select(e => e.Key!).ToList();
        }
        catch (Exception ex) when (ex is PdxParseException or IOException or UnauthorizedAccessException)
        {
            ids = Array.Empty<string>();
        }
        IdCache[path] = (stamp, ids);
        return ids;
    }

    public static List<Character> Import(string installFolder, string tag, List<string> warnings)
    {
        var result = new List<Character>();
        if (GameFilePath(installFolder, tag) is not { } path)
        {
            warnings.Add($"The game has no common/characters/{GameFileFor(tag)}.");
            return result;
        }

        PdxBlock root;
        try
        {
            root = PdxParser.ParseFile(path);
        }
        catch (Exception ex) when (ex is PdxParseException or IOException or UnauthorizedAccessException)
        {
            warnings.Add($"common/characters/{GameFileFor(tag)} could not be read: {ex.Message}");
            return result;
        }

        var names = GameLocalisation.English(installFolder);
        var recruited = RecruitedInHistory(installFolder, tag);

        foreach (var entry in CharacterBlocks(root))
            result.Add(Read(entry.Key!, (PdxBlock)entry.Value, tag, names, recruited, warnings));

        return result;
    }

    private static IEnumerable<PdxEntry> CharacterBlocks(PdxBlock root) =>
        root.FindAll("characters")
            .Select(e => e.Value).OfType<PdxBlock>()
            .SelectMany(b => b.Entries)
            .Where(e => e.Key != null && e.Value is PdxBlock);

    private static Character Read(string id, PdxBlock block, string tag,
        IReadOnlyDictionary<string, string> names, HashSet<string> recruited, List<string> warnings)
    {
        var c = new Character
        {
            Id = id,
            CountryTag = tag,
            GameFile = GameFileFor(tag),
            RecruitedAtStart = false,
            RecruitedByGame = recruited.Contains(id),
        };
        var extra = new PdxBlock();

        foreach (var entry in block.Entries)
        {
            switch (entry.Key)
            {
                case "name" when entry.Value is PdxScalar s && c.NameKey.Length == 0:
                    c.NameKey = s.Text;
                    break;
                case "portraits" when entry.Value is PdxBlock p && c.Portraits.IsEmpty:
                    ReadPortraits(p, c, extra, entry);
                    break;
                case "country_leader" when entry.Value is PdxBlock b && c.Leader is null:
                    c.Leader = ReadLeader(b);
                    break;
                case "advisor" when entry.Value is PdxBlock b && c.Advisor is null:
                    c.Advisor = ReadAdvisor(b);
                    break;
                case "corps_commander" or "field_marshal" when entry.Value is PdxBlock b && c.ArmyLeader is null:
                    c.ArmyLeader = ReadArmy(b, entry.Key == "field_marshal");
                    break;
                case "navy_leader" when entry.Value is PdxBlock b && c.NavyLeader is null:
                    c.NavyLeader = ReadNavy(b);
                    break;
                default:
                    extra.Entries.Add(entry);
                    break;
            }
        }

        // a name that is a localisation key shows its English text; a plain name is the text
        var key = c.NameKey.Length > 0 ? c.NameKey : id;
        c.GameName = names.TryGetValue(key, out var text) ? Resolve(text, names) : key;
        c.Name = c.GameName;
        c.ExtraScript = Script(extra);
        return c;
    }

    private static void ReadPortraits(PdxBlock p, Character c, PdxBlock extra, PdxEntry whole)
    {
        // only the plain civilian/army/navy large/small form maps onto the editor; a kind may be
        // split over two blocks, but two images for one slot are kept as script, unchanged
        bool plain = p.Entries.All(e => e.Key is "civilian" or "army" or "navy" && e.Value is PdxBlock b
                         && b.Entries.All(x => x.Key is "large" or "small" && x.Value is PdxScalar))
                     && p.Entries.SelectMany(e => ((PdxBlock)e.Value).Entries.Select(x => (e.Key, x.Key)))
                         .GroupBy(k => k).All(g => g.Count() == 1);
        if (!plain)
        {
            extra.Entries.Add(whole);
            return;
        }

        foreach (var kind in p.Entries)
        {
            var b = (PdxBlock)kind.Value;
            var large = b.GetString("large") ?? "";
            var small = b.GetString("small") ?? "";
            var to = c.Portraits;
            switch (kind.Key)
            {
                case "civilian": if (large.Length > 0) to.CivilianLarge = large; if (small.Length > 0) to.CivilianSmall = small; break;
                case "army": if (large.Length > 0) to.ArmyLarge = large; if (small.Length > 0) to.ArmySmall = small; break;
                case "navy": if (large.Length > 0) to.NavyLarge = large; if (small.Length > 0) to.NavySmall = small; break;
            }
        }
    }

    private static CountryLeaderRole ReadLeader(PdxBlock b)
    {
        var role = new CountryLeaderRole();
        var extra = new PdxBlock();
        foreach (var e in b.Entries)
        {
            switch (e.Key)
            {
                case "ideology" when e.Value is PdxScalar s:
                    role.SubIdeology = s.Text;
                    break;
                case "traits" when e.Value is PdxBlock t:
                    role.Traits = Traits(t);
                    break;
                case "expire" when e.Value is PdxScalar s && ParseDate(s.Text) is { } date:
                    role.Expire = date;
                    break;
                case "id" when e.Value is PdxScalar s && s.Text == "-1":
                    break;   // export always writes id = -1
                default:
                    extra.Entries.Add(e);
                    break;
            }
        }
        role.ExtraScript = Script(extra);
        return role;
    }

    private static AdvisorRole ReadAdvisor(PdxBlock b)
    {
        var role = new AdvisorRole { Slot = "" };
        var extra = new PdxBlock();
        foreach (var e in b.Entries)
        {
            switch (e.Key)
            {
                case "slot" when e.Value is PdxScalar s:
                    role.Slot = s.Text;
                    break;
                case "idea_token" when e.Value is PdxScalar s:
                    role.IdeaToken = s.Text;
                    break;
                case "ledger" when e.Value is PdxScalar s:
                    role.Ledger = s.Text;
                    break;
                case "cost" when e.Value is PdxScalar s && s.TryGetInt(out var cost):
                    role.Cost = cost;
                    break;
                case "traits" when e.Value is PdxBlock t:
                    role.Traits = Traits(t);
                    break;
                case "allowed" when e.Value is PdxBlock a && role.AllowedScript.Length == 0 && a.Entries.Count > 0:
                    role.AllowedScript = Script(a);
                    break;
                case "available" when e.Value is PdxBlock a && role.AvailableScript.Length == 0 && a.Entries.Count > 0:
                    role.AvailableScript = Script(a);
                    break;
                default:
                    extra.Entries.Add(e);
                    break;
            }
        }
        role.ExtraScript = Script(extra);
        return role;
    }

    private static ArmyLeaderRole ReadArmy(PdxBlock b, bool fieldMarshal)
    {
        var role = new ArmyLeaderRole { FieldMarshal = fieldMarshal };
        var extra = new PdxBlock();
        foreach (var e in b.Entries)
        {
            int v = 0;
            bool isInt = e.Value is PdxScalar s && s.TryGetInt(out v);
            switch (e.Key)
            {
                case "traits" when e.Value is PdxBlock t: role.Traits = Traits(t); break;
                case "skill" when isInt: role.Skill = v; break;
                case "attack_skill" when isInt: role.Attack = v; break;
                case "defense_skill" when isInt: role.Defense = v; break;
                case "planning_skill" when isInt: role.Planning = v; break;
                case "logistics_skill" when isInt: role.Logistics = v; break;
                default: extra.Entries.Add(e); break;
            }
        }
        role.ExtraScript = Script(extra);
        return role;
    }

    private static NavyLeaderRole ReadNavy(PdxBlock b)
    {
        var role = new NavyLeaderRole();
        var extra = new PdxBlock();
        foreach (var e in b.Entries)
        {
            int v = 0;
            bool isInt = e.Value is PdxScalar s && s.TryGetInt(out v);
            switch (e.Key)
            {
                case "traits" when e.Value is PdxBlock t: role.Traits = Traits(t); break;
                case "skill" when isInt: role.Skill = v; break;
                case "attack_skill" when isInt: role.Attack = v; break;
                case "defense_skill" when isInt: role.Defense = v; break;
                case "maneuvering_skill" when isInt: role.Maneuvering = v; break;
                case "coordination_skill" when isInt: role.Coordination = v; break;
                default: extra.Entries.Add(e); break;
            }
        }
        role.ExtraScript = Script(extra);
        return role;
    }

    // "$harry_pollitt$" refers to another key's text; follow such references a few levels deep
    private static string Resolve(string text, IReadOnlyDictionary<string, string> names, int depth = 0) =>
        depth > 4 ? text : System.Text.RegularExpressions.Regex.Replace(text, @"\$([A-Za-z0-9_.\-]+)\$",
            m => names.TryGetValue(m.Groups[1].Value, out var inner) ? Resolve(inner, names, depth + 1) : m.Value);

    private static List<string> Traits(PdxBlock t) => t.BareScalars().Distinct().ToList();

    private static DateOnly? ParseDate(string text) =>
        DateTime.TryParseExact(text.Trim(), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? DateOnly.FromDateTime(d)
            : null;

    private static string Script(PdxBlock block) =>
        block.Entries.Count == 0 ? "" : PdxWriter.Write(block).TrimEnd();

    // every recruit_character in the tag's history file(s), at any depth
    private static HashSet<string> RecruitedInHistory(string installFolder, string tag)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var dir = Path.Combine(installFolder, "history", "countries");
        if (!Directory.Exists(dir))
            return ids;

        foreach (var file in Directory.EnumerateFiles(dir, "*.txt")
                     .Where(f => Path.GetFileName(f).StartsWith(tag, StringComparison.Ordinal)
                                 && Path.GetFileName(f).Length > tag.Length
                                 && !char.IsAsciiLetterOrDigit(Path.GetFileName(f)[tag.Length])))
        {
            try
            {
                Collect(PdxParser.ParseFile(file));
            }
            catch (Exception ex) when (ex is PdxParseException or IOException or UnauthorizedAccessException)
            {
            }
        }
        return ids;

        void Collect(PdxBlock b)
        {
            foreach (var e in b.Entries)
            {
                if (e.Key == "recruit_character" && e.Value is PdxScalar s)
                    ids.Add(s.Text);
                else if (e.Value is PdxBlock child)
                    Collect(child);
            }
        }
    }
}
