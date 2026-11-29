using System.Globalization;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// Converts between IdeologyGroup and the script in common/ideologies/*.txt:
//
//   ideologies = {
//       democratic = {
//           types = { conservatism = { } ... }
//           color = { 0 0 255 }
//           rules = { can_puppet = no ... }
//           can_host_government_in_exile = yes
//           ai_democratic = yes
//           war_impact_on_world_tension = 0.25
//           ...anything else is kept as ExtraScript
//       }
//   }
public static class IdeologyMapper
{
    public static List<IdeologyGroup> Read(PdxBlock root)
    {
        var result = new List<IdeologyGroup>();

        foreach (var list in root.FindAll("ideologies").Select(e => e.Value).OfType<PdxBlock>())
        {
            foreach (var entry in list.Entries)
            {
                if (entry.Key is { } id && entry.Value is PdxBlock body)
                    result.Add(ReadIdeology(id, body));
            }
        }

        return result;
    }

    public static IdeologyGroup ReadIdeology(string id, PdxBlock body)
    {
        var group = new IdeologyGroup(id);
        var extra = new PdxBlock();

        foreach (var entry in body.Entries)
        {
            switch (entry.Key, entry.Value)
            {
                case ("types", PdxBlock types):
                    foreach (var t in types.Entries)
                    {
                        if (t.Key is { } typeId && t.Value is PdxBlock typeBody)
                            group.SubIdeologies.Add(ReadType(typeId, typeBody));
                    }
                    break;

                case ("color", PdxBlock color) when TryReadColor(color, out var rgb):
                    group.Color = rgb;
                    break;

                case ("rules", PdxBlock rules) when rules.Entries.All(r => r.Key != null && YesNo(r.Value) != null):
                    foreach (var r in rules.Entries)
                        group.Rules[r.Key!] = YesNo(r.Value)!.Value;
                    break;

                case ("can_host_government_in_exile", var v) when YesNo(v) is { } host:
                    group.CanHostGovernmentInExile = host;
                    break;

                case ("can_collaborate", var v) when YesNo(v) is { } collaborate:
                    group.CanCollaborate = collaborate;
                    break;

                case (var key, var v) when key != null && IdeologyGroup.AiBehaviours.Contains(key) && YesNo(v) == true
                                            && group.AiBehaviour.Length == 0:
                    group.AiBehaviour = key;
                    break;

                case ("war_impact_on_world_tension", PdxScalar s) when s.TryGetDouble(out var war):
                    group.WarImpactOnWorldTension = war;
                    break;

                case ("faction_impact_on_world_tension", PdxScalar s) when s.TryGetDouble(out var faction):
                    group.FactionImpactOnWorldTension = faction;
                    break;

                default:
                    extra.Entries.Add(entry);
                    break;
            }
        }

        group.ExtraScript = extra.Entries.Count == 0 ? "" : PdxWriter.Write(extra).TrimEnd();
        return group;
    }

    private static SubIdeology ReadType(string id, PdxBlock body)
    {
        var sub = new SubIdeology(id);
        var extra = new PdxBlock();

        foreach (var entry in body.Entries)
        {
            if (entry.Key == "can_be_randomly_selected" && YesNo(entry.Value) is { } random)
                sub.CanBeRandomlySelected = random;
            else
                extra.Entries.Add(entry);
        }

        sub.ExtraScript = extra.Entries.Count == 0 ? "" : PdxWriter.Write(extra).TrimEnd();
        return sub;
    }

    // Fills in names from localisation (<id>, <id>_noun, <id>_desc, <type>, <type>_desc).
    public static void ApplyLocalisation(IEnumerable<IdeologyGroup> groups, IReadOnlyDictionary<string, string> loc)
    {
        foreach (var g in groups)
        {
            g.Name = loc.GetValueOrDefault(g.Id, g.Name);
            g.Noun = loc.GetValueOrDefault(g.Id + "_noun", g.Noun);
            g.Description = loc.GetValueOrDefault(g.Id + "_desc", g.Description);

            foreach (var s in g.SubIdeologies)
            {
                s.Name = loc.GetValueOrDefault(s.Id, s.Name);
                s.Description = loc.GetValueOrDefault(s.Id + "_desc", s.Description);
            }
        }
    }

