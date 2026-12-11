namespace HOI4Builder.Core.Projects;

// Checks the text keys. Missing names of spirits, characters, decisions and events are reported by
// their own checks.
internal static class TextHealth
{
    public static void Check(ModProject project, List<HealthIssue> issues)
    {
        void Report(HealthSeverity severity, string message, string key) =>
            issues.Add(new HealthIssue(severity, message, new HealthTarget(HealthArea.Localisation, TextKey: key)));

        var first = new Dictionary<string, ModText>(StringComparer.Ordinal);
        var reported = new HashSet<string>(StringComparer.Ordinal);
        string? unnamed = null;
        int unnamedCount = 0;
        string? blank = null;
        int blankCount = 0;

        foreach (var t in ModTexts.All(project))
        {
            if (t.Kind == TextKind.Custom)
            {
                if (!GameLists.IsScriptId(t.Key))
                    Report(HealthSeverity.Warning, $"The text key '{t.Key}' should use only letters, digits, underscores, dots and dashes; it is not exported.", t.Key);
                else if (t.IsBlank)
                {
                    blank ??= t.Key;
                    blankCount++;
                }
            }
            else if (t.Kind == TextKind.Focus && t.Slot == "name" && t.IsBlank)
            {
                unnamed ??= t.Key;
                unnamedCount++;
            }

            if (t.Exported is null)
                continue;
            if (first.TryAdd(t.Key, t))
                continue;

            // two items with the same id are reported by their own checks
            var other = first[t.Key];
            if ((other.Kind == t.Kind && other.Slot == t.Slot && other.Owner.GetType() == t.Owner.GetType()) || !reported.Add(t.Key))
                continue;
            Report(HealthSeverity.Warning, t.Kind == TextKind.Custom
                ? $"The custom text key {t.Key} is also the key of a {Name(other.Kind)} ({other.OwnerName}), so the custom one is not exported."
                : $"The text key {t.Key} is used by a {Name(other.Kind)} ({other.OwnerName}) and a {Name(t.Kind)} ({t.OwnerName}); the game shows the same text for both.", t.Key);
        }

        if (unnamed != null)
            Report(HealthSeverity.Warning, unnamedCount == 1 ? $"The focus {unnamed} has no name, so the game shows its id."
                : $"{unnamedCount} focuses have no name ({unnamed}, ...), so the game shows their ids.", unnamed);
        if (blank != null)
            Report(HealthSeverity.Warning, blankCount == 1 ? $"The custom text key {blank} has no English text."
                : $"{blankCount} custom text keys have no English text ({blank}, ...).", blank);
    }

    private static string Name(TextKind kind) => kind == TextKind.Spirit ? "national spirit" : kind == TextKind.Balance ? "balance of power" : kind == TextKind.Faction ? "faction item" : kind.ToString().ToLowerInvariant();
}
