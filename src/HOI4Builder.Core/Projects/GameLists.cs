namespace HOI4Builder.Core.Projects;

// A group of base-game laws a country holds exactly one of.
public sealed record LawGroup(string Id, string Title, string DefaultLaw, IReadOnlyList<string> Laws);

// Ids from the base game that the editors offer as choices. Mods can add their own,
// so every field that uses these still accepts any id.
public static class GameLists
{
    public static readonly IReadOnlyList<LawGroup> LawGroups = new[]
    {
        new LawGroup("mobilization_laws", "Conscription", "volunteer_only", new[]
        {
            "disarmed_nation", "volunteer_only", "limited_conscription", "extensive_conscription",
            "service_by_requirement", "all_adults_serve", "scraping_the_barrel",
        }),
        new LawGroup("economy", "Economy", "civilian_economy", new[]
        {
            "undisturbed_isolation", "isolation", "civilian_economy", "low_economic_mobilisation",
            "partial_economic_mobilisation", "war_economy", "tot_economic_mobilisation",
        }),
        new LawGroup("trade_laws", "Trade", "export_focus", new[]
        {
            "closed_economy", "limited_exports", "export_focus", "free_trade",
        }),
    };

    public static readonly IReadOnlyList<string> GraphicalCultures = new[]
    {
        "western_european_gfx", "eastern_european_gfx", "middle_eastern_gfx", "african_gfx",
        "southamerican_gfx", "commonwealth_gfx", "asian_gfx",
    };

    public static readonly IReadOnlyList<string> GraphicalCultures2d = new[]
    {
        "western_european_2d", "eastern_european_2d", "middle_eastern_2d", "african_2d",
        "southamerican_2d", "commonwealth_2d", "asian_2d",
    };

    // flag sizes in pixels the game expects for gfx/flags, gfx/flags/medium and gfx/flags/small
    public static readonly (int Width, int Height) LargeFlag = (82, 52);
    public static readonly (int Width, int Height) MediumFlag = (41, 26);
    public static readonly (int Width, int Height) SmallFlag = (10, 7);

    // ids written into script: letters, digits, underscores, dots and dashes
    public static bool IsScriptId(string? id) =>
        !string.IsNullOrEmpty(id) && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-');

    // the game's own files also use accented letters in ids (IRE_Éamon_de_valera)
    public static bool IsGameId(string? id) =>
        !string.IsNullOrEmpty(id) && id.All(c => char.IsLetterOrDigit(c) || c is '_' or '.' or '-');
}