    // ---- writing ----

    public static string Write(IEnumerable<IdeologyGroup> groups, string? headerComment = null)
    {
        var root = new PdxBlock();
        var list = root.AddBlock("ideologies");
        foreach (var g in groups)
            list.Entries.Add(new PdxEntry(g.Id, ToBlock(g)));

        var text = PdxWriter.Write(root);
        return headerComment is null ? text : headerComment + "\n" + text;
    }

    // The ideology's script on its own; equal text means equal definitions.
    public static string Normalize(IdeologyGroup group) =>
        PdxWriter.Write(ToBlock(group));

    public static PdxBlock ToBlock(IdeologyGroup g)
    {
        var body = new PdxBlock();

        var types = body.AddBlock("types");
        foreach (var s in g.SubIdeologies)
        {
            var typeBody = types.AddBlock(s.Id);
            if (!s.CanBeRandomlySelected)
                typeBody.Add("can_be_randomly_selected", "no");
            AppendScript(typeBody, s.ExtraScript);
        }

        var color = body.AddBlock("color");
        color.AddBare(g.Color.R.ToString(CultureInfo.InvariantCulture));
        color.AddBare(g.Color.G.ToString(CultureInfo.InvariantCulture));
        color.AddBare(g.Color.B.ToString(CultureInfo.InvariantCulture));

        if (g.Rules.Count > 0)
        {
            var rules = body.AddBlock("rules");
            foreach (var key in OrderRules(g.Rules.Keys))
                rules.Add(key, g.Rules[key] ? "yes" : "no");
        }

        if (g.CanHostGovernmentInExile is { } host)
            body.Add("can_host_government_in_exile", host ? "yes" : "no");
        if (g.CanCollaborate is { } collaborate)
            body.Add("can_collaborate", collaborate ? "yes" : "no");
        if (g.AiBehaviour.Length > 0)
            body.Add(g.AiBehaviour, "yes");
        if (g.WarImpactOnWorldTension is { } war)
            body.Add("war_impact_on_world_tension", Number(war));
        if (g.FactionImpactOnWorldTension is { } faction)
            body.Add("faction_impact_on_world_tension", Number(faction));

        AppendScript(body, g.ExtraScript);
        return body;
    }

    // known rules in the game's order, then any others alphabetically
    public static IEnumerable<string> OrderRules(IEnumerable<string> keys)
    {
        var all = keys.ToList();
        return IdeologyGroup.KnownRules.Where(all.Contains)
            .Concat(all.Where(k => !IdeologyGroup.KnownRules.Contains(k)).OrderBy(k => k, StringComparer.Ordinal));
    }

    // The extra script must parse; callers validate it before storing (see TryParseScript).
    private static void AppendScript(PdxBlock target, string script)
    {
        if (string.IsNullOrWhiteSpace(script))
            return;

        if (PdxParser.TryParse(script, out var parsed, out _))
            target.Entries.AddRange(parsed.Entries);
    }

    public static bool TryParseScript(string script, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(script))
            return true;

        if (PdxParser.TryParse(script, out _, out var ex))
            return true;

        error = ex.Message;
        return false;
    }

    private static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private static bool? YesNo(PdxValue value) => value is PdxScalar s ? s.IsYes ? true : s.IsNo ? false : null : null;

    private static bool TryReadColor(PdxBlock block, out Rgb rgb)
    {
        rgb = default;
        if (block.Tag is not null and not "rgb")
            return false;

        var parts = block.Entries.Where(e => e.IsBare).Select(e => e.Value).OfType<PdxScalar>().ToList();
        if (parts.Count != 3 || block.Entries.Count != 3)
            return false;

        var values = new int[3];
        for (int i = 0; i < 3; i++)
        {
            if (!parts[i].TryGetInt(out values[i]) || values[i] is < 0 or > 255)
                return false;
        }

        rgb = new Rgb((byte)values[0], (byte)values[1], (byte)values[2]);
        return true;
    }
}
