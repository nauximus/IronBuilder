namespace HOI4Builder.Core.Projects;

public readonly record struct Rgb(byte R, byte G, byte B);

public sealed class PartyName
{
    public string Name { get; set; } = "";
    public string LongName { get; set; } = "";
}

public sealed class SubjectRelation
{
    public string TargetTag { get; set; } = "";
    public string AutonomyType { get; set; } = "";
    public double FreedomPercent { get; set; } = 50;
}

// An alternative name (and flag) the country can switch to with set_cosmetic_tag.
public sealed class CosmeticIdentity
{
    public string Id { get; set; } = "";
    public string DisplayName { get; set;} = "";
    public string DefiniteName { get; set; } = "";
    public string Adjective { get; set; } = "";

    // not used yet: flags live in Country.Flags, and cosmetic colours need common/countries/cosmetic.txt
    public string? FlagFile { get; set; }
    public Rgb? Color { get; set; }
}

// The three .tga files the game needs for one flag (82x52, 41x26 and 10x7 pixels),
// as paths on this computer. Export copies them into gfx/flags.
public sealed class FlagFiles
{
    public string? Large { get; set; }
    public string? Medium { get; set; }
    public string? Small { get; set; }

    public bool IsEmpty => string.IsNullOrWhiteSpace(Large) && string.IsNullOrWhiteSpace(Medium) && string.IsNullOrWhiteSpace(Small);

    public FlagFiles Copy() => new() { Large = Large, Medium = Medium, Small = Small };
}