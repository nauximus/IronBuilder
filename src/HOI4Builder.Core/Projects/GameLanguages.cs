namespace HOI4Builder.Core.Projects;

public sealed record GameLanguage(string Id, string Name);

// The languages the game has: the folder in localisation/, also the l_<id>: line heading each file.
public static class GameLanguages
{
    public const string English = "english";

    // every language but English, which the project's own texts are in
    public static readonly IReadOnlyList<GameLanguage> Others = new GameLanguage[]
    {
        new("simp_chinese", "Chinese"),
        new("french", "French"),
        new("german", "German"),
        new("japanese", "Japanese"),
        new("korean", "Korean"),
        new("polish", "Polish"),
        new("braz_por", "Portuguese (Brazil)"),
        new("russian", "Russian"),
        new("spanish", "Spanish"),
    };

    public static bool IsOther(string id) => Others.Any(l => l.Id == id);
}
