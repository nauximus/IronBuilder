using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// Reads the unit files a mod's history file loads into the country's starting forces, and takes
// the lines that load them out of the history. What the page can't show stays as script.
internal static class ForcesImporter
{
    public static void Import(string folder, Country country, PdxBlock history, List<string> warnings)
    {
        // the country's army: set_oob or oob on its own line
        if (history.Entries.LastOrDefault(e => e.Key is "oob" or "set_oob" && e.Value is PdxScalar) is { } land
            && Read(folder, ((PdxScalar)land.Value).Text, country, warnings) is { } army)
        {
            Take(army, country.Forces, ForceScript.Land);
            history.Entries.RemoveAll(e => e.Key is "oob" or "set_oob" && e.Value is PdxScalar);
        }
        TakeSwitch(folder, country, history, "set_naval_oob", GameForces.NavalDlc, ForceScript.Naval, warnings);
        TakeSwitch(folder, country, history, "set_air_oob", GameForces.AirDlc, ForceScript.Air, warnings);
    }

    private enum ForceScript { Land, Naval, Air }

    // "set_naval_oob = x" on its own, or the pair of an if with the DLC and its else
    private static void TakeSwitch(string folder, Country country, PdxBlock history, string effect, string dlc,
        ForceScript script, List<string> warnings)
    {
        if (history.Entries.FirstOrDefault(e => e.Key == effect && e.Value is PdxScalar) is { } plain)
        {
            if (Read(folder, ((PdxScalar)plain.Value).Text, country, warnings) is { } read)
            {
                Take(read, country.Forces, script);
                history.Entries.Remove(plain);
            }
            return;
        }

        for (int i = 0; i < history.Entries.Count; i++)
        {
            if (history.Entries[i] is not { Key: "if", Value: PdxBlock block }
                || block.GetBlock("limit") is not { Entries: [{ Key: "has_dlc", Value: PdxScalar condition }] } || condition.Text != dlc
                || block.GetString(effect) is not { } file || Read(folder, file, country, warnings) is not { } read)
                continue;

            Take(read, country.Forces, script);
            block.RemoveAll(effect);
            var inner = block.Find("else");
            var sibling = inner is null && i + 1 < history.Entries.Count && history.Entries[i + 1].Key == "else" ? history.Entries[i + 1] : null;
            if ((inner ?? sibling)?.Value is PdxBlock otherwise)
            {
                if (otherwise.GetString(effect) is { } old)
                {
                    otherwise.RemoveAll(effect);
                    if (!IsGenerated(folder, old))
                        warnings.Add($"{country.Tag}: history/units/{old}.txt, for players without {dlc}, was not imported; export makes one from {file}.txt.");
                }
                if (otherwise.Entries.Count == 0)
                {
                    block.Entries.Remove(inner!);
                    history.Entries.Remove(sibling!);
                }
            }
            if (block.Entries.All(e => e.Key == "limit") && (sibling is null || !history.Entries.Contains(sibling)))
                history.Entries.Remove(history.Entries[i]);
            return;
        }
    }

