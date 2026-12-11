using System.Globalization;
using System.Text;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// Writes a country's starting forces:
//   history/units/<TAG>_<mod>.txt            division templates and divisions
//   history/units/<TAG>_<mod>_naval_mtg.txt  ships for the game with Man the Guns, and _naval_legacy without
//   history/units/<TAG>_<mod>_air_bba.txt    planes with By Blood Alone, and _air_legacy without
// and the lines of the country's history file that load them.
public static class ForcesExporter
{
    internal const string DesignNote = "# Designs made by IronBuilder for ships and planes without one";

    public static string FileName(ModProject project, Country country, string suffix = "") => $"{country.Tag}_{project.ModId}{suffix}";

    private static string PathOf(ModProject project, Country country, string suffix) =>
        $"history/units/{FileName(project, country, suffix)}.txt";

    public static IReadOnlyList<ExportFile> BuildFiles(ModProject project, Country country, List<string> warnings)
    {
        var files = new List<ExportFile>();
        var forces = country.Forces;
        if (forces.IsEmpty)
            return files;

        // the byte order mark is what makes the game read accented names right, as in its own files
        void Add(string suffix, string text) =>
            files.Add(new ExportFile(PathOf(project, country, suffix), CountryExporter.GeneratedMarker + "\n" + text, true));

        if (forces.HasLand)
            Add("", Land(country, warnings));
        if (forces.HasNavy)
        {
            Add("_naval_mtg", Navy(project, country, true, warnings));
            Add("_naval_legacy", Navy(project, country, false, warnings));
        }
        if (forces.HasAir)
        {
            Add("_air_bba", Air(project, country, true, warnings));
            Add("_air_legacy", Air(project, country, false, warnings));
        }
        return files;
    }

    // The history lines that load the files; empty without forces.
    public static string History(ModProject project, Country country)
    {
        var forces = country.Forces;
        var sb = new StringBuilder();
        if (forces.HasLand)
            sb.Append($"set_oob = \"{FileName(project, country)}\"\n");
        if (forces.HasNavy)
            Switch("set_naval_oob", GameForces.NavalDlc, "_naval_mtg", "_naval_legacy");
        if (forces.HasAir)
            Switch("set_air_oob", GameForces.AirDlc, "_air_bba", "_air_legacy");

        Designs(GameForces.NavalDlc, ShipDesigns(project, country).Values);
        Designs(GameForces.AirDlc, PlaneDesigns(project, country).Values);
        return sb.ToString();

        void Switch(string effect, string dlc, string with, string without) => sb.Append(
            $"if = {{\n\tlimit = {{ has_dlc = \"{dlc}\" }}\n\t{effect} = \"{FileName(project, country, with)}\"\n" +
            $"\telse = {{\n\t\t{effect} = \"{FileName(project, country, without)}\"\n\t}}\n}}\n");

        void Designs(string dlc, IEnumerable<(string Type, EquipmentDesign Design)> designs)
        {
            var list = designs.DistinctBy(d => (d.Type, d.Design.Name)).ToList();
            if (list.Count == 0)
                return;
            sb.Append($"{DesignNote}\nif = {{\n\tlimit = {{ has_dlc = \"{dlc}\" }}\n");
            foreach (var (type, design) in list)
            {
                sb.Append($"\tcreate_equipment_variant = {{\n\t\tname = {Quote(design.Name)}\n\t\ttype = {type}\n\t\tallow_without_tech = yes\n\t\tmodules = {{\n");
                foreach (var (slot, module) in design.Modules)
                    sb.Append($"\t\t\t{slot} = {module}\n");
                sb.Append("\t\t}\n\t}\n");
            }
            sb.Append("}\n");
        }
    }

    // the designs export makes, for ships that don't name one: (type, hull) -> design
    private static Dictionary<(string, string), (string Type, EquipmentDesign Design)> ShipDesigns(ModProject project, Country country)
    {
        var game = GameForces.For(project);
        var result = new Dictionary<(string, string), (string, EquipmentDesign)>();
        foreach (var ship in country.Forces.Ships.Where(s => s.Design.Length == 0 && s.Hull.Length > 0))
            if (!result.ContainsKey((ship.Type, ship.Hull)) && game.ShipDesign(ship.Type, game.WithDlc(ship.Hull)) is { } design)
                result[(ship.Type, ship.Hull)] = (game.WithDlc(ship.Hull), design);
        return result;
    }

