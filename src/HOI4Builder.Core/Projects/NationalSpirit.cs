using System.Globalization;
using System.Text.Json.Serialization;

namespace HOI4Builder.Core.Projects;

// A national spirit: an idea in the "country" category of common/ideas, e.g.
//   TST_war_weariness = { picture = generic_morale_bonus  removal_cost = -1  modifier = { stability_factor = -0.1 } }
// Stored as plain properties so the project file can serialize it directly.
public sealed class NationalSpirit
{
    // the idea id; also the localisation key of the name (<id>) and description (<id>_desc)
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";

    // the country it was made for, or "" for a spirit any country can have; only used to group
    // the list and to suggest it as a starting spirit
    public string CountryTag { get; set; } = "";

    // a game sprite ("generic_research_bonus" or "GFX_idea_generic_research_bonus"), or an
    // image file on this computer that export copies into gfx/interface/ideas
    public string Picture { get; set; } = "";

    // removal_cost; -1 is what the game uses for spirits that can't be removed by hand, null leaves it out
    public double? RemovalCost { get; set; }

    public List<SpiritModifier> Modifiers { get; set; } = new();

    // the inside of allowed = { ... }; empty leaves the block out
    public string AllowedScript { get; set; } = "";

    // anything else in the idea block (allowed_civil_war, on_add, on_remove, targeted_modifier,
    // equipment_bonus, research_bonus, ...), written as it is
    public string ExtraScript { get; set; } = "";

    [JsonIgnore]
    public bool HasLocalPicture => SpiritPictures.IsLocalFile(Picture);

    public NationalSpirit Copy(string newId) => new()
    {
        Id = newId,
        Name = Name,
        Description = Description,
        CountryTag = CountryTag,
        Picture = Picture,
        RemovalCost = RemovalCost,
        Modifiers = Modifiers.Select(m => m with { }).ToList(),
        AllowedScript = AllowedScript,
        ExtraScript = ExtraScript,
    };

    // TST_war_weariness from "War weariness"
    public static string SuggestId(string tag, string name)
    {
        var chars = name.Trim().ToLowerInvariant()
            .Select(ch => ch is >= 'a' and <= 'z' or >= '0' and <= '9' ? ch : '_')
            .ToArray();
        var slug = string.Join("_", new string(chars).Split('_', StringSplitOptions.RemoveEmptyEntries));
        if (slug.Length == 0)
            slug = "spirit";
        return string.IsNullOrWhiteSpace(tag) ? slug : $"{tag}_{slug}";
    }

    public override string ToString() => Id;
}

// One line of modifier = { ... }: a modifier key and its value as typed ("0.1", "-5").
public sealed record SpiritModifier(string Key, string Value)
{
    public bool HasNumber => TryGetNumber(out _);

    public bool TryGetNumber(out double value) =>
        double.TryParse(Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
}

public static class SpiritPictures
{
    public static readonly IReadOnlyList<string> Extensions = new[] { ".dds", ".png", ".tga" };

    // a path to an image file rather than a sprite name
    public static bool IsLocalFile(string? picture) =>
        !string.IsNullOrWhiteSpace(picture)
        && Path.IsPathRooted(picture.Trim())
        && Path.HasExtension(picture.Trim());

    // the value of picture = ... for a sprite name: GFX_idea_x and x both mean x
    public static string SpriteKey(string picture)
    {
        var p = picture.Trim();
        return p.StartsWith("GFX_idea_", StringComparison.Ordinal) ? p["GFX_idea_".Length..] : p;
    }
}
