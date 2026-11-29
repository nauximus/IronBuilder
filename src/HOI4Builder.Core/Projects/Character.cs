using System.Text;
using System.Text.Json.Serialization;

namespace HOI4Builder.Core.Projects;

// A person in common/characters: a country leader, an advisor, a general or an admiral,
// or several of those at once. Stored as plain properties so the project file can
// serialize it directly.
public sealed class Character
{
    // the script id, e.g. TST_john_smith; also the localisation key of the name
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";

    // tag of the country the character belongs to
    public string CountryTag { get; set; } = "";

    // written as recruit_character in the country's history, so the country has them at game start
    public bool RecruitedAtStart { get; set; } = true;

    public CharacterPortraits Portraits { get; set; } = new();

    public CountryLeaderRole? Leader { get; set; }
    public AdvisorRole? Advisor { get; set; }
    public ArmyLeaderRole? ArmyLeader { get; set; }
    public NavyLeaderRole? NavyLeader { get; set; }

    // script the editor does not model (instance blocks, scientist roles, gender, a second
    // advisor role, ...), written into the character block as it is
    public string ExtraScript { get; set; } = "";

    // ---- set when the character was imported from the game ----

    // the game file it came from, e.g. ENG.txt; export writes it under the same name so the
    // mod's copy replaces the game's
    public string GameFile { get; set; } = "";

    // the game's name value: a localisation key (ENG_winston_churchill) or a plain name
    public string NameKey { get; set; } = "";

    // the English name the game had, so export only overrides it when Name was changed
    public string GameName { get; set; } = "";

    // the game's history file already recruits the character
    public bool RecruitedByGame { get; set; }

    [JsonIgnore]
    public bool IsFromGame => GameFile.Length > 0;

    // new ids stay plain ASCII; a game character keeps whatever id the game gave it
    [JsonIgnore]
    public bool HasUsableId => IsFromGame ? GameLists.IsGameId(Id) : GameLists.IsScriptId(Id);

    [JsonIgnore]
    public bool HasAnyRole => Leader != null || Advisor != null || ArmyLeader != null || NavyLeader != null;

    [JsonIgnore]
    public string RoleSummary
    {
        get
        {
            var roles = new List<string>();
            if (Leader != null) roles.Add("Leader");
            if (Advisor != null) roles.Add("Advisor");
            if (ArmyLeader != null) roles.Add(ArmyLeader.FieldMarshal ? "Field marshal" : "General");
            if (NavyLeader != null) roles.Add("Admiral");
            return roles.Count == 0 ? "No role" : string.Join(", ", roles);
        }
    }

    // a deep copy with another id, for "Duplicate"
    public Character Copy(string newId) => new()
    {
        Id = newId,
        Name = Name,
        CountryTag = CountryTag,
        RecruitedAtStart = RecruitedAtStart,
        Portraits = Portraits.Copy(),
        Leader = Leader?.Copy(),
        Advisor = Advisor is null ? null : Advisor.Copy(newId),
        ArmyLeader = ArmyLeader?.Copy(),
        NavyLeader = NavyLeader?.Copy(),
        ExtraScript = ExtraScript,
    };

    public override string ToString() => string.IsNullOrWhiteSpace(Name) ? Id : Name;

    // "TST" + "John Smith" -> "TST_john_smith"
    public static string SuggestId(string tag, string name)
    {
        var sb = new StringBuilder();
        foreach (char ch in name.Trim().ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(ch))
                sb.Append(ch);
            else if (sb.Length > 0 && sb[^1] != '_')
                sb.Append('_');
        }

        var slug = sb.ToString().Trim('_');
        return slug.Length == 0 ? $"{tag}_character" : $"{tag}_{slug}";
    }
}

