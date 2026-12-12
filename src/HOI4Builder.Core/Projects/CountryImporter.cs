using System.Globalization;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// Reads a mod's own countries back into the project: the reverse of CountryExporter.
//   common/country_tags          which tags the mod adds, and their common/countries file
//   common/countries/<file>      graphical cultures and map colour
//   history/countries/<TAG>*.txt capital, politics, stats, setup, subjects; anything else
//                                becomes the country's extra history script, so nothing is lost
//   history/units                divisions, fleets and air wings the history loads (ForcesImporter)
//   localisation (english)       names, adjectives, ideology names, parties, identities
//   gfx/flags                    flag files for the country, its ideologies and identities
//
// History files for tags the mod does not define itself override base-game countries; those
// are reported and left alone, matching what export does.
public static class CountryImporter
{
    private static readonly string[] DateFormats = { "yyyy.M.d", "yyyy.M.d.H" };

    public static void Import(string folder, ModProject project, List<string> warnings)
    {
        var tags = ReadCountryTags(folder, warnings);
        if (tags.Count == 0 && !Directory.Exists(Path.Combine(folder, "history", "countries")))
            return;

        var loc = LocalisationReader.ReadFolder(folder, "english", warnings);
        var histories = IndexHistoryFiles(folder, warnings);
        var cosmeticIds = ReadCosmeticIds(folder, warnings);
        var colors = ReadColorsFile(folder, warnings);
        var missingCommon = new List<string>();

        foreach (var (tag, commonPath) in tags)
        {
            var country = project.FindCountry(tag);
            if (country is null)
            {
                country = new Country(tag, tag);
                project.Countries.Add(country);
            }

            if (commonPath is not null && !ReadCommonCountry(folder, commonPath, country, warnings))
                missingCommon.Add(tag);

            // colors.txt overrides the colour in the country's own file, as in the game
            if (colors.TryGetValue(tag, out var color))
                country.MapColor = color;

            if (histories.TryGetValue(tag, out var historyFile))
                ReadHistory(folder, historyFile, country, warnings);

            AddIdentities(country, cosmeticIds);
            ReadNames(project, country, loc);
            FindFlags(folder, project, country);
        }

        if (missingCommon.Count > 0)
        {
            warnings.Add(
                $"The common/countries files named in country_tags were not found for {string.Join(", ", missingCommon)}; " +
                "their graphical culture and colour were not imported.");
        }

        var overrides = histories.Keys.Where(t => !tags.ContainsKey(t)).OrderBy(t => t, StringComparer.Ordinal).ToList();
        if (overrides.Count > 0)
        {
            warnings.Add(
                $"History files for {string.Join(", ", overrides)} change countries the mod doesn't define itself " +
                "(base-game countries), so they were not imported. Editing existing countries comes later.");
        }
    }

    // ---- country_tags ----

    // tag -> "countries/X.txt" (null when the entry has no usable path), in file order
    internal static Dictionary<string, string?> ReadCountryTags(string folder, List<string> warnings)
    {
        var result = new Dictionary<string, string?>(StringComparer.Ordinal);
        var dir = Path.Combine(folder, "common", "country_tags");
        if (!Directory.Exists(dir))
            return result;

        foreach (var file in Directory.GetFiles(dir, "*.txt").OrderBy(f => f, StringComparer.Ordinal))
        {
            try
            {
                foreach (var entry in PdxParser.ParseFile(file).Entries)
                {
                    // tags after "dynamic_tags = yes" are empty slots the game fills during play
                    if (entry.Key == "dynamic_tags" && entry.Value is PdxScalar { IsYes: true })
                        break;

                    if (entry.Key is not { } key || CountryTagRules.Validate(key) is not null)
                        continue;
                    result[key] = (entry.Value as PdxScalar)?.Text;
                }
            }
            catch (PdxParseException ex)
            {
                warnings.Add($"{Relative(folder, file)}: {ex.Message}");
            }
        }

        return result;
    }