    // a file export made, and will make again
    private static bool IsGenerated(string folder, string name)
    {
        try
        {
            return File.ReadLines(Path.Combine(folder, "history", "units", name + ".txt")).FirstOrDefault() == CountryExporter.GeneratedMarker;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    private static PdxBlock? Read(string folder, string name, Country country, List<string> warnings)
    {
        var dir = Path.Combine(folder, "history", "units");
        if (name.Contains("..") || name.Contains('/') || name.Contains('\\') || !Directory.Exists(dir)
            || Directory.EnumerateFiles(dir, "*.txt").FirstOrDefault(f =>
                string.Equals(Path.GetFileNameWithoutExtension(f), name, StringComparison.OrdinalIgnoreCase)) is not { } file)
        {
            warnings.Add($"{country.Tag}: its history loads history/units/{name}.txt, which the mod doesn't have.");
            return null;
        }
        try
        {
            return PdxParser.ParseFile(file);
        }
        catch (Exception ex) when (ex is PdxParseException or IOException or UnauthorizedAccessException)
        {
            warnings.Add($"history/units/{name}.txt: {ex.Message}");
            return null;
        }
    }

    // ---------------- One unit file ----------------

    private static void Take(PdxBlock root, StartingForces forces, ForceScript script)
    {
        var rest = new PdxBlock();
        foreach (var entry in root.Entries)
        {
            if (entry is { Key: "division_template", Value: PdxBlock template })
                forces.Templates.Add(ReadTemplate(template));
            else if (entry is { Key: "units", Value: PdxBlock units })
            {
                var left = new PdxBlock();
                foreach (var unit in units.Entries)
                {
                    if (unit is { Key: "division", Value: PdxBlock division } && division.GetInt("location") != null)
                        forces.Divisions.Add(ReadDivision(division));
                    else if (unit is { Key: "fleet", Value: PdxBlock fleet })
                        forces.Fleets.Add(ReadFleet(fleet));
                    else
                        left.Entries.Add(unit);
                }
                if (left.Entries.Count > 0)
                    rest.Entries.Add(new PdxEntry("units", left));
            }
            else if (entry is { Key: "air_wings", Value: PdxBlock wings } && TakeWings(wings, forces) is var other)
            {
                if (other.Entries.Count > 0)
                    rest.Entries.Add(new PdxEntry("air_wings", other));
            }
            else
                rest.Entries.Add(entry);
        }
        foreach (var entry in rest.Entries)
            entry.LeadingComments.RemoveAll(c => c.TrimStart('#').Trim() == CountryExporter.GeneratedMarker.TrimStart('#').Trim());
        var text = Text(rest);
        switch (script)
        {
            case ForceScript.Land: forces.LandScript = Join(forces.LandScript, text); break;
            case ForceScript.Naval: forces.NavalScript = Join(forces.NavalScript, text); break;
            default: forces.AirScript = Join(forces.AirScript, text); break;
        }
    }

    private static string Join(string a, string b) => a.Length == 0 ? b : b.Length == 0 ? a : a + "\n" + b;

    private static string Text(PdxBlock block) => block.Entries.Count == 0 ? "" : PdxWriter.Write(block).TrimEnd();

    // the entries whose keys are not among these
    private static string Others(PdxBlock block, params string[] known)
    {
        var rest = new PdxBlock();
        rest.Entries.AddRange(block.Entries.Where(e => !known.Contains(e.Key)));
        return Text(rest);
    }

    private static double Number(PdxBlock block, string key, double missing) =>
        block.Find(key)?.Value is PdxScalar s && s.TryGetDouble(out var v) ? v : missing;

    private static DivisionTemplate ReadTemplate(PdxBlock b)
    {
        static List<UnitSlot> Grid(PdxBlock? grid) => (grid?.Entries ?? new()).Where(e => e is { Key: not null, Value: PdxBlock })
            .Select(e => new UnitSlot(e.Key!, ((PdxBlock)e.Value).GetInt("x") ?? 0, ((PdxBlock)e.Value).GetInt("y") ?? 0)).ToList();

        return new DivisionTemplate
        {
            Name = b.GetString("name") ?? "",
            NameGroup = b.GetString("division_names_group") ?? "",
            IsLocked = b.Find("is_locked")?.Value is PdxScalar { IsYes: true },
            Priority = b.GetInt("priority"),
            Regiments = Grid(b.GetBlock("regiments")),
            Support = Grid(b.GetBlock("support")),
            RegimentalSupport = Grid(b.GetBlock("regimental_support")),
            Script = Others(b, "name", "division_names_group", "is_locked", "priority", "regiments", "support", "regimental_support"),
        };
    }

    private static StartingDivision ReadDivision(PdxBlock b)
    {
        var order = b.GetBlock("division_name");
        // a name in a form of its own stays as script
        var known = order is null || order.Entries.All(e => e.Key is "is_name_ordered" or "name_order") && order.GetInt("name_order") != null;
        var keys = new[] { "name", "location", "division_template", "start_experience_factor", "start_equipment_factor" };
        return new StartingDivision
        {
            Template = b.GetString("division_template") ?? "",
            Province = b.GetInt("location") ?? 0,
            Name = b.GetString("name") ?? "",
            NameOrder = known ? order?.GetInt("name_order") : null,
            Experience = Number(b, "start_experience_factor", 0),
            Equipment = Number(b, "start_equipment_factor", 1),
            Script = Others(b, known ? keys.Append("division_name").ToArray() : keys),
        };
    }

    private static StartingFleet ReadFleet(PdxBlock b) => new()
    {
        Name = b.GetString("name") ?? "",
        NavalBase = b.GetInt("naval_base") ?? 0,
        TaskForces = b.FindAll("task_force").Select(e => e.Value).OfType<PdxBlock>().Select(t => new StartingTaskForce
        {
            Name = t.GetString("name") ?? "",
            Location = t.GetInt("location") is { } at && at != b.GetInt("naval_base") ? at : 0,
            Ships = t.FindAll("ship").Where(IsShip).Select(e => ReadShip((PdxBlock)e.Value)).ToList(),
            Script = Others(new PdxBlockView(t).Without(e => e.Key == "ship" && IsShip(e)), "name", "location"),
        }).ToList(),
        Script = Others(b, "name", "naval_base", "task_force"),
    };

    private static bool IsShip(PdxEntry e) => e.Value is PdxBlock b && b.GetString("definition") != null
        && b.GetBlock("equipment") is { Entries: [{ Key: not null, Value: PdxBlock }] };

    private static StartingShip ReadShip(PdxBlock b)
    {
        var equipment = b.GetBlock("equipment")!.Entries[0];
        return new StartingShip
        {
            Name = b.GetString("name") ?? "",
            Type = b.GetString("definition")!,
            Hull = equipment.Key!,
            Design = ((PdxBlock)equipment.Value).GetString("version_name") ?? "",
            Experience = Number(b, "start_experience_factor", 0),
            Pride = b.Find("pride_of_the_fleet")?.Value is PdxScalar { IsYes: true },
            Script = Others(b, "name", "definition", "equipment", "start_experience_factor", "pride_of_the_fleet"),
        };
    }

    // what isn't a plain wing is returned
    private static PdxBlock TakeWings(PdxBlock places, StartingForces forces)
    {
        var rest = new PdxBlock();
        foreach (var place in places.Entries)
        {
            if (place is not { Key: { } where, Value: PdxBlock wings })
            {
                rest.Entries.Add(place);
                continue;
            }
            StartingAirWing? last = null;
            var left = new PdxBlock();
            foreach (var e in wings.Entries)
            {
                if (e is { Key: { } plane, Value: PdxBlock b } && b.GetInt("amount") is { } amount)
                    forces.AirWings.Add(last = new StartingAirWing
                    {
                        Location = where, Plane = plane, Amount = amount, Design = b.GetString("version_name") ?? "",
                        Script = Others(b, "owner", "amount", "version_name"),
                    });
                // a wing's name comes after it
                else if (e is { Key: "name", Value: PdxScalar name } && last is { Name: "" })
                    last.Name = name.Text;
                else
                    left.Entries.Add(e);
            }
            if (left.Entries.Count > 0)
                rest.Entries.Add(new PdxEntry(where, left) { KeyQuoted = place.KeyQuoted });
        }
        return rest;
    }

    private sealed record PdxBlockView(PdxBlock Block)
    {
        public PdxBlock Without(Func<PdxEntry, bool> drop)
        {
            var copy = new PdxBlock();
            copy.Entries.AddRange(Block.Entries.Where(e => !drop(e)));
            return copy;
        }
    }
}
