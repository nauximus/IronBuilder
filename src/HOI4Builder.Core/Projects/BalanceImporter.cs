using System.Text.RegularExpressions;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// Reads a mod's own balances of power.
public static class BalanceImporter
{
    private static readonly Regex TagStart = new("^[A-Z][A-Z0-9]{2}(?=_)", RegexOptions.Compiled);

    public static void Import(string folder, ModProject project, List<string> warnings)
    {
        var dir = Path.Combine(folder, "common", "bop");
        if (!Directory.Exists(dir))
            return;

        var game = GameScriptLists.For(project.GameInstallFolder).Balances;
        var sprites = new Lazy<IReadOnlyDictionary<string, string>>(() => GameSprites.ReadFresh(folder));

        foreach (var file in Directory.EnumerateFiles(dir, "*.txt").OrderBy(f => f, StringComparer.Ordinal))
        {
            var name = $"common/bop/{Path.GetFileName(file)}";
            try
            {
                foreach (var entry in PdxParser.ParseFile(file).Entries.Where(e => GameLists.IsScriptId(e.Key) && e.Value is PdxBlock))
                {
                    if (game.ContainsKey(entry.Key!))
                        warnings.Add($"{name}: {entry.Key} changes a balance of power of the game's, which can't be edited yet; it was not imported.");
                    else if (project.Balances.All(b => b.Id != entry.Key))
                        project.Balances.Add(Read(entry.Key!, (PdxBlock)entry.Value, folder, sprites));
                }
            }
            catch (Exception ex) when (ex is PdxParseException or IOException or UnauthorizedAccessException)
            {
                warnings.Add($"{name}: {ex.Message}");
            }
        }

        if (project.Balances.Count > 0)
            FindCountries(folder, project);
    }

    private static BalanceOfPower Read(string id, PdxBlock block, string folder, Lazy<IReadOnlyDictionary<string, string>> sprites)
    {
        var balance = new BalanceOfPower { Id = id, Body = Without(block, false, "range", "side") };
        balance.Middle.AddRange(ReadRanges(block));
        foreach (var side in Blocks(block, "side"))
        {
            var read = new BalanceSide { Id = side.GetString("id")!, Body = Without(side, true, "range") };
            read.Ranges.AddRange(ReadRanges(side));
            ReadImage(read, folder, sprites);
            balance.Sides.Add(read);
        }
        return balance;
    }

    // one without an id can't be shown, so it stays in the script of what it is in
    private static IEnumerable<PdxBlock> Blocks(PdxBlock block, string key) =>
        block.FindAll(key).Where(IsPart).Select(e => (PdxBlock)e.Value);

    private static bool IsPart(PdxEntry e) => e.Value is PdxBlock b && b.GetString("id") is { Length: > 0 };

    private static IEnumerable<BalanceRange> ReadRanges(PdxBlock block) =>
        Blocks(block, "range").Select(b => new BalanceRange { Id = b.GetString("id")!, Body = Without(b, true) });

    private static PdxBlock Without(PdxBlock block, bool withoutId, params string[] parts)
    {
        var body = new PdxBlock();
        var id = withoutId ? block.Find("id") : null;
        body.Entries.AddRange(block.Entries.Where(e => e != id && !(parts.Contains(e.Key) && IsPart(e))));
        body.DanglingComments.AddRange(block.DanglingComments);
        return body;
    }

    // an icon of the mod's own is no sprite of the game
    private static void ReadImage(BalanceSide side, string folder, Lazy<IReadOnlyDictionary<string, string>> sprites)
    {
        if (!sprites.Value.TryGetValue(ItemScript.GetField(side, "icon"), out var texture))
            return;
        var file = Path.GetFullPath(Path.Combine(folder, texture.Replace('\\', '/').Replace("//", "/")));
        if (!File.Exists(file) || !SpiritPictures.Extensions.Contains(Path.GetExtension(file).ToLowerInvariant()))
            return;
        side.Image = file;
        side.Body.Entries.RemoveAll(e => e.Key == "icon" && e.Value is PdxScalar);
    }

    // The country of a balance is the one whose history starts it, or the one its id begins with.
    private static void FindCountries(string folder, ModProject project)
    {
        var dir = Path.Combine(folder, "history", "countries");
        foreach (var file in Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "*.txt").OrderBy(f => f, StringComparer.Ordinal) : Enumerable.Empty<string>())
        {
            var tag = Path.GetFileName(file).Split(' ', '.', '-')[0];
            try
            {
                var text = File.ReadAllText(file);
                if (!text.Contains("set_power_balance", StringComparison.Ordinal) || CountryTagRules.Validate(tag) != null)
                    continue;
                var root = PdxParser.Parse(text);
                foreach (var id in FocusScript.Lines(root, null).Where(l => l is { Parent: "set_power_balance", Entry.Key: "id" }).Select(l => (l.Entry.Value as PdxScalar)?.Text))
                    if (project.Balances.FirstOrDefault(b => b.Id == id) is { CountryTag: "" } balance)
                    {
                        balance.CountryTag = tag;
                        // a country's script that was imported with it already starts the balance
                        balance.StartsActive = project.FindCountry(tag)?.HistoryScript.Contains(balance.Id, StringComparison.Ordinal) != true
                            && root.FindAll("set_power_balance").Any(e => (e.Value as PdxBlock)?.GetString("id") == id);
                    }
            }
            catch (Exception ex) when (ex is PdxParseException or IOException or UnauthorizedAccessException)
            {
                // the country importer reports files that can't be read
            }
        }

        foreach (var balance in project.Balances.Where(b => b.CountryTag.Length == 0))
            if (TagStart.Match(balance.Id) is { Success: true } m)
                balance.CountryTag = m.Value;
    }
}