    // ---- common/countries ----

    // false when the file does not exist
    private static bool ReadCommonCountry(string folder, string commonPath, Country country, List<string> warnings)
    {
        var file = Path.Combine(folder, "common", commonPath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(file))
            return false;

        try
        {
            var root = PdxParser.ParseFile(file);

            if (root.GetString("graphical_culture") is { } culture)
                country.GraphicalCulture = culture == CountryExporter.DefaultGraphicalCulture ? "" : culture;
            if (root.GetString("graphical_culture_2d") is { } culture2d)
                country.GraphicalCulture2d = culture2d == CountryExporter.DefaultGraphicalCulture2d ? "" : culture2d;

            if (root.GetBlock("color") is { } color && TryReadColor(color, out var rgb))
                country.MapColor = rgb;
        }
        catch (PdxParseException ex)
        {
            warnings.Add($"{Relative(folder, file)}: {ex.Message}");
        }

        return true;
    }

    // common/countries/colors.txt: TAG = { color = rgb { r g b } color_ui = ... }
    internal static Dictionary<string, Rgb> ReadColorsFile(string folder, List<string> warnings)
    {
        var result = new Dictionary<string, Rgb>(StringComparer.Ordinal);
        var file = Path.Combine(folder, "common", "countries", "colors.txt");
        if (!File.Exists(file))
            return result;

        try
        {
            foreach (var entry in PdxParser.ParseFile(file).Entries)
            {
                if (entry.Key is { } tag && CountryTagRules.Validate(tag) is null
                    && entry.Value is PdxBlock block && block.GetBlock("color") is { } color
                    && TryReadColor(color, out var rgb))
                    result[tag] = rgb;
            }
        }
        catch (PdxParseException ex)
        {
            warnings.Add($"{Relative(folder, file)}: {ex.Message}");
        }

        return result;
    }

    // color = { r g b }, rgb { r g b } (0-255) or hsv { h s v } (0-1)
    internal static bool TryReadColor(PdxBlock block, out Rgb color)
    {
        color = default;
        var values = block.BareScalars()
            .Select(s => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : double.NaN)
            .ToList();
        if (values.Count != 3 || values.Any(double.IsNaN))
            return false;

        if (string.Equals(block.Tag, "hsv", StringComparison.OrdinalIgnoreCase))
        {
            color = FromHsv(values[0], values[1], values[2]);
            return true;
        }

        color = new Rgb(ToByte(values[0]), ToByte(values[1]), ToByte(values[2]));
        return true;
    }

    private static Rgb FromHsv(double h, double s, double v)
    {
        h = (h % 1 + 1) % 1 * 6;
        int i = (int)Math.Floor(h);
        double f = h - i, p = v * (1 - s), q = v * (1 - s * f), t = v * (1 - s * (1 - f));
        var (r, g, b) = i switch
        {
            0 => (v, t, p), 1 => (q, v, p), 2 => (p, v, t),
            3 => (p, q, v), 4 => (t, p, v), _ => (v, p, q),
        };
        return new Rgb(ToByte(r * 255), ToByte(g * 255), ToByte(b * 255));
    }

    private static byte ToByte(double value) => (byte)Math.Clamp(Math.Round(value), 0, 255);

    // ---- history/countries ----

    // "GER - Germany.txt", "GER.txt", "GER_extra.txt" -> GER
    private static Dictionary<string, string> IndexHistoryFiles(string folder, List<string> warnings)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var dir = Path.Combine(folder, "history", "countries");
        if (!Directory.Exists(dir))
            return result;

        foreach (var file in Directory.GetFiles(dir, "*.txt").OrderBy(f => f, StringComparer.Ordinal))
        {
            var stem = Path.GetFileNameWithoutExtension(file);
            if (stem.Length < 3 || (stem.Length > 3 && stem[3] is not (' ' or '-' or '_')))
                continue;

            var tag = stem[..3];
            if (CountryTagRules.Validate(tag) is not null)
                continue;

            if (!result.TryAdd(tag, file))
                warnings.Add($"{tag} has more than one history file; only {Path.GetFileName(result[tag])} was imported.");
        }

