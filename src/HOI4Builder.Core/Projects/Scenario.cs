using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// A scenario: a start date on the game's new-game screen, which the game calls a bookmark.
// Stored as plain properties so the project file can serialize it directly.
public sealed class Scenario
{
    public const string DefaultDate = "1936.1.1.12";

    // the start of its text keys: <id>_NAME, <id>_DESC, <tag>_<id>_DESC
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";

    // year.month.day.hour
    public string Date { get; set; } = DefaultDate;

    // a game sprite ("GFX_select_date_1936"), or an image file on this computer that export copies
    public string Picture { get; set; } = "";

    public string DefaultCountry { get; set; } = "";
    public bool IsDefault { get; set; }

    public List<FeaturedCountry> Countries { get; set; } = new();

    // anything else in the bookmark block (filters, effect, ...); a name or desc line here wins over the typed text
    public string ExtraScript { get; set; } = "";

    [JsonIgnore]
    public bool HasLocalPicture => SpiritPictures.IsLocalFile(Picture);

    [JsonIgnore]
    public string NameKey => Id + "_NAME";

    [JsonIgnore]
    public string DescriptionKey => Id + "_DESC";

    // a tag can be featured more than once (one entry per DLC), so later ones get a number
    public string HistoryKey(FeaturedCountry country)
    {
        var n = Countries.Where(c => c.Tag == country.Tag).TakeWhile(c => c != country).Count();
        var tag = country.IsOther ? "OTHER" : country.Tag;
        return $"{tag}_{Id}_DESC" + (n == 0 ? "" : $"_{n + 1}");
    }

    public Scenario Copy(string newId) => new()
    {
        Id = newId,
        Name = Name,
        Description = Description,
        Date = Date,
        Picture = Picture,
        DefaultCountry = DefaultCountry,
        Countries = Countries.Select(c => c.Copy()).ToList(),
        ExtraScript = ExtraScript,
    };

    // whether advanced script sets a line the editor has a box for
    public static bool Sets(string script, string key) =>
        script.Contains(key, StringComparison.Ordinal) && PdxParser.TryParse(script, out var block, out _) && block!.Find(key) != null;

    public override string ToString() => Id;
}

// A country on a scenario's screen: the row of majors or the list of minors.
public sealed class FeaturedCountry
{
    // the entry for every country that isn't featured
    public const string OtherTag = "---";

    public string Tag { get; set; } = "";
    public bool IsMinor { get; set; }
    public string History { get; set; } = "";
    public string Ideology { get; set; } = "";
    public List<string> Ideas { get; set; } = new();
    public List<string> Focuses { get; set; } = new();

    // anything else in its block (version, required_dlc, available, ...); a history line here wins over the typed text
    public string ExtraScript { get; set; } = "";

    [JsonIgnore]
    public bool IsOther => Tag == OtherTag;

    public FeaturedCountry Copy() => new()
    {
        Tag = Tag,
        IsMinor = IsMinor,
        History = History,
        Ideology = Ideology,
        Ideas = Ideas.ToList(),
        Focuses = Focuses.ToList(),
        ExtraScript = ExtraScript,
    };

    public override string ToString() => Tag;
}

// Dates as the game writes them: year.month.day, with or without an hour.
public static class ScenarioDates
{
    private static readonly Regex Pattern = new(@"^(\d{1,4})\.(\d{1,2})\.(\d{1,2})(?:\.(\d{1,2}))?$", RegexOptions.Compiled);

    // one number that sorts like the date, or null when it isn't one
    public static int? Order(string? text)
    {
        var m = Pattern.Match(text?.Trim() ?? "");
        if (!m.Success)
            return null;
        int Part(int i) => m.Groups[i].Success ? int.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture) : 0;
        var (year, month, day, hour) = (Part(1), Part(2), Part(3), Part(4));

        // the game has no leap years
        if (year < 1 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(2001, month) || hour > 24)
            return null;
        return ((year * 13 + month) * 32 + day) * 25 + hour;
    }

    public static string? Problem(string? date) =>
        string.IsNullOrWhiteSpace(date) ? "it has no date"
        : Order(date) is null ? $"'{date.Trim()}' is not a date like 1936.1.1.12 (year.month.day.hour)"
        : null;
}
