using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Map;

namespace HOI4Builder.Core.Projects;

public sealed class ModProject
{
    public const string DefaultGameVersion = "1.19.*";

    public string Name { get; set; } = "My HOI4 Mod";
    public string ModId { get; set; } = "my_hoi4_mod";
    public string GameVersion { get; set; } = DefaultGameVersion;
    public string? ExportFolder { get; set; }
    public string? FilePath { get; set; }
    public string? ModVersion { get; set; }
    public string? ImportFromFolder { get; set; }
    public string? GameInstallFolder { get; set; }
    public bool isSubmod { get; set; }
    public WorldMode WorldMode { get; set; } = WorldMode.StandardMod;
    public List<string> Tags { get; } = new();

    // the replace_path lines of the imported mod's descriptor (see ImportedMod)
    public List<string> ReplacePaths { get; } = new();

    public List<FocusTree> FocusTrees { get; } = new();

    public List<Country> Countries { get; } = new();

    public List<Character> Characters { get; } = new();

    public Character? FindCharacter(string id) => Characters.FirstOrDefault(c => c.Id == id);

    public IEnumerable<Character> CharactersOf(string tag) => Characters.Where(c => c.CountryTag == tag);

    // the id itself when free, otherwise id_2, id_3, ...
    public string MakeUniqueCharacterId(string id)
    {
        if (FindCharacter(id) is null)
            return id;
        int n = 2;
        while (FindCharacter($"{id}_{n}") != null)
            n++;
        return $"{id}_{n}";
    }

    public List<NationalSpirit> Spirits { get; } = new();

    public NationalSpirit? FindSpirit(string id) => Spirits.FirstOrDefault(s => s.Id == id);

    // the id itself when free, otherwise id_2, id_3, ...
    public string MakeUniqueSpiritId(string id)
    {
        if (FindSpirit(id) is null)
            return id;
        int n = 2;
        while (FindSpirit($"{id}_{n}") != null)
            n++;
        return $"{id}_{n}";
    }

    public List<DecisionCategory> DecisionCategories { get; } = new();

    public List<LawCategory> LawCategories { get; } = new();

    // the title of the politics screen's row with the project's own law groups
    public string LawRowName { get; set; } = "Laws";

    // put them in the game's Government row instead
    public bool LawsInGovernmentRow { get; set; }

    // the mod's own, and the game's it changes
    public List<Technology> Technologies { get; } = new();

    public List<BalanceOfPower> Balances { get; } = new();

    // equipment types and archetypes: the mod's own, and the game's it changes
    public List<EquipmentType> Equipment { get; } = new();

    // faction templates, and the goals and rule groups they can use
    public List<Faction> Factions { get; } = new();
    public List<FactionGoal> FactionGoals { get; } = new();
    public List<FactionRuleGroup> FactionRuleGroups { get; } = new();

    public List<ModEvent> Events { get; } = new();

    public List<Scenario> Scenarios { get; } = new();

    // leave the game's own scenarios out; only export does so when the project has one of its own
    public bool HideGameScenarios { get; set; }

    // the id itself when free, otherwise id_2, id_3, ...
    public string MakeUniqueScenarioId(string id)
    {
        bool Free(string x) => Scenarios.All(s => s.Id != x) && GameScenarios.All(this).All(s => s.Id != x);
        if (Free(id))
            return id;
        int n = 2;
        while (!Free($"{id}_{n}"))
            n++;
        return $"{id}_{n}";
    }

    public List<IdeologyGroup> Ideologies { get; } = IdeologyGroup.CreateVanilla();

    public IdeologyGroup? FindIdeology(string id) => Ideologies.FirstOrDefault(i => i.Id == id);

    public IEnumerable<string> AllSubIdeologies() => Ideologies.SelectMany(i => i.SubIdeologyIds);
    
    public Country? FindCountry(string tag) => Countries.FirstOrDefault(c => c.Tag == tag);

    public IEnumerable<FocusTree> TreesFor(string tag) => FocusTrees.Where(t => t.CountryTag == tag);

    public List<FocusTree> UnassignedTrees() => FocusTrees.Where(t => t.CountryTag is null).ToList();

    public HashSet<string> ProtectedFiles { get; } = new();

    // start-of-game ownership the project changes, by state id; states not listed keep the game's
    public Dictionary<int, StateOwnership> StateEdits { get; } = new();

    // state id -> manpower, category, resources, victory points and buildings, where they differ from the game
    public Dictionary<int, StateDetails> StateDetailEdits { get; } = new();

    // changes to the map itself: province shapes, new provinces, terrain
    public MapEdits MapEdits { get; } = new();

    // texts with keys no item has, for script that refers to its own keys: key -> English
    public Dictionary<string, string> CustomTexts { get; } = new(StringComparer.Ordinal);

    // the languages besides English that export writes
    public List<string> Languages { get; } = new();

    // language -> key -> text; may hold languages that are turned off
    public Dictionary<string, Dictionary<string, string>> Translations { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, string> TranslationsTo(string language)
    {
        if (!Translations.TryGetValue(language, out var texts))
            Translations[language] = texts = new Dictionary<string, string>(StringComparer.Ordinal);
        return texts;
    }

    public UndoStack History { get; } = new();

    public ModProject() => History.Wrap = command => new TranslationKeeper(this, command);

    public static ModProject CreateNew(string name, string modId, string gameVersion, string? exportFolder)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("The mod name cannot be empty.", nameof(name));
        
        var idError = ModIdRules.Validate(modId);
        if (idError != null)
            throw new ArgumentException(idError, nameof(modId));
        
        if (string.IsNullOrWhiteSpace(gameVersion))
            throw new ArgumentException("The game version cannot be empty.", nameof(gameVersion));

        return new ModProject
        {
            Name = name.Trim(),
            ModId = modId,
            GameVersion = gameVersion.Trim(),
            ExportFolder = string.IsNullOrWhiteSpace(exportFolder) ? null : exportFolder.Trim(),
        };

    }

    public string MakeUniqueTreeId(string prefix)
    {
        int n = 1;
        while (FocusTrees.Any(t => t.Id == $"{prefix}{n}"))
            n++;
        return $"{prefix}{n}";
    }

    public void EnsureCountriesForTrees()
    {
        foreach (var tag in FocusTrees.Select(t => t.CountryTag).OfType<string>().Distinct().ToList())
        {
            if (FindCountry(tag) is null)
                Countries.Add(new Country(tag, tag));
        }
    }
}