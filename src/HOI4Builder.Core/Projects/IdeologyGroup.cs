namespace HOI4Builder.Core.Projects;

// An ideology from common/ideologies, e.g. "democratic", with its subtypes ("conservatism", ...).
public sealed class IdeologyGroup
{
    public IdeologyGroup(string id)
    {
        Id = id;
    }

    public string Id { get; set; }

    // localisation: <id>, <id>_noun, <id>_desc
    public string Name { get; set; } = "";
    public string Noun { get; set; } = "";
    public string Description { get; set; } = "";

    public Rgb Color { get; set; } = new(128, 128, 128);

    // "types" in the game files
    public List<SubIdeology> SubIdeologies { get; } = new();

    // rules = { can_puppet = yes ... }; only the rules that are set
    public Dictionary<string, bool> Rules { get; } = new();

    public bool? CanHostGovernmentInExile { get; set; }
    public bool? CanCollaborate { get; set; }

    // one of AiBehaviours, or "" for none
    public string AiBehaviour { get; set; } = "";

    public double? WarImpactOnWorldTension { get; set; }
    public double? FactionImpactOnWorldTension { get; set; }

    // everything else (modifiers, faction_modifiers, dynamic_faction_names, ...) as script
    public string ExtraScript { get; set; } = "";

    // the game's own ideologies; the game may add more, which the install folder tells
    public static readonly IReadOnlyList<string> VanillaIds = new[] { "democratic", "communism", "fascism", "neutrality" };

    public static readonly IReadOnlyList<string> AiBehaviours = new[] { "ai_democratic", "ai_communist", "ai_fascist", "ai_neutral" };

    // the rules the game's own ideologies use, in the order the game lists them
    public static readonly IReadOnlyList<string> KnownRules = new[]
    {
        "can_create_collaboration_government",
        "can_declare_war_on_same_ideology",
        "can_force_government",
        "can_send_volunteers",
        "can_puppet",
        "can_lower_tension",
        "can_only_justify_war_on_threat_country",
        "can_guarantee_other_ideologies",
    };

    public bool IsVanilla => VanillaIds.Contains(Id);

    // A base-game ideology the project only knows by id: "Load from game" has not filled it in,
    // so export uses the game's own definition for it.
    public bool IsBare => SubIdeologies.Count == 0;

    public IEnumerable<string> SubIdeologyIds => SubIdeologies.Select(s => s.Id);

    public override string ToString() => Id;

    public static List<IdeologyGroup> CreateVanilla() => VanillaIds.Select(id => new IdeologyGroup(id)).ToList();
}

public sealed class SubIdeology
{
    public SubIdeology(string id)
    {
        Id = id;
    }

    public string Id { get; set; }

    // localisation: <id>, <id>_desc
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";

    // can_be_randomly_selected = no keeps it off randomly generated leaders
    public bool CanBeRandomlySelected { get; set; } = true;

    // any other entries inside the type block
    public string ExtraScript { get; set; } = "";

    public override string ToString() => Id;
}