// Texture paths or GFX sprite names. The game reads civilian portraits for leaders and
// political advisors, army portraits for generals and military advisors, navy for admirals.
public sealed class CharacterPortraits
{
    public string CivilianLarge { get; set; } = "";
    public string CivilianSmall { get; set; } = "";
    public string ArmyLarge { get; set; } = "";
    public string ArmySmall { get; set; } = "";
    public string NavyLarge { get; set; } = "";
    public string NavySmall { get; set; } = "";

    [JsonIgnore]
    public bool IsEmpty =>
        new[] { CivilianLarge, CivilianSmall, ArmyLarge, ArmySmall, NavyLarge, NavySmall }.All(string.IsNullOrWhiteSpace);

    public CharacterPortraits Copy() => (CharacterPortraits)MemberwiseClone();
}

public sealed class CountryLeaderRole
{
    // the sub-ideology id (e.g. conservatism); the game calls it "ideology" here
    public string SubIdeology { get; set; } = "";
    public List<string> Traits { get; set; } = new();
    public DateOnly? Expire { get; set; }

    // role script the editor does not model, written as it is
    public string ExtraScript { get; set; } = "";

    public CountryLeaderRole Copy() => new() { SubIdeology = SubIdeology, Traits = new(Traits), Expire = Expire, ExtraScript = ExtraScript };
}

public sealed class AdvisorRole
{
    public static readonly IReadOnlyList<string> Slots = new[]
    {
        "political_advisor", "high_command", "theorist", "army_chief", "navy_chief", "air_chief",
    };

    public string Slot { get; set; } = "political_advisor";

    // the idea id the advisor is hired as; the character id when empty
    public string IdeaToken { get; set; } = "";

    // political power to hire; the game's default when null
    public int? Cost { get; set; }

    // which military ledger a high command advisor shows in: army, navy, air or empty
    public string Ledger { get; set; } = "";

    public List<string> Traits { get; set; } = new();

    // trigger script inside allowed = { }; original_tag = <owner> when empty
    public string AllowedScript { get; set; } = "";

    // trigger script inside available = { }; left out when empty
    public string AvailableScript { get; set; } = "";

    // role script the editor does not model (visible, on_add, ai_will_do, ...), written as it is
    public string ExtraScript { get; set; } = "";

    public AdvisorRole Copy(string newCharacterId) => new()
    {
        Slot = Slot,
        // a copied token would hire both characters as the same idea
        IdeaToken = string.IsNullOrWhiteSpace(IdeaToken) ? "" : newCharacterId,
        Cost = Cost,
        Ledger = Ledger,
        Traits = new(Traits),
        AllowedScript = AllowedScript,
        AvailableScript = AvailableScript,
        ExtraScript = ExtraScript,
    };
}

// A general: corps commander, or field marshal when FieldMarshal is set.
public sealed class ArmyLeaderRole
{
    public bool FieldMarshal { get; set; }
    public int Skill { get; set; } = 1;
    public int Attack { get; set; } = 1;
    public int Defense { get; set; } = 1;
    public int Planning { get; set; } = 1;
    public int Logistics { get; set; } = 1;
    public List<string> Traits { get; set; } = new();

    // role script the editor does not model (legacy_id, visible, ...), written as it is
    public string ExtraScript { get; set; } = "";

    public ArmyLeaderRole Copy()
    {
        var copy = (ArmyLeaderRole)MemberwiseClone();
        copy.Traits = new(Traits);
        return copy;
    }
}

public sealed class NavyLeaderRole
{
    public int Skill { get; set; } = 1;
    public int Attack { get; set; } = 1;
    public int Defense { get; set; } = 1;
    public int Maneuvering { get; set; } = 1;
    public int Coordination { get; set; } = 1;
    public List<string> Traits { get; set; } = new();

    // role script the editor does not model (legacy_id, visible, ...), written as it is
    public string ExtraScript { get; set; } = "";

    public NavyLeaderRole Copy()
    {
        var copy = (NavyLeaderRole)MemberwiseClone();
        copy.Traits = new(Traits);
        return copy;
    }
}
