using HOI4Builder.Core.Map;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// Where forces can be placed: every province's state, its owner, naval bases and air bases.
public sealed class ForcePlaces
{
    private readonly Dictionary<int, StateInfo> _stateOf = new();
    private readonly Dictionary<int, StateOwnership> _owners = new();
    private readonly HashSet<int> _navalBases = new();
    private readonly Dictionary<int, int> _airBases = new();

    public ForcePlaces(ModProject project)
    {
        var index = BaseGameIndex.For(project);
        States = StateCatalog.All(project, index);
        foreach (var state in States.Values)
        {
            foreach (var p in state.Provinces)
                _stateOf[p] = state;
            if (StateEditing.Effective(project, state) is { } ownership)
                _owners[state.Id] = ownership;
            var details = StateDetailsEditing.Effective(project, state);
            foreach (var b in details.ProvinceBuildings.Where(b => b.Type == "naval_base"))
                _navalBases.Add(b.Province);
            if (details.LevelOf("air_base") is var level and > 0)
                _airBases[state.Id] = level;
        }
        // provinces the project moved to another state, or to none
        foreach (var (province, state) in project.MapEdits.ProvinceState)
        {
            if (States.TryGetValue(state, out var info))
                _stateOf[province] = info;
            else
                _stateOf.Remove(province);
        }
        NewProvinces = project.MapEdits.Definitions;
    }

    public IReadOnlyDictionary<int, StateInfo> States { get; }
    private Dictionary<int, ProvinceDefinition> NewProvinces { get; }

    public bool IsEmpty => States.Count == 0;

    public StateInfo? StateOf(int province) => _stateOf.GetValueOrDefault(province);
    public string? ControllerOf(StateInfo state) => _owners.GetValueOrDefault(state.Id)?.EffectiveController;
    public bool HasNavalBase(int province) => _navalBases.Contains(province);
    public int AirBaseOf(StateInfo state) => _airBases.GetValueOrDefault(state.Id);

    public IEnumerable<int> ProvincesOf(string tag) => _stateOf.Where(p => ControllerOf(p.Value) == tag).Select(p => p.Key).OrderBy(p => p);
    public IEnumerable<StateInfo> StatesOf(string tag) => States.Values.Where(s => ControllerOf(s) == tag).OrderBy(s => s.Id);

    // why a division or fleet of the country can't start in the province; null when it can
    public string? Problem(int province, string tag)
    {
        if (province <= 0)
            return "no province";
        if (NewProvinces.TryGetValue(province, out var d) && d.Kind != ProvinceKind.Land || StateOf(province) is null)
            return $"province {province}, which is sea, part of no state or missing from the map";
        var state = StateOf(province)!;
        return ControllerOf(state) == tag ? null : $"province {province} in {state.Name}, which {tag} doesn't control";
    }
}

// Checks starting forces. Runs after every edit, so countries without any cost nothing.
public static class ForcesHealth
{
    internal static void Check(ModProject project, List<HealthIssue> issues)
    {
        var countries = project.Countries.Where(c => !c.Forces.IsEmpty).ToList();
        if (countries.Count == 0)
            return;

        var places = new ForcePlaces(project);
        var game = GameForces.For(project);
        foreach (var country in countries)
            new Checker(project, country, places, game, issues).Run(IsSkipped(project, country));
    }

    public static bool IsSkipped(ModProject project, Country country) => CountryExporter.IsExistingTag(project, country.Tag);

    private sealed class Checker
    {
        private readonly ModProject _project;
        private readonly Country _country;
        private readonly ForcePlaces _places;
        private readonly GameForces _game;
        private readonly List<HealthIssue> _issues;
        private readonly HashSet<string> _said = new(StringComparer.Ordinal);

        public Checker(ModProject project, Country country, ForcePlaces places, GameForces game, List<HealthIssue> issues)
        {
            _project = project;
            _country = country;
            _places = places;
            _game = game;
            _issues = issues;
        }

