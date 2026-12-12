using System.ComponentModel;

namespace HOI4Builder.Core.Projects;

public sealed class Country : INotifyPropertyChanged
{
    private string _name = "";

    public event PropertyChangedEventHandler? PropertyChanged;
    public Country(string tag, string name)
    {
        Tag = tag;
        Name = name;
    }

    // identity
    public string Tag { get; set; }
    public string Name { 
        get => _name;
        set
        {
            if (_name == value)
                return;

            _name = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));    
        }
    }
    
    public string DefinitieName { get; set; } = "";
    public string Adjective { get; set; } = "";
    public int? CapitalStateId { get; set; }

    // government
    public string RulingIdeology { get; set; } = "";
    public string InitialLeaderSubIdeology { get; set; } = "";
    public bool ElectionsAllowed { get; set; } = true;
    public int ElectionFrequency { get; set; } = 48;
    public DateOnly? LastElection { get; set; }

    // keyed by ideology id
    public Dictionary<string, int> PartyPopularity { get; } = new();
    public Dictionary<string, PartyName> PartyNames { get; } = new();
    // the country's name, definite name and adjective while that ideology rules
    public Dictionary<string, string> IdeologyNames { get; } = new();
    public Dictionary<string, string> IdeologyDefiniteNames { get; } = new();
    public Dictionary<string, string> IdeologyAdjectives { get; } = new();

    // starting values (percent, 0 to 100)
    public double Stability { get; set; } = 100;
    public double WarSupport { get; set; } = 50;
    public int ResearchSlots { get; set; } = 3;
    public int Convoys { get; set; }

    public List<SubjectRelation> Subjects { get; } = new();

    // plain ids for now
    public List<string> StartingTechnologies { get; } = new();
    public List<string> StartingLaws { get; } = new();
    public Dictionary<string, int> Stockpile { get; set; } = new();

    public List<CosmeticIdentity> CosmeticIdentities { get; } = new();

    // id of the cosmetic identity the country starts with; empty for none
    public string StartingCosmeticTag { get; set; } = "";

    public string HistoryScript { get; set; } = "";

    // country appearance
    public string GraphicalCulture { get; set; } = "";
    public string GraphicalCulture2d { get; set; } = "";
    public Rgb MapColor { get; set; } = new(128, 128, 128);

    // national spirits the country starts with (add_ideas): the project's own or the game's ids
    public List<string> StartingSpirits { get; set; } = new();

    // names the game gives the country's randomly generated characters (common/names).
    // Empty lists are taken from NamesFrom, a base-game tag; an empty NamesFrom means the
    // base-game country that fits the graphical culture (see CountryNames).
    public string NamesFrom { get; set; } = "";
    public List<string> MaleNames { get; set; } = new();
    public List<string> FemaleNames { get; set; } = new();
    public List<string> Surnames { get; set; } = new();

    // divisions, fleets and air wings (Military & Industry > Starting forces)
    public StartingForces Forces { get; set; } = new();

    // the designs it starts with (Military & Industry > Equipment)
    public List<EquipmentVariant> Variants { get; set; } = new();

    // keyed by the flag's file name without extension: TAG, TAG_<ideology> or a cosmetic id
    public Dictionary<string, FlagFiles> Flags { get; } = new();

    public override string ToString() => Name == Tag ? Tag : $"{Tag} - {Name}";
}