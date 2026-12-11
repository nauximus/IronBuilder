namespace HOI4Builder.Core.Projects;

// A country's army, navy and air force when the game starts. Saved inside the country.
public sealed class StartingForces
{
    public List<DivisionTemplate> Templates { get; set; } = new();
    public List<StartingDivision> Divisions { get; set; } = new();
    public List<StartingFleet> Fleets { get; set; } = new();
    public List<StartingAirWing> AirWings { get; set; } = new();

    // anything else for the unit files, kept as written (starting production, for instance)
    public string LandScript { get; set; } = "";
    public string NavalScript { get; set; } = "";
    public string AirScript { get; set; } = "";

    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasLand => Templates.Count > 0 || Divisions.Count > 0 || !string.IsNullOrWhiteSpace(LandScript);
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasNavy => Fleets.Count > 0 || !string.IsNullOrWhiteSpace(NavalScript);
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasAir => AirWings.Count > 0 || !string.IsNullOrWhiteSpace(AirScript);
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsEmpty => !HasLand && !HasNavy && !HasAir;

    [System.Text.Json.Serialization.JsonIgnore]
    public IEnumerable<StartingShip> Ships => Fleets.SelectMany(f => f.TaskForces).SelectMany(t => t.Ships);

    // after reading a project file, which is untrusted: no nulls, no negative counts
    internal StartingForces Cleaned()
    {
        static List<T> Clean<T>(List<T>? list) where T : class => (list ?? new()).Where(x => x is not null).ToList();
        Templates = Clean(Templates);
        Divisions = Clean(Divisions);
        Fleets = Clean(Fleets);
        AirWings = Clean(AirWings);
        LandScript ??= "";
        NavalScript ??= "";
        AirScript ??= "";
        foreach (var t in Templates)
        {
            t.Name ??= "";
            t.NameGroup ??= "";
            t.Script ??= "";
            t.Regiments = Clean(t.Regiments);
            t.Support = Clean(t.Support);
            t.RegimentalSupport = Clean(t.RegimentalSupport);
        }
        foreach (var d in Divisions)
        {
            d.Template ??= "";
            d.Name ??= "";
            d.Script ??= "";
            d.Count = Math.Max(1, d.Count);
        }
        foreach (var f in Fleets)
        {
            f.Name ??= "";
            f.Script ??= "";
            f.TaskForces = Clean(f.TaskForces);
            foreach (var t in f.TaskForces)
            {
                t.Name ??= "";
                t.Script ??= "";
                t.Ships = Clean(t.Ships);
                foreach (var s in t.Ships)
                {
                    s.Name ??= "";
                    s.Type ??= "";
                    s.Hull ??= "";
                    s.Design ??= "";
                    s.Script ??= "";
                    s.Count = Math.Max(1, s.Count);
                }
            }
        }
        foreach (var w in AirWings)
        {
            w.Location ??= "";
            w.Plane ??= "";
            w.Design ??= "";
            w.Name ??= "";
            w.Script ??= "";
        }
        return this;
    }
}

// A battalion or support company and its place in the template's grid.
public sealed record UnitSlot(string Type, int X, int Y);

public sealed class DivisionTemplate
{
    // the game's division designer (common/defines: MAX_DIVISION_BRIGADE_WIDTH and so on)
    public const int Columns = 5;
    public const int Rows = 5;
    public const int SupportRows = 5;
    public const int BattalionsForRegimentalSupport = 3;

    public string Name { get; set; } = "";
    public string NameGroup { get; set; } = "";     // common/units/names_divisions
    public bool IsLocked { get; set; }
    public int? Priority { get; set; }              // 0 to 2: reinforcement priority
    public List<UnitSlot> Regiments { get; set; } = new();
    public List<UnitSlot> Support { get; set; } = new();
    public List<UnitSlot> RegimentalSupport { get; set; } = new();
    public string Script { get; set; } = "";        // other lines of the block

    [System.Text.Json.Serialization.JsonIgnore]
    public IEnumerable<UnitSlot> All => Regiments.Concat(RegimentalSupport).Concat(Support);

    public DivisionTemplate Copy() => new()
    {
        Name = Name, NameGroup = NameGroup, IsLocked = IsLocked, Priority = Priority, Script = Script,
        Regiments = Regiments.ToList(), Support = Support.ToList(), RegimentalSupport = RegimentalSupport.ToList(),
    };
}

// One division, or Count alike in the same place.
public sealed class StartingDivision
{
    public string Template { get; set; } = "";
    public int Province { get; set; }
    public int Count { get; set; } = 1;
    public string Name { get; set; } = "";          // empty: numbered from the template's name group
    public int? NameOrder { get; set; }             // the number in the name group of the first one
    public double Experience { get; set; }          // 0 to 1
    public double Equipment { get; set; } = 1;      // 0 to 1
    public string Script { get; set; } = "";

    public StartingDivision Copy() => (StartingDivision)MemberwiseClone();
}

public sealed class StartingFleet
{
    public string Name { get; set; } = "";
    public int NavalBase { get; set; }
    public List<StartingTaskForce> TaskForces { get; set; } = new();
    public string Script { get; set; } = "";
}

public sealed class StartingTaskForce
{
    public string Name { get; set; } = "";
    public int Location { get; set; }               // 0: at the fleet's base
    public List<StartingShip> Ships { get; set; } = new();
    public string Script { get; set; } = "";
}

// One ship, or Count alike.
public sealed class StartingShip
{
    public string Name { get; set; } = "";
    public string Type { get; set; } = "destroyer";     // common/units: what it fights as
    public string Hull { get; set; } = "";              // equipment, as it is called with Man the Guns
    public string Design { get; set; } = "";            // the variant; empty: one export makes
    public int Count { get; set; } = 1;
    public double Experience { get; set; }
    public bool Pride { get; set; }
    public string Script { get; set; } = "";

    public StartingShip Copy() => (StartingShip)MemberwiseClone();
}

public sealed class StartingAirWing
{
    public string Location { get; set; } = "";          // a state id, or the name of a carrier
    public string Plane { get; set; } = "";             // equipment, as it is called with By Blood Alone
    public string Design { get; set; } = "";
    public int Amount { get; set; } = 100;
    public string Name { get; set; } = "";
    public string Script { get; set; } = "";

    [System.Text.Json.Serialization.JsonIgnore]
    public int? StateId => int.TryParse(Location, out var id) ? id : null;

    public StartingAirWing Copy() => (StartingAirWing)MemberwiseClone();
}