        return result;
    }

    private static void ReadHistory(string folder, string file, Country country, List<string> warnings)
    {
        PdxBlock root;
        try
        {
            root = PdxParser.ParseFile(file);
        }
        catch (PdxParseException ex)
        {
            warnings.Add($"{Relative(folder, file)}: {ex.Message}");
            return;
        }

        var leftover = new PdxBlock();
        foreach (var entry in root.Entries)
        {
            if (!TryReadHistoryEntry(entry, country))
                leftover.Entries.Add(entry);
        }

        ForcesImporter.Import(folder, country, leftover, warnings);
        EquipmentImporter.ReadVariants(country, leftover);

        // export's own comments would otherwise pile up on every round trip
        foreach (var entry in leftover.Entries)
            entry.LeadingComments.RemoveAll(c => IsExporterComment(c));

        var script = leftover.Entries.Count == 0 ? "" : PdxWriter.Write(leftover).TrimEnd();
        country.HistoryScript = script;
    }

    private static bool IsExporterComment(string comment)
    {
        var text = comment.Trim();
        return text == "Extra history script" || text == ForcesExporter.DesignNote.TrimStart('#').Trim() || ("#" + comment).Trim() == CountryExporter.GeneratedMarker
               || text == CountryExporter.GeneratedMarker.TrimStart('#').Trim();
    }

    // Reads one history entry into the country. Returns false, leaving it for the extra
    // script, when the entry isn't in a form the editor understands.
    private static bool TryReadHistoryEntry(PdxEntry entry, Country c)
    {
        if (entry.Operator != PdxOperator.Equal)
            return false;

        var scalar = entry.Value as PdxScalar;
        var block = entry.Value as PdxBlock;

        switch (entry.Key)
        {
            case "capital" when scalar is not null && scalar.TryGetInt(out var capital):
                c.CapitalStateId = capital;
                return true;

            case "set_cosmetic_tag" when scalar is not null && GameLists.IsScriptId(scalar.Text):
                c.StartingCosmeticTag = scalar.Text;
                return true;

            case "set_research_slots" when scalar is not null && scalar.TryGetInt(out var slots):
                c.ResearchSlots = slots;
                return true;

            case "set_stability" when scalar is not null && scalar.TryGetDouble(out var stability):
                c.Stability = Percent(stability);
                return true;

            case "set_war_support" when scalar is not null && scalar.TryGetDouble(out var support):
                c.WarSupport = Percent(support);
                return true;

            case "set_convoys" when scalar is not null && scalar.TryGetInt(out var convoys):
                c.Convoys = convoys;
                return true;

            case "set_technology" when block is not null:
                return ReadTechnologies(block, c);

            case "add_ideas" when scalar is not null && GameLists.IsScriptId(scalar.Text):
                AddUnique(c.StartingLaws, scalar.Text);
                return true;

            case "add_ideas" when block is not null:
                if (block.Entries.Any(e => !e.IsBare || e.Value is not PdxScalar))
                    return false;
                foreach (var idea in block.BareScalars())
                    AddUnique(c.StartingLaws, idea);
                return true;

            case "set_politics" when block is not null:
                return ReadPolitics(block, c);

            case "set_popularities" when block is not null:
                return ReadPopularities(block, c);

            case "add_equipment_to_stockpile" when block is not null:
                return ReadStockpile(block, c);

            case "puppet" when scalar is not null && CountryTagRules.Validate(scalar.Text) is null:
                c.Subjects.Add(new SubjectRelation { TargetTag = scalar.Text });
                return true;

            case "set_autonomy" when block is not null:
                return ReadAutonomy(block, c);

            default:
                return false;
        }
    }

    private static bool ReadTechnologies(PdxBlock block, Country c)
    {
        if (block.Entries.Any(e => e.Key is null || e.Value is not PdxScalar))
            return false;

        foreach (var entry in block.Entries.Where(e => e.Key != "popup"))
            AddUnique(c.StartingTechnologies, entry.Key!);
        return true;
    }

    private static bool ReadPolitics(PdxBlock block, Country c)
    {
        var known = new[] { "ruling_party", "last_election", "election_frequency", "elections_allowed", "parties" };
        if (block.Entries.Any(e => e.Key is null || !known.Contains(e.Key)))
            return false;

        // older mods put popularity inside set_politics: parties = { democratic = { popularity = 40 } }
        var parties = block.GetBlock("parties");
        if (parties is not null && parties.Entries.Any(e => e.Key is null || e.Value is not PdxBlock p || p.GetInt("popularity") is null))
            return false;

        DateOnly? lastElection = null;
        if (block.GetString("last_election") is { } date)
        {
            if (!DateOnly.TryParseExact(date, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                return false;
            lastElection = parsed;
        }

        if (block.GetString("ruling_party") is { } ruling)
            c.RulingIdeology = ruling;
        c.LastElection = lastElection ?? c.LastElection;
        if (block.GetInt("election_frequency") is { } frequency)
            c.ElectionFrequency = frequency;
        if (block.Find("elections_allowed")?.Value is PdxScalar allowed)
            c.ElectionsAllowed = !allowed.IsNo;

        if (parties is not null)
        {
            foreach (var party in parties.Entries)
                c.PartyPopularity[party.Key!] = ((PdxBlock)party.Value).GetInt("popularity")!.Value;
        }

        return true;
    }

    private static bool ReadPopularities(PdxBlock block, Country c)
    {
        if (block.Entries.Any(e => e.Key is null || e.Value is not PdxScalar s || !s.TryGetDouble(out _)))
            return false;

        foreach (var entry in block.Entries)
        {
            ((PdxScalar)entry.Value).TryGetDouble(out var value);
            var percent = (int)Math.Round(value);
            if (percent > 0)
                c.PartyPopularity[entry.Key!] = percent;
        }
        return true;
    }

    private static bool ReadStockpile(PdxBlock block, Country c)
    {
        if (block.Entries.Any(e => e.Key is not ("type" or "amount" or "producer")))
            return false;

        var type = block.GetString("type");
        var amount = block.GetInt("amount");
        var producer = block.GetString("producer");

        // equipment made by another country can't be shown in the editor yet
        if (type is null || amount is null || (producer is not null && producer != c.Tag))
            return false;

        c.Stockpile[type] = c.Stockpile.GetValueOrDefault(type) + amount.Value;
        return true;
    }

    private static bool ReadAutonomy(PdxBlock block, Country c)
    {
        if (block.Entries.Any(e => e.Key is not ("target" or "autonomous_state" or "autonomy_state" or "freedom_level")))
            return false;

        var target = block.GetString("target");
        var state = block.GetString("autonomous_state") ?? block.GetString("autonomy_state");
        if (target is null || CountryTagRules.Validate(target) is not null || state is null)
            return false;

        double freedom = 0.5;
        if (block.Find("freedom_level")?.Value is PdxScalar f && !f.TryGetDouble(out freedom))
            return false;

        c.Subjects.Add(new SubjectRelation { TargetTag = target, AutonomyType = state, FreedomPercent = Percent(freedom) });
        return true;
    }

    // ---- identities, names, flags ----

    // ids listed in common/countries/cosmetic.txt (any file there that defines colors per id)
    private static HashSet<string> ReadCosmeticIds(string folder, List<string> warnings)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var file = Path.Combine(folder, "common", "countries", "cosmetic.txt");
        if (!File.Exists(file))
            return ids;

        try
        {
            foreach (var entry in PdxParser.ParseFile(file).Entries)
            {
                if (entry.Key is { } key && GameLists.IsScriptId(key))
                    ids.Add(key);
            }
        }
        catch (PdxParseException ex)
        {
            warnings.Add($"{Relative(folder, file)}: {ex.Message}");
        }

        return ids;
    }

    private static void AddIdentities(Country c, HashSet<string> cosmeticIds)
    {
        var ids = cosmeticIds.Where(id => id.StartsWith(c.Tag + "_", StringComparison.Ordinal)).OrderBy(id => id, StringComparer.Ordinal).ToList();
        if (c.StartingCosmeticTag.Length > 0 && !ids.Contains(c.StartingCosmeticTag))
            ids.Insert(0, c.StartingCosmeticTag);

        foreach (var id in ids.Where(id => c.CosmeticIdentities.All(i => i.Id != id)))
            c.CosmeticIdentities.Add(new CosmeticIdentity { Id = id });
    }

    private static void ReadNames(ModProject project, Country c, Dictionary<string, string> loc)
    {
        string? Get(string key) => loc.TryGetValue(key, out var text) && !string.IsNullOrWhiteSpace(text) ? text : null;

        c.Name = Get(c.Tag) ?? (c.Name.Length > 0 ? c.Name : c.Tag);
        c.DefinitieName = Get(c.Tag + "_DEF") ?? c.DefinitieName;
        c.Adjective = Get(c.Tag + "_ADJ") ?? c.Adjective;

        var ideologies = project.Ideologies.Select(i => i.Id)
            .Concat(c.PartyPopularity.Keys)
            .Append(c.RulingIdeology)
            .Where(id => id.Length > 0)
            .Distinct();

        foreach (var id in ideologies)
        {
            if (Get($"{c.Tag}_{id}") is { } name) c.IdeologyNames[id] = name;
            if (Get($"{c.Tag}_{id}_DEF") is { } definite) c.IdeologyDefiniteNames[id] = definite;
            if (Get($"{c.Tag}_{id}_ADJ") is { } adjective) c.IdeologyAdjectives[id] = adjective;

            var party = Get($"{c.Tag}_{id}_party");
            var partyLong = Get($"{c.Tag}_{id}_party_long");
            if (party is not null || partyLong is not null)
                c.PartyNames[id] = new PartyName { Name = party ?? "", LongName = partyLong ?? "" };
        }

        foreach (var identity in c.CosmeticIdentities)
        {
            identity.DisplayName = Get(identity.Id) ?? identity.DisplayName;
            identity.DefiniteName = Get(identity.Id + "_DEF") ?? identity.DefiniteName;
            identity.Adjective = Get(identity.Id + "_ADJ") ?? identity.Adjective;
        }
    }

    private static void FindFlags(string folder, ModProject project, Country c)
    {
        var names = new[] { c.Tag }
            .Concat(project.Ideologies.Select(i => $"{c.Tag}_{i.Id}"))
            .Concat(c.PartyPopularity.Keys.Select(id => $"{c.Tag}_{id}"))
            .Concat(c.CosmeticIdentities.Select(i => i.Id))
            .Distinct();

        string? Find(string sub, string name)
        {
            var path = Path.Combine(new[] { folder, "gfx", "flags" }.Concat(sub.Length > 0 ? new[] { sub } : Array.Empty<string>())
                .Append(name + ".tga").ToArray());
            return File.Exists(path) ? path : null;
        }

        foreach (var name in names)
        {
            var files = new FlagFiles { Large = Find("", name), Medium = Find("medium", name), Small = Find("small", name) };
            if (!files.IsEmpty)
                c.Flags[name] = files;
        }
    }

    // ---- helpers ----

    // the game's 0-1 fractions as the editor's 0-100 percent
    private static double Percent(double fraction) => Math.Round(Math.Clamp(fraction, 0, 1) * 100, 1);

    private static void AddUnique(List<string> list, string id)
    {
        if (!list.Contains(id))
            list.Add(id);
    }

    private static string Relative(string folder, string file) => Path.GetRelativePath(folder, file).Replace('\\', '/');
}