    private static Dictionary<string, (string Type, EquipmentDesign Design)> PlaneDesigns(ModProject project, Country country)
    {
        var game = GameForces.For(project);
        var result = new Dictionary<string, (string, EquipmentDesign)>(StringComparer.Ordinal);
        foreach (var plane in country.Forces.AirWings.Where(w => w.Design.Length == 0).Select(w => w.Plane).Distinct())
            if (game.PlaneDesign(game.WithDlc(plane)) is { } design)
                result[plane] = (game.WithDlc(plane), design);
        return result;
    }

    // ---------------- Army ----------------

    private static string Land(Country country, List<string> warnings)
    {
        var forces = country.Forces;
        var sb = new StringBuilder();

        foreach (var t in forces.Templates)
        {
            sb.Append($"\ndivision_template = {{\n\tname = {Quote(t.Name)}\n");
            if (t.NameGroup.Length > 0)
                sb.Append($"\tdivision_names_group = {t.NameGroup}\n");
            if (t.IsLocked)
                sb.Append("\tis_locked = yes\n");
            if (t.Priority is { } priority)
                sb.Append($"\tpriority = {priority}\n");
            Grid("regiments", t.Regiments);
            Grid("regimental_support", t.RegimentalSupport);
            Grid("support", t.Support);
            Script(sb, t.Script, 1, $"{country.Tag}'s template {t.Name}", warnings);
            sb.Append("}\n");
        }

        if (forces.Divisions.Count > 0)
        {
            sb.Append("\nunits = {\n");
            var numbers = new DivisionNumbers(forces);
            int unplaced = 0;
            foreach (var d in forces.Divisions)
            {
                var template = forces.Templates.FirstOrDefault(t => t.Name == d.Template);
                if (d.Province <= 0 || template is null && !forces.LandScript.Contains("division_template", StringComparison.Ordinal))
                {
                    unplaced += d.Count;
                    continue;
                }
                for (int i = 0; i < d.Count; i++)
                {
                    sb.Append("\tdivision = {\n");
                    if (d.Name.Length > 0)
                        sb.Append($"\t\tname = {Quote(d.Count > 1 ? $"{d.Name} {i + 1}" : d.Name)}\n");
                    else if (template is { NameGroup.Length: > 0 })
                        sb.Append($"\t\tdivision_name = {{\n\t\t\tis_name_ordered = yes\n\t\t\tname_order = {(d.NameOrder is { } first ? first + i : numbers.Next(template.NameGroup))}\n\t\t}}\n");
                    else
                        sb.Append($"\t\tname = {Quote($"{(d.NameOrder is { } first ? first + i : numbers.Next(d.Template))}. {d.Template}")}\n");
                    sb.Append($"\t\tlocation = {d.Province}\n\t\tdivision_template = {Quote(d.Template)}\n");
                    if (d.Experience > 0)
                        sb.Append($"\t\tstart_experience_factor = {Fraction(d.Experience)}\n");
                    if (d.Equipment < 1)
                        sb.Append($"\t\tstart_equipment_factor = {Fraction(d.Equipment)}\n");
                    Script(sb, d.Script, 2, $"a {d.Template} division of {country.Tag}", i == 0 ? warnings : null);
                    sb.Append("\t}\n");
                }
            }
            sb.Append("}\n");
            if (unplaced > 0)
                warnings.Add($"{unplaced} of {country.Tag}'s divisions were left out: they have no province, or a template it doesn't have.");
        }

        Script(sb, forces.LandScript, 0, $"{country.Tag}'s extra army script", warnings);
        return sb.ToString();

        void Grid(string key, List<UnitSlot> slots)
        {
            if (slots.Count == 0)
                return;
            sb.Append($"\t{key} = {{\n");
            foreach (var s in slots.OrderBy(s => s.X).ThenBy(s => s.Y))
                sb.Append($"\t\t{s.Type} = {{ x = {s.X} y = {s.Y} }}\n");
            sb.Append("\t}\n");
        }
    }

    // the numbers given to divisions without a name, skipping those the user gave
    private sealed class DivisionNumbers
    {
        private readonly Dictionary<string, HashSet<int>> _taken = new(StringComparer.Ordinal);