        private StartingForces Forces => _country.Forces;
        private string Tag => _country.Tag;

        // each problem once, at the first item that has it
        private void Add(HealthSeverity severity, string message, ForcesPart part, int index = -1, int group = -1)
        {
            if (_said.Add(message))
                _issues.Add(new HealthIssue(severity, message, new HealthTarget(HealthArea.Forces, Tag, ForcesPart: part, ForcesIndex: index, ForcesGroup: group)));
        }

        private void Error(string m, ForcesPart part, int index = -1, int group = -1) => Add(HealthSeverity.Error, m, part, index, group);
        private void Warn(string m, ForcesPart part, int index = -1, int group = -1) => Add(HealthSeverity.Warning, m, part, index, group);

        public void Run(bool skipped)
        {
            if (skipped)
                Warn($"{Tag} is one of the game's countries, so its starting forces are not exported.", ForcesPart.Templates);

            var techs = KnownTechnologies();
            Templates(techs);
            Divisions();
            Navy(techs);
            Air(techs);
            Scripts();
        }

        // the starting technologies, and any the history script or the name-given designs mention
        private HashSet<string> KnownTechnologies()
        {
            var known = _country.StartingTechnologies.ToHashSet(StringComparer.Ordinal);
            if (PdxParser.TryParse(_country.HistoryScript, out var root, out _))
                Collect(root);
            return known;

            void Collect(PdxBlock block)
            {
                foreach (var entry in block.Entries)
                {
                    if (entry.Value is not PdxBlock child || entry.Key is { Length: > 0 } key && char.IsDigit(key[0]))
                        continue;
                    if (entry.Key == "set_technology")
                        known.UnionWith(child.Entries.Select(e => e.Key).OfType<string>());
                    else
                        Collect(child);
                }
            }
        }

        private void Templates(HashSet<string> techs)
        {
            foreach (var twice in Forces.Templates.GroupBy(t => t.Name).Where(g => g.Count() > 1))
                Error($"{Tag} has {twice.Count()} division templates called {twice.Key}.", ForcesPart.Templates, Forces.Templates.IndexOf(twice.Last()));

            for (int i = 0; i < Forces.Templates.Count; i++)
            {
                var t = Forces.Templates[i];
                var what = $"{Tag}'s template {t.Name}";
                if (string.IsNullOrWhiteSpace(t.Name))
                    Error($"{Tag} has a division template without a name.", ForcesPart.Templates, i);
                if (t.Regiments.Count == 0)
                    Error($"{what} has no battalions.", ForcesPart.Templates, i);

                if (t.Regiments.Any(s => s.X is < 0 or >= DivisionTemplate.Columns || s.Y is < 0 or >= DivisionTemplate.Rows))
                    Error($"{what} is larger than the division designer's {DivisionTemplate.Columns} by {DivisionTemplate.Rows} battalions.", ForcesPart.Templates, i);
                if (t.Support.Any(s => s.X != 0 || s.Y is < 0 or >= DivisionTemplate.SupportRows))
                    Error($"{what} has more than {DivisionTemplate.SupportRows} support companies.", ForcesPart.Templates, i);
                if (t.RegimentalSupport.Any(s => s.Y != 0 || s.X is < 0 or >= DivisionTemplate.Columns))
                    Error($"{what} has more regimental support than the game has room for.", ForcesPart.Templates, i);
                foreach (var s in t.RegimentalSupport)
                    if (t.Regiments.Count(r => r.X == s.X) < DivisionTemplate.BattalionsForRegimentalSupport)
                        Warn($"{what} has regimental support in regiment {s.X + 1}, which needs {DivisionTemplate.BattalionsForRegimentalSupport} battalions.", ForcesPart.Templates, i);
                foreach (var twice in t.Support.GroupBy(s => s.Type).Where(g => g.Count() > 1))
                    Warn($"{what} has the support company {twice.Key} more than once.", ForcesPart.Templates, i);
                if (new[] { t.Regiments, t.Support, t.RegimentalSupport }.Any(l => l.GroupBy(s => (s.X, s.Y)).Any(g => g.Count() > 1)))
                    Error($"{what} has two units in the same place.", ForcesPart.Templates, i);

                if (_game.Units.Count == 0)
                    continue;
                foreach (var (list, kind, label) in new[]
                         {
                             (t.Regiments, UnitKind.Battalion, "battalion"), (t.Support, UnitKind.Support, "support company"),
                             (t.RegimentalSupport, UnitKind.RegimentalSupport, "regimental support"),
                         })
                    foreach (var type in list.Select(s => s.Type).Distinct())
                    {
                        if (_game.Unit(type) is not { } unit)
                            Error($"{what} uses {type}, which is not a unit type in the game.", ForcesPart.Templates, i);
                        else if (unit.Kind != kind || unit.IsHq)
                            Warn($"{what} uses {type} as a {label}, which the game doesn't list it as.", ForcesPart.Templates, i);
                        else if (unit.NeedsTechnology && Missing(techs, type) is { } tech)
                            Warn($"{what} uses {type}, but {Tag} doesn't start with its technology ({tech}).", ForcesPart.Templates, i);
                    }
            }
        }

        // the technologies that would unlock it, when the country has none of them
        private string? Missing(HashSet<string> techs, string id) =>
            ProjectTechnologies.Unlocking(_project, id) is { Count: > 0 } needed && !needed.Any(techs.Contains) ? string.Join(" or ", needed.Take(3)) : null;

        private void Divisions()
        {
            var names = Forces.Templates.Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
            for (int i = 0; i < Forces.Divisions.Count; i++)
            {
                var d = Forces.Divisions[i];
                if (!names.Contains(d.Template))
                    Error($"{Tag} has divisions of {(d.Template.Length == 0 ? "no template" : $"the template {d.Template}, which it doesn't have")}.", ForcesPart.Divisions, i);
                if (d.Province <= 0)
                    Error($"{Tag} has divisions without a province.", ForcesPart.Divisions, i);
                else if (!_places.IsEmpty && _places.Problem(d.Province, Tag) is { } problem)
                    Warn($"{Tag} has divisions in {problem}.", ForcesPart.Divisions, i);
            }
        }

        private void Navy(HashSet<string> techs)
        {
            for (int f = 0; f < Forces.Fleets.Count; f++)
            {
                var fleet = Forces.Fleets[f];
                if (fleet.TaskForces.Sum(t => t.Ships.Count) == 0)
                    Warn($"{Tag}'s fleet {fleet.Name} has no ships.", ForcesPart.Navy, f);
                if (fleet.NavalBase <= 0)
                    Error($"{Tag}'s fleet {fleet.Name} has no naval base.", ForcesPart.Navy, f);
                else
                    Base(fleet.NavalBase, $"{Tag}'s fleet {fleet.Name}", f, -1);

                for (int t = 0; t < fleet.TaskForces.Count; t++)
                {
                    var force = fleet.TaskForces[t];
                    if (force.Location > 0)
                        Base(force.Location, $"{Tag}'s task force {force.Name}", f, t);
                    foreach (var ship in force.Ships)
                        Ship(ship, techs, f, t);
                }
            }
            if (_game.Units.Count > 0)
                foreach (var twice in ForcesExporter.ShipNames(_project, Forces).GroupBy(n => n.Name).Where(g => g.Count() > 1))
                    Warn($"{Tag} has {twice.Count()} ships called {twice.Key}.", ForcesPart.Navy);
        }

        private void Base(int province, string what, int fleet, int force)
        {
            if (_places.IsEmpty)
                return;
            if (_places.Problem(province, Tag) is { } problem)
                Warn($"{what} is based in {problem}.", ForcesPart.Navy, fleet, force);
            else if (!_places.HasNavalBase(province))
                Error($"{what} is based in province {province} in {_places.StateOf(province)!.Name}, which has no naval base.", ForcesPart.Navy, fleet, force);
        }

        private void Ship(StartingShip ship, HashSet<string> techs, int fleet, int force)
        {
            if (!_game.HasEquipment)
                return;
            var hull = _game.WithDlc(ship.Hull);
            var own = IsOwnEquipment(hull);
            if (_game.Unit(ship.Type) is not { Kind: UnitKind.Ship })
                Error($"{Tag} has ships of the type {ship.Type}, which the game doesn't have.", ForcesPart.Navy, fleet, force);
            if (ship.Hull.Length == 0)
                Error($"{Tag} has ships without a hull; they are not exported.", ForcesPart.Navy, fleet, force);
            else if (own)
            {
                // the mod's own hull, from the Equipment page, which checks it there
            }
            else if (!_game.IsHull(hull))
                Error($"{Tag} has ships with the hull {ship.Hull}, which the game doesn't have.", ForcesPart.Navy, fleet, force);
            else if (_game.Unit(ship.Type)?.Needs is { Count: > 0 } needs && _game.ArchetypeOf(hull) is { } archetype && !needs.ContainsKey(archetype))
                Error($"{Tag} has ships that are a {ship.Type} with the hull {ship.Hull}, which is for another type.", ForcesPart.Navy, fleet, force);
            else
                Tech(techs, hull, _game.OldShip(ship.Type, ship.Hull), GameForces.NavalDlc, "ships", ForcesPart.Navy, fleet, force);
            if (ship.Design.Length > 0 && !HasDesign(ship.Design) && !ship.Script.Contains("creator", StringComparison.Ordinal))
                Warn($"{Tag} has ships of the design {ship.Design}, which its extra history script doesn't make.", ForcesPart.Navy, fleet, force);
            else if (ship.Design.Length == 0 && hull.StartsWith("ship_hull_", StringComparison.Ordinal) && _game.IsHull(hull) && _game.ShipDesign(ship.Type, hull) is null)
                Warn($"{Tag} has ships of {hull}, which the game's files have no design for. Make one in its extra history script and name it here.", ForcesPart.Navy, fleet, force);
        }

        private bool IsOwnEquipment(string id) => _project.Equipment.Any(e => e.Id == id && !e.IsGame);

        // made in the extra history script, or on the Equipment page
        private bool HasDesign(string name) => _country.Variants.Any(v => v.Name == name)
            || _country.HistoryScript.Contains($"\"{name}\"", StringComparison.Ordinal)
            || _country.HistoryScript.Contains($"name = {name}", StringComparison.Ordinal);

        private void Tech(HashSet<string> techs, string id, string? old, string dlc, string what, ForcesPart part, int index, int group = -1)
        {
            var missing = Missing(techs, id);
            if (missing != null)
                Warn($"{Tag} has {what} of {id}, but doesn't start with its technology ({missing}).", part, index, group);
            else if (old != null && old != id && Missing(techs, old) is { } missingOld)
                Warn($"{Tag} has {what} of {id}. Without {dlc} they are {old}, and {Tag} doesn't start with its technology ({missingOld}).", part, index, group);
        }

        private void Air(HashSet<string> techs)
        {
            var carriers = Forces.Ships.Any(s => s.Type == "carrier")
                ? ForcesExporter.ShipNames(_project, Forces).Where(n => n.Ship.Type == "carrier").Select(n => n.Name).ToHashSet(StringComparer.Ordinal)
                : new HashSet<string>();
            var perState = new Dictionary<int, int>();
            for (int i = 0; i < Forces.AirWings.Count; i++)
            {
                var wing = Forces.AirWings[i];
                if (wing.Location.Length == 0)
                    Error($"{Tag} has air wings without a state or carrier.", ForcesPart.Air, i);
                else if (wing.StateId is not { } id)
                {
                    if (!carriers.Contains(wing.Location))
                        Error($"{Tag} has air wings on the carrier {wing.Location}, which it doesn't have.", ForcesPart.Air, i);
                    else if (!_game.IsCarrierPlane(wing.Plane) && wing.Plane.Length > 0)
                        Warn($"{Tag} has {wing.Plane} on the carrier {wing.Location}; carriers take the planes whose ids start with cv_.", ForcesPart.Air, i);
                }
                else if (!_places.IsEmpty)
                {
                    perState[id] = perState.GetValueOrDefault(id) + wing.Amount;
                    if (!_places.States.TryGetValue(id, out var state))
                        Error($"{Tag} has air wings in state {id}, which doesn't exist.", ForcesPart.Air, i);
                    else if (_places.ControllerOf(state) != Tag)
                        Warn($"{Tag} has air wings in {state.Name} ({id}), which it doesn't control.", ForcesPart.Air, i);
                    else if (_places.AirBaseOf(state) == 0)
                        Error($"{Tag} has air wings in {state.Name} ({id}), which has no air base.", ForcesPart.Air, i);
                    else if (perState[id] > _places.AirBaseOf(state) * 200)
                        Warn($"{Tag} has more planes in {state.Name} ({id}) than its air base holds ({_places.AirBaseOf(state) * 200}).", ForcesPart.Air, i);
                }

                if (wing.Amount <= 0)
                    Warn($"{Tag} has air wings without planes.", ForcesPart.Air, i);
                if (!_game.HasEquipment)
                    continue;
                if (IsOwnEquipment(wing.Plane))
                {
                    // the mod's own plane, from the Equipment page, which checks it there
                }
                else if (!_game.Planes.Contains(wing.Plane))
                    Error(wing.Plane.Length == 0 ? $"{Tag} has air wings without a plane." : $"{Tag} has air wings of {wing.Plane}, which the game doesn't have.", ForcesPart.Air, i);
                else
                    Tech(techs, _game.WithDlc(wing.Plane), _game.OldPlane(wing.Plane), GameForces.AirDlc, "planes", ForcesPart.Air, i);
                // another country's design has a creator
                if (wing.Design.Length > 0 && !HasDesign(wing.Design) && !wing.Script.Contains("creator", StringComparison.Ordinal))
                    Warn($"{Tag} has planes of the design {wing.Design}, which its extra history script doesn't make.", ForcesPart.Air, i);
                else if (wing.Design.Length == 0 && _game.Planes.Contains(wing.Plane) && _game.WithDlc(wing.Plane) is var frame
                         && frame.Contains("_airframe") && _game.PlaneDesign(frame) is null)
                    Warn($"{Tag} has planes of {frame}, which the game's files have no design for. Make one in its extra history script and name it here.", ForcesPart.Air, i);
            }
        }

        private void Scripts()
        {
            foreach (var (script, what) in new[] { (Forces.LandScript, "army"), (Forces.NavalScript, "navy"), (Forces.AirScript, "air") })
                if (script.Length > 0 && !PdxParser.TryParse(script, out _, out var error))
                    Warn($"{Tag}'s extra {what} script does not parse ({error.Message}), so export leaves it out.", ForcesPart.Script);

            // it comes after the page's own lines, so it would win; other dates' are another matter
            if (_country.HistoryScript.Contains("oob", StringComparison.Ordinal) && PdxParser.TryParse(_country.HistoryScript, out var root, out _))
                foreach (var word in Loads(root).Distinct())
                    if (word switch { "set_naval_oob" => Forces.HasNavy, "set_air_oob" => Forces.HasAir, _ => Forces.HasLand })
                        Warn($"{Tag}'s extra history script has {word}, which can replace the forces made here.", ForcesPart.Script);

            static IEnumerable<string> Loads(PdxBlock block) => block.Entries.SelectMany(e => e switch
            {
                { Key: "oob" or "set_oob" or "set_naval_oob" or "set_air_oob", Value: PdxScalar } => new[] { e.Key },
                { Key: { Length: > 0 } key, Value: PdxBlock inner } when !char.IsDigit(key[0]) => Loads(inner),
                _ => Array.Empty<string>(),
            });
        }
    }
}