        public DivisionNumbers(StartingForces forces)
        {
            foreach (var d in forces.Divisions.Where(d => d.Name.Length == 0 && d.NameOrder != null))
            {
                var group = forces.Templates.FirstOrDefault(t => t.Name == d.Template)?.NameGroup;
                var key = string.IsNullOrEmpty(group) ? d.Template : group;
                for (int i = 0; i < d.Count; i++)
                    Taken(key).Add(d.NameOrder!.Value + i);
            }
        }

        private HashSet<int> Taken(string key)
        {
            if (!_taken.TryGetValue(key, out var set))
                _taken[key] = set = new();
            return set;
        }

        public int Next(string key)
        {
            int n = 1;
            while (!Taken(key).Add(n))
                n++;
            return n;
        }
    }

    // ---------------- Navy ----------------

    // The name each ship gets: its own, numbered when there are several, or "Destroyer 3" without one.
    public static IEnumerable<(StartingShip Ship, string Name)> ShipNames(ModProject project, StartingForces forces)
    {
        var game = GameForces.For(project);
        var taken = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var ship in forces.Ships)
            for (int i = 0; i < ship.Count; i++)
            {
                if (ship.Name.Length > 0)
                {
                    yield return (ship, ship.Count > 1 ? $"{ship.Name} {i + 1}" : ship.Name);
                    continue;
                }
                var type = game.Unit(ship.Type)?.Name is { Length: > 0 } name ? name : ship.Type;
                taken[type] = taken.GetValueOrDefault(type) + 1;
                yield return (ship, $"{type} {taken[type]}");
            }
    }

    private static string Navy(ModProject project, Country country, bool withDlc, List<string> warnings)
    {
        var game = GameForces.For(project);
        var forces = country.Forces;
        var designs = withDlc ? ShipDesigns(project, country) : new();
        var names = ShipNames(project, forces).GroupBy(n => n.Ship).ToDictionary(g => g.Key, g => g.Select(n => n.Name).ToList());
        var noOld = new HashSet<string>(StringComparer.Ordinal);
        var sb = new StringBuilder();

        if (forces.Fleets.Count > 0)
            sb.Append("\nunits = {\n");
        foreach (var fleet in forces.Fleets)
        {
            if (fleet.NavalBase <= 0)
            {
                if (withDlc)
                    warnings.Add($"{country.Tag}'s fleet {fleet.Name} was left out: it has no naval base.");
                continue;
            }
            sb.Append($"\tfleet = {{\n\t\tname = {Quote(fleet.Name)}\n\t\tnaval_base = {fleet.NavalBase}\n");
            foreach (var force in fleet.TaskForces)
            {
                sb.Append($"\t\ttask_force = {{\n\t\t\tname = {Quote(force.Name)}\n\t\t\tlocation = {(force.Location > 0 ? force.Location : fleet.NavalBase)}\n");
                foreach (var ship in force.Ships)
                {
                    var equipment = withDlc ? game.WithDlc(ship.Hull) : game.OldShip(ship.Type, ship.Hull);
                    if (string.IsNullOrEmpty(equipment))
                    {
                        if (!withDlc)
                            noOld.Add(ship.Hull);
                        continue;
                    }
                    var design = !withDlc ? "" : ship.Design.Length > 0 ? ship.Design
                        : designs.TryGetValue((ship.Type, ship.Hull), out var made) ? made.Design.Name : "";
                    foreach (var name in names[ship])
                    {
                        sb.Append($"\t\t\tship = {{ name = {Quote(name)} definition = {ship.Type} ");
                        if (ship.Pride && name == names[ship][0])
                            sb.Append("pride_of_the_fleet = yes ");
                        if (ship.Experience > 0)
                            sb.Append($"start_experience_factor = {Fraction(ship.Experience)} ");
                        sb.Append($"equipment = {{ {equipment} = {{ amount = 1 owner = {country.Tag}");
                        if (design.Length > 0)
                            sb.Append($" version_name = {Quote(design)}");
                        sb.Append(" } }");
                        if (ship.Script.Trim().Length > 0)
                        {
                            sb.Append('\n');
                            Script(sb, ship.Script, 4, $"the ship {name} of {country.Tag}", withDlc ? warnings : null);
                            sb.Append("\t\t\t}\n");
                        }
                        else
                            sb.Append(" }\n");
                    }
                }
                Script(sb, force.Script, 3, $"{country.Tag}'s task force {force.Name}", withDlc ? warnings : null);
                sb.Append("\t\t}\n");
            }
            Script(sb, fleet.Script, 2, $"{country.Tag}'s fleet {fleet.Name}", withDlc ? warnings : null);
            sb.Append("\t}\n");
        }
        if (forces.Fleets.Count > 0)
            sb.Append("}\n");

        if (noOld.Count > 0)
            warnings.Add($"{country.Tag}'s ships with {string.Join(", ", noOld)} are left out for players without {GameForces.NavalDlc}.");
        Script(sb, forces.NavalScript, 0, $"{country.Tag}'s extra navy script", withDlc ? warnings : null);
        return sb.ToString();
    }

    // ---------------- Air ----------------

    private static string Air(ModProject project, Country country, bool withDlc, List<string> warnings)
    {
        var game = GameForces.For(project);
        var forces = country.Forces;
        var designs = withDlc ? PlaneDesigns(project, country) : new();
        var noOld = new HashSet<string>(StringComparer.Ordinal);
        var sb = new StringBuilder();

        if (forces.AirWings.Count > 0)
            sb.Append("\nair_wings = {\n");
        foreach (var place in forces.AirWings.Where(w => w.Location.Length > 0 && w.Plane.Length > 0 && w.Amount > 0).GroupBy(w => w.Location))
        {
            sb.Append($"\t{(int.TryParse(place.Key, out var state) ? state.ToString(CultureInfo.InvariantCulture) : Quote(place.Key))} = {{\n");
            foreach (var wing in place)
            {
                var plane = withDlc ? game.WithDlc(wing.Plane) : game.OldPlane(wing.Plane);
                if (string.IsNullOrEmpty(plane))
                {
                    if (!withDlc)
                        noOld.Add(wing.Plane);
                    continue;
                }
                var design = !withDlc ? "" : wing.Design.Length > 0 ? wing.Design
                    : designs.TryGetValue(wing.Plane, out var made) ? made.Design.Name : "";
                sb.Append($"\t\t{plane} = {{\n\t\t\towner = {country.Tag}\n\t\t\tamount = {wing.Amount}\n");
                if (design.Length > 0)
                    sb.Append($"\t\t\tversion_name = {Quote(design)}\n");
                Script(sb, wing.Script, 3, $"an air wing of {country.Tag}", withDlc ? warnings : null);
                sb.Append("\t\t}\n");
                if (wing.Name.Length > 0)
                    sb.Append($"\t\tname = {Quote(wing.Name)}\n");
            }
            sb.Append("\t}\n");
        }
        if (forces.AirWings.Count > 0)
            sb.Append("}\n");

        if (noOld.Count > 0)
            warnings.Add($"{country.Tag}'s planes {string.Join(", ", noOld)} are left out for players without {GameForces.AirDlc}.");
        Script(sb, forces.AirScript, 0, $"{country.Tag}'s extra air script", withDlc ? warnings : null);
        return sb.ToString();
    }

    // ---------------- Text ----------------

    // what export would write, for the page
    public static string Preview(ModProject project, Country country)
    {
        var parts = BuildFiles(project, country, new List<string>()).Select(f => $"# {f.RelativePath}\n{f.Text[(CountryExporter.GeneratedMarker.Length + 1)..].TrimStart('\n')}");
        var history = History(project, country);
        return string.Join("\n", history.Length == 0 ? parts : parts.Prepend($"# in the country's history file\n{history}"));
    }

    private static void Script(StringBuilder sb, string script, int depth, string what, List<string>? warnings)
    {
        if (string.IsNullOrWhiteSpace(script))
            return;
        if (!PdxParser.TryParse(script, out _, out var error))
        {
            warnings?.Add($"The script of {what} was left out because it does not parse: {error.Message}");
            return;
        }
        if (depth == 0)
            sb.Append('\n');
        foreach (var line in script.Replace("\r\n", "\n").Trim('\n').TrimEnd().Split('\n'))
            sb.Append('\t', line.Length == 0 ? 0 : depth).Append(line).Append('\n');
    }

    private static string Fraction(double value) => Math.Clamp(value, 0, 1).ToString("0.###", CultureInfo.InvariantCulture);

    private static string Quote(string text) => "\"" + text.Replace("\"", "'").Replace("\r", "").Replace("\n", " ") + "\"";
}
