using System.Collections.Specialized;
using System.Diagnostics.Tracing;
using System.Reflection.Metadata.Ecma335;
using System.Text;
using System.Text.Json;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Map;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

public sealed class ProjectFileException : Exception
{
    public ProjectFileException(string message) : base(message)
    {
        
    }

    public ProjectFileException(string message, Exception inner) : base(message, inner)
    {
        
    }
}

internal sealed class ProjectDto
{
    public int FormatVersion { get; set; }
    public string Name { get; set; } = "";
    public string ModId { get; set; } = "";
    public string GameVersion { get; set; } = "";
    public string? ModVersion { get; set; }
    public string? ExportFolder { get; set; }
    public string? ImportFromFolder { get; set; }
    public string? GameInstallFolder { get; set; }
    public bool isSubmod { get; set; }
    public WorldMode WorldMode { get; set; } = WorldMode.StandardMod;
    public List<string>? Tags { get; set; }
    public List<string>? ReplacePaths { get; set; }
    public List<CountryDto>? Countries { get; set; }
    public List<IdeologyDto>? Ideologies { get; set; }
    public List<Character>? Characters { get; set; }
    public List<NationalSpirit>? Spirits { get; set; }
    public List<ScriptItemDto>? DecisionCategories { get; set; }
    public List<ScriptItemDto>? LawCategories { get; set; }
    public string? LawRowName { get; set; }
    public bool? LawsInGovernmentRow { get; set; }
    public List<ScriptItemDto>? Technologies { get; set; }
    public List<ScriptItemDto>? Equipment { get; set; }
    public List<ScriptItemDto>? Balances { get; set; }
    public List<ScriptItemDto>? Factions { get; set; }
    public List<ScriptItemDto>? FactionGoals { get; set; }
    public List<ScriptItemDto>? FactionRuleGroups { get; set; }
    public List<ScriptItemDto>? Events { get; set; }
    public List<Scenario>? Scenarios { get; set; }
    public bool? HideGameScenarios { get; set; }
    public List<TreeDto>? FocusTrees { get; set; }
    public List<string>? ProtectedFiles { get; set; }
    public List<StateEditDto>? StateEdits { get; set; }
    public List<StateDetailDto>? StateDetails { get; set; }
    public MapEditsDto? MapEdits { get; set; }
    public List<string>? Languages { get; set; }
    public Dictionary<string, string>? CustomTexts { get; set; }
    public Dictionary<string, Dictionary<string, string>>? Translations { get; set; }   // language -> key -> text
}

internal sealed class MapEditsDto
{
    public Dictionary<int, string>? ProvinceTiles { get; set; }
    public Dictionary<int, string>? TerrainTiles { get; set; }
    public List<string>? Definitions { get; set; }   // definition.csv rows
    public Dictionary<int, int>? ProvinceState { get; set; }
    public Dictionary<int, int>? ProvinceRegion { get; set; }
    public List<NewStateDto>? NewStates { get; set; }
}

internal sealed class NewStateDto
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Category { get; set; } = "";
    public long Manpower { get; set; }
    public string Owner { get; set; } = "";
}

internal sealed class StateDetailDto
{
    public int Id { get; set; }
    public long Manpower { get; set; }
    public string Category { get; set; } = "";
    public Dictionary<string, decimal>? Resources { get; set; }
    public Dictionary<int, decimal>? VictoryPoints { get; set; }        // province -> value
    public Dictionary<string, int>? Buildings { get; set; }             // state buildings
    public List<string>? ProvinceBuildings { get; set; }                // "province type level"
}

internal sealed class StateEditDto
{
    public int Id { get; set; }
    public string Owner { get; set; } = "";
    public string? Controller { get; set; }
    public List<string>? Cores { get; set; }
    public List<string>? Claims { get; set; }
}

internal sealed class TreeDto
{
    public string? SourceFile { get; set; }
    public string Script { get; set; } = "";

    public List<FocusTextDto>? Texts { get; set; }
}

internal sealed class CountryDto
{
    public string Tag { get; set; } = "";
    public string Name { get; set; } = "";
    public string? DefinitieName { get; set;}
    public string? Adjective { get; set; }
    public int? CapitalStateId { get; set;}

    public string? RulingIdeology { get; set; }
    public string? InitialLeaderSubIdeology { get; set; }
    public bool? ElectionsAllowed { get; set; }
    public int? ElectionFrequency { get; set; }
    public DateOnly? LastElection { get; set; }

    public Dictionary<string, int>? PartyPopularity { get; set; }
    public Dictionary<string, PartyName>? PartyNames { get; set; }
    public Dictionary<string, string>? IdeologyNames { get; set; }
    public Dictionary<string, string>? IdeologyDefiniteNames { get; set; }
    public Dictionary<string, string>? IdeologyAdjectives { get; set; }

    public double? Stability { get; set; }
    public double? WarSupport { get; set; }
    public int? ResearchSlots { get; set; }
    public int? Convoys { get; set; }

    public List<SubjectRelation>? Subjects { get; set; }
    public List<string>? StartingTechnologies { get; set; }
    public List<string>? StartingLaws { get; set; }
    public Dictionary<string, int>? Stockpile { get; set; }
    public List<CosmeticIdentity>? CosmeticIdentities { get; set; }
    public string? StartingCosmeticTag { get; set; }

    public string? HistoryScript { get; set; }
    public string? GraphicalCulture { get; set; }
    public string? GraphicalCulture2d { get; set; }
    public Rgb? MapColor { get; set; }
    public Dictionary<string, FlagFiles>? Flags { get; set; }

    public List<string>? StartingSpirits { get; set; }
    public StartingForces? Forces { get; set; }
    public List<EquipmentVariant>? Variants { get; set; }
    public string? NamesFrom { get; set; }
    public List<string>? MaleNames { get; set; }
    public List<string>? FemaleNames { get; set; }
    public List<string>? Surnames { get; set; }
}

internal sealed class IdeologyDto
{
    public string Id { get; set; } = "";
    public string? Name { get; set; }
    public string? Noun { get; set; }
    public string? Description { get; set; }
    public Rgb? Color { get; set; }

    // older project files stored subtypes as plain ids; newer ones use Types
    public List<string>? SubIdeologies { get; set; }
    public List<SubIdeologyDto>? Types { get; set; }

    public Dictionary<string, bool>? Rules { get; set; }
    public bool? CanHostGovernmentInExile { get; set; }
    public bool? CanCollaborate { get; set; }
    public string? AiBehaviour { get; set; }
    public double? WarImpactOnWorldTension { get; set; }
    public double? FactionImpactOnWorldTension { get; set; }
    public string? ExtraScript { get; set; }
}

internal sealed class SubIdeologyDto
{
    public string Id { get; set; } = "";
    public string? Name { get; set; }
    public string? Description { get; set; }
    public bool CanBeRandomlySelected { get; set; } = true;
    public string? ExtraScript { get; set; }
}

internal sealed class FocusTextDto
{
    public string Id { get; set; } = "";
    public string? Name { get; set; }
    public string? Description { get; set; }
    public Dictionary<FocusSection, string>? ScriptDrafts { get; set; }
}

// A decision category, decision, law group, law, technology, event, event option, or balance of power, side or range of one.
internal sealed class ScriptItemDto
{
    public string? Id { get; set; }
    public string? Kind { get; set; }   // "game" for a category or technology the game defines; the script key of an event
    public string? Name { get; set; }
    public string? Description { get; set; }
    public string? Image { get; set; }
    public string? Script { get; set; }
    public Dictionary<string, string>? ScriptDrafts { get; set; }
    public List<ScriptItemDto>? Items { get; set; }   // a category's decisions, a group's laws, an event's options, a balance's sides, a side's ranges
    public List<ScriptItemDto>? Middle { get; set; }  // a balance's ranges that belong to no side
    public string? Country { get; set; }
    public bool? StartsActive { get; set; }
    public List<string>? Members { get; set; }   // a faction's members besides its leader (Country)
    public List<string>? Goals { get; set; }     // a faction's starting goals
    public List<string>? Rules { get; set; }     // a faction's default rules
    public string? ShortName { get; set; }       // an equipment type's
}

public static class ProjectFile
{
    public const int CurrentFormat = 2;
    public const string Extension = ".modpr";

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static string Serialize(ModProject project)
    {
        var dto = new ProjectDto
        {
            FormatVersion = CurrentFormat,
            Name = project.Name,
            ModId = project.ModId,
            GameVersion = project.GameVersion,
            ModVersion = project.ModVersion,
            ExportFolder = project.ExportFolder,
            ImportFromFolder = project.ImportFromFolder,
            GameInstallFolder = project.GameInstallFolder,
            isSubmod = project.isSubmod,
            WorldMode = project.WorldMode,
            Tags = new List<string>(project.Tags),
            ReplacePaths = project.ReplacePaths.Count == 0 ? null : project.ReplacePaths.ToList(),
            Ideologies = project.Ideologies.Select(ToDto).ToList(),
            Countries = project.Countries.Select(ToDto).ToList(),
            Characters = project.Characters.Count == 0 ? null : project.Characters.ToList(),
            Spirits = project.Spirits.Count == 0 ? null : project.Spirits.ToList(),
            DecisionCategories = project.DecisionCategories.Count == 0 ? null
                : project.DecisionCategories.Select(c => ToDto(c, c.IsGame ? "game" : null, c.Decisions)).ToList(),
            LawCategories = project.LawCategories.Count == 0 ? null
                : project.LawCategories.Select(c => ToDto(c, c.IsGame ? "game" : null, c.Laws)).ToList(),
            LawRowName = project.LawRowName == "Laws" ? null : project.LawRowName,
            LawsInGovernmentRow = project.LawsInGovernmentRow ? true : null,
            Technologies = project.Technologies.Count == 0 ? null : project.Technologies.Select(ToDto).ToList(),
            Equipment = project.Equipment.Count == 0 ? null : project.Equipment.Select(e =>
            {
                var item = ToDto(e, e.IsGame ? "game" : null, null);
                item.ShortName = e.ShortName.Length == 0 ? null : e.ShortName;
                return item;
            }).ToList(),
            Balances = project.Balances.Count == 0 ? null : project.Balances.Select(ToDto).ToList(),
            Factions = project.Factions.Count == 0 ? null : project.Factions.Select(ToDto).ToList(),
            FactionGoals = project.FactionGoals.Count == 0 ? null : project.FactionGoals.Select(g => ToDto(g, null, null)).ToList(),
            FactionRuleGroups = project.FactionRuleGroups.Count == 0 ? null : project.FactionRuleGroups.Select(g => ToDto(g, null, g.Rules)).ToList(),
            Events = project.Events.Count == 0 ? null : project.Events.Select(e => ToDto(e, e.Kind, e.Options)).ToList(),
            Scenarios = project.Scenarios.Count == 0 ? null : project.Scenarios.ToList(),
            HideGameScenarios = project.HideGameScenarios ? true : null,
            FocusTrees = new List<TreeDto>(),
            ProtectedFiles = project.ProtectedFiles.OrderBy(f => f, StringComparer.Ordinal).ToList(),
            Languages = project.Languages.Count == 0 ? null : project.Languages.OrderBy(l => l, StringComparer.Ordinal).ToList(),
            CustomTexts = project.CustomTexts.Count == 0 ? null : Sorted(project.CustomTexts),
            Translations = project.Translations.Values.All(t => t.Count == 0) ? null
                : project.Translations.Where(t => t.Value.Count > 0).OrderBy(t => t.Key, StringComparer.Ordinal).ToDictionary(t => t.Key, t => Sorted(t.Value)),
            MapEdits = project.MapEdits.IsEmpty ? null : ToDto(project.MapEdits),
            StateEdits = project.StateEdits.OrderBy(e => e.Key).Select(e => new StateEditDto
            {
                Id = e.Key,
                Owner = e.Value.Owner,
                Controller = e.Value.Controller,
                Cores = e.Value.Cores.ToList(),
                Claims = e.Value.Claims.ToList(),
            }).ToList(),
            StateDetails = project.StateDetailEdits.Count == 0 ? null : project.StateDetailEdits.OrderBy(e => e.Key).Select(e => new StateDetailDto
            {
                Id = e.Key,
                Manpower = e.Value.Manpower,
                Category = e.Value.Category,
                Resources = e.Value.Resources.Count == 0 ? null : e.Value.Resources.ToDictionary(r => r.Key, r => r.Value),
                VictoryPoints = e.Value.VictoryPoints.Count == 0 ? null : e.Value.VictoryPoints.ToDictionary(v => v.Province, v => v.Value),
                Buildings = e.Value.StateBuildings.Count == 0 ? null : e.Value.StateBuildings.ToDictionary(b => b.Key, b => b.Value),
                ProvinceBuildings = e.Value.ProvinceBuildings.Count == 0 ? null
                    : e.Value.ProvinceBuildings.Select(b => $"{b.Province} {b.Type} {b.Level}").ToList(),
            }).ToList(),
        };

        foreach (var tree in project.FocusTrees)
        {
            dto.FocusTrees.Add(new TreeDto
            {
                SourceFile = tree.SourceFile,
                Script = PdxWriter.Write(FocusTreeMapper.ToDocument(new[] { tree })),
                Texts = tree.Focuses
                    .Where(f => f.Name != null || f.Description != null || f.ScriptDrafts.Count > 0)
                    .Select(f => new FocusTextDto
                    {
                        Id = f.Id,
                        Name = f.Name,
                        Description = f.Description,
                        ScriptDrafts = f.ScriptDrafts.Count == 0 ? null : new(f.ScriptDrafts),
                    })
                    .ToList(),
            });
        }

        return JsonSerializer.Serialize(dto, JsonOptions);
    }

    private static Dictionary<string, string> Sorted(Dictionary<string, string> texts) =>
        texts.OrderBy(t => t.Key, StringComparer.Ordinal).ToDictionary(t => t.Key, t => t.Value);

    private static ScriptItemDto ToDto(ScriptItem item, string? kind, IEnumerable<ScriptItem>? items)
    {
        static string? Text(string s) => s.Length == 0 ? null : s;
        return new ScriptItemDto
        {
            Id = Text(item.Id),
            Kind = kind,
            Name = Text(item.Name),
            Description = Text(item.Description),
            Image = Text(item.Image),
            Script = Text(PdxWriter.Write(item.Body)),
            ScriptDrafts = item.ScriptDrafts.Count == 0 ? null : new(item.ScriptDrafts),
            Items = items?.Select(i => ToDto(i, null, null)).ToList(),
        };
    }

    private static ScriptItemDto ToDto(Technology tech)
    {
        var dto = ToDto(tech, tech.IsGame ? "game" : null, null);
        dto.Script = PdxWriter.Write(tech.Build());
        return dto;
    }

    private static ScriptItemDto ToDto(BalanceOfPower balance)
    {
        var dto = ToDto(balance, null, null);
        dto.Items = balance.Sides.Select(s => ToDto(s, null, s.Ranges)).ToList();
        dto.Middle = balance.Middle.Select(r => ToDto(r, null, null)).ToList();
        dto.Country = balance.CountryTag.Length == 0 ? null : balance.CountryTag;
        dto.StartsActive = balance.StartsActive ? true : null;
        return dto;
    }

    private static ScriptItemDto ToDto(Faction faction)
    {
        static List<string>? List(List<string> ids) => ids.Count == 0 ? null : ids.ToList();
        var dto = ToDto(faction, null, null);
        dto.Country = faction.LeaderTag.Length == 0 ? null : faction.LeaderTag;
        dto.StartsActive = faction.AtStart ? true : null;
        dto.Members = List(faction.Members);
        dto.Goals = List(faction.Goals);
        dto.Rules = List(faction.Rules);
        return dto;
    }

    private static T Fill<T>(T item, ScriptItemDto dto) where T : ScriptItem
    {
        item.Id = dto.Id ?? "";
        item.Name = dto.Name ?? "";
        item.Description = dto.Description ?? "";
        item.Image = dto.Image ?? "";
        try
        {
            item.Body = PdxParser.Parse(dto.Script ?? "");
        }
        catch (PdxParseException ex)
        {
            throw new ProjectFileException($"The script of {item.Id} in the project file is damaged: {ex.Message}", ex);
        }
        foreach (var (key, draft) in dto.ScriptDrafts ?? new())
            item.ScriptDrafts[key] = draft ?? "";
        return item;
    }

    public static ModProject Deserialize(string json)
    {
        ProjectDto? dto;

        try
        {
            dto = JsonSerializer.Deserialize<ProjectDto>(json);
        }
        catch (JsonException ex)
        {
            throw new ProjectFileException("The file is not a valid project file: " + ex.Message, ex);
        }

        if (dto is null || dto.FormatVersion < 1)
            throw new ProjectFileException("The file is not a IronBuilder project.");
        
        if (dto.FormatVersion > CurrentFormat)
        {
            throw new ProjectFileException(
                    $"This project was saved by a newer version of the tool (file format {dto.FormatVersion}).");
        }

        var project = new ModProject
        {
            Name = dto.Name,
            ModId = dto.ModId,
            GameVersion = dto.GameVersion,
            ModVersion = dto.ModVersion,
            ExportFolder = dto.ExportFolder,
            ImportFromFolder = dto.ImportFromFolder,
            GameInstallFolder = dto.GameInstallFolder,
            isSubmod = dto.isSubmod,
            WorldMode = dto.WorldMode,
        };

        project.Tags.AddRange(dto.Tags ?? new List<string>());

        if (dto.Ideologies is not null)
        {
            project.Ideologies.Clear();
            foreach (var ideologyDto in dto.Ideologies)
                project.Ideologies.Add(FromDto(ideologyDto));
        }

        foreach (var treeDto in dto.FocusTrees ?? new List<TreeDto>())
        {
            try
            {
                foreach (var tree in FocusTreeMapper.ReadTrees(PdxParser.Parse(treeDto.Script)))
                {
                    tree.SourceFile = treeDto.SourceFile;
                    project.FocusTrees.Add(tree);

                    foreach (var text in treeDto.Texts ?? new List<FocusTextDto>())
                    {
                        var focus = tree.FindFocus(text.Id);
                        if (focus is null)
                            continue;

                        focus.Name = text.Name;
                        focus.Description = text.Description;
                        foreach (var (section, draft) in text.ScriptDrafts ?? new())
                            focus.ScriptDrafts[section] = draft;
                    }
                }
            }
            catch (PdxParseException ex)
            {
                throw new ProjectFileException($"A focus tree in project file is damaged: {ex.Message}", ex);
            }
        }
        foreach (var countryDto in dto.Countries ?? new List<CountryDto>())
            project.Countries.Add(FromDto(countryDto));
        
        foreach (var character in dto.Characters ?? new List<Character>())
        {
            // older or hand-edited files may hold nulls where the model expects objects
            character.Id ??= "";
            character.Name ??= "";
            character.CountryTag ??= "";
            character.Portraits ??= new CharacterPortraits();
            character.ExtraScript ??= "";
            character.GameFile ??= "";
            character.NameKey ??= "";
            character.GameName ??= "";
            if (character.Leader != null) character.Leader.ExtraScript ??= "";
            if (character.Advisor != null) character.Advisor.ExtraScript ??= "";
            if (character.ArmyLeader != null) character.ArmyLeader.ExtraScript ??= "";
            if (character.NavyLeader != null) character.NavyLeader.ExtraScript ??= "";
            project.Characters.Add(character);
        }

        foreach (var spirit in dto.Spirits ?? new List<NationalSpirit>())
        {
            spirit.Id ??= "";
            spirit.Name ??= "";
            spirit.Description ??= "";
            spirit.CountryTag ??= "";
            spirit.Picture ??= "";
            spirit.AllowedScript ??= "";
            spirit.ExtraScript ??= "";
            spirit.Modifiers = (spirit.Modifiers ?? new List<SpiritModifier>())
                .Where(m => m != null)
                .Select(m => new SpiritModifier(m.Key ?? "", m.Value ?? ""))
                .ToList();
            project.Spirits.Add(spirit);
        }

        foreach (var c in dto.DecisionCategories ?? new())
        {
            var category = Fill(new DecisionCategory { IsGame = c.Kind == "game" }, c);
            category.Decisions.AddRange((c.Items ?? new()).Select(d => Fill(new Decision(), d)));
            project.DecisionCategories.Add(category);
        }

        foreach (var c in dto.LawCategories ?? new())
        {
            var category = Fill(new LawCategory { IsGame = c.Kind == "game" }, c);
            category.Laws.AddRange((c.Items ?? new()).Select(l => Fill(new Law(), l)));
            project.LawCategories.Add(category);
        }
        project.LawRowName = dto.LawRowName ?? "Laws";
        project.LawsInGovernmentRow = dto.LawsInGovernmentRow == true;

        foreach (var t in dto.Technologies ?? new())
        {
            var tech = Fill(new Technology { IsGame = t.Kind == "game" }, t);
            tech.Take(tech.Body);
            project.Technologies.Add(tech);
        }

        foreach (var e in dto.Equipment ?? new())
            project.Equipment.Add(Fill(new EquipmentType { IsGame = e.Kind == "game", ShortName = e.ShortName ?? "" }, e));

        foreach (var b in dto.Balances ?? new())
        {
            var balance = Fill(new BalanceOfPower { CountryTag = b.Country ?? "", StartsActive = b.StartsActive == true }, b);
            balance.Middle.AddRange((b.Middle ?? new()).Select(r => Fill(new BalanceRange(), r)));
            foreach (var s in b.Items ?? new())
            {
                var side = Fill(new BalanceSide(), s);
                side.Ranges.AddRange((s.Items ?? new()).Select(r => Fill(new BalanceRange(), r)));
                balance.Sides.Add(side);
            }
            project.Balances.Add(balance);
        }

        foreach (var f in dto.Factions ?? new())
        {
            var faction = Fill(new Faction { LeaderTag = f.Country ?? "", AtStart = f.StartsActive == true }, f);
            faction.Members.AddRange((f.Members ?? new()).Where(m => m != null));
            faction.Goals.AddRange((f.Goals ?? new()).Where(g => g != null));
            faction.Rules.AddRange((f.Rules ?? new()).Where(r => r != null));
            project.Factions.Add(faction);
        }
        project.FactionGoals.AddRange((dto.FactionGoals ?? new()).Select(g => Fill(new FactionGoal(), g)));
        foreach (var g in dto.FactionRuleGroups ?? new())
        {
            var group = Fill(new FactionRuleGroup(), g);
            group.Rules.AddRange((g.Items ?? new()).Select(r => Fill(new FactionRule(), r)));
            project.FactionRuleGroups.Add(group);
        }

        foreach (var e in dto.Events ?? new())
        {
            var ev = Fill(new ModEvent { Kind = e.Kind == ModEvent.News ? ModEvent.News : ModEvent.Country }, e);
            ev.Options.AddRange((e.Items ?? new()).Select(o => Fill(new EventOption(), o)));
            project.Events.Add(ev);
        }

        project.HideGameScenarios = dto.HideGameScenarios == true;
        foreach (var s in (dto.Scenarios ?? new()).Where(s => s != null))
        {
            s.Id ??= "";
            s.Name ??= "";
            s.Description ??= "";
            s.Date ??= "";
            s.Picture ??= "";
            s.DefaultCountry ??= "";
            s.ExtraScript ??= "";
            s.Countries = (s.Countries ?? new()).Where(c => c != null).ToList();
            foreach (var c in s.Countries)
            {
                c.Tag ??= "";
                c.History ??= "";
                c.Ideology ??= "";
                c.ExtraScript ??= "";
                c.Ideas = (c.Ideas ?? new()).Where(i => i != null).ToList();
                c.Focuses = (c.Focuses ?? new()).Where(f => f != null).ToList();
            }
            project.Scenarios.Add(s);
        }

        foreach (var file in dto.ProtectedFiles ?? new List<string>())
            project.ProtectedFiles.Add(file);

        project.ReplacePaths.AddRange((dto.ReplacePaths ?? new()).Where(p => p != null));
        project.Languages.AddRange((dto.Languages ?? new()).Where(GameLanguages.IsOther).Distinct());
        foreach (var (key, text) in dto.CustomTexts ?? new())
            project.CustomTexts[key] = text ?? "";
        foreach (var (language, texts) in dto.Translations ?? new())
            foreach (var (key, text) in texts ?? new())
                if (!string.IsNullOrWhiteSpace(text))
                    project.TranslationsTo(language)[key] = text;

        if (dto.MapEdits is { } mapEdits)
            ReadMapEdits(mapEdits, project.MapEdits);

        foreach (var edit in dto.StateEdits ?? new List<StateEditDto>())
        {
            if (edit.Id > 0 && !string.IsNullOrWhiteSpace(edit.Owner))
                project.StateEdits[edit.Id] = new StateOwnership(edit.Owner, edit.Controller, edit.Cores ?? new(), edit.Claims ?? new());
        }
        foreach (var d in dto.StateDetails ?? new List<StateDetailDto>())
        {
            if (d.Id <= 0)
                continue;
            var provinceBuildings = new List<ProvinceBuilding>();
            foreach (var line in d.ProvinceBuildings ?? new())
            {
                var f = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (f.Length == 3 && int.TryParse(f[0], out var p) && int.TryParse(f[2], out var level))
                    provinceBuildings.Add(new ProvinceBuilding(p, f[1], level));
            }
            project.StateDetailEdits[d.Id] = new StateDetails(
                d.Manpower,
                d.Category,
                d.Resources ?? new(),
                (d.VictoryPoints ?? new()).Select(v => new VictoryPoint(v.Key, v.Value)),
                d.Buildings ?? new(),
                provinceBuildings);
        }
        project.EnsureCountriesForTrees();

        return project;
    }

    private const int TilePixels = MapEdits.TileSize * MapEdits.TileSize;

    private static MapEditsDto ToDto(MapEdits e) => new()
    {
        ProvinceTiles = e.ProvinceTiles.OrderBy(t => t.Key).ToDictionary(t => t.Key, t => MapEdits.Pack(t.Value)),
        TerrainTiles = e.TerrainTiles.OrderBy(t => t.Key).ToDictionary(t => t.Key, t => MapEdits.Pack(t.Value)),
        Definitions = e.Definitions.OrderBy(d => d.Key).Select(d => ProvinceDefinitions.Format(d.Value)).ToList(),
        ProvinceState = new Dictionary<int, int>(e.ProvinceState),
        ProvinceRegion = new Dictionary<int, int>(e.ProvinceRegion),
        NewStates = e.NewStates.Count == 0 ? null : e.NewStates.Values.OrderBy(s => s.Id)
            .Select(s => new NewStateDto { Id = s.Id, Name = s.Name, Category = s.Category, Manpower = s.Manpower, Owner = s.Owner })
            .ToList(),
    };

    private static void ReadMapEdits(MapEditsDto dto, MapEdits target)
    {
        try
        {
            foreach (var (key, text) in dto.ProvinceTiles ?? new())
                target.ProvinceTiles[key] = MapEdits.Unpack<ushort>(text, TilePixels);
            foreach (var (key, text) in dto.TerrainTiles ?? new())
                target.TerrainTiles[key] = MapEdits.Unpack<byte>(text, TilePixels);
        }
        catch (Exception ex) when (ex is FormatException or InvalidDataException)
        {
            throw new ProjectFileException("The map changes in the project file are damaged: " + ex.Message, ex);
        }

        var warnings = new List<string>();
        foreach (var d in ProvinceDefinitions.Parse(string.Join("\n", dto.Definitions ?? new()), warnings))
            target.Definitions[d.Id] = d;
        foreach (var (k, v) in dto.ProvinceState ?? new())
            target.ProvinceState[k] = v;
        foreach (var (k, v) in dto.ProvinceRegion ?? new())
            target.ProvinceRegion[k] = v;
        foreach (var s in dto.NewStates ?? new())
        {
            if (s.Id > 0 && !string.IsNullOrWhiteSpace(s.Owner))
            {
                target.NewStates[s.Id] = new NewState(
                    s.Id, s.Name, string.IsNullOrWhiteSpace(s.Category) ? StateOperations.DefaultCategory : s.Category, s.Manpower, s.Owner);
            }
        }
    }

    private static IdeologyDto ToDto(IdeologyGroup g) => new()
    {
        Id = g.Id,
        Name = NullIfEmpty(g.Name),
        Noun = NullIfEmpty(g.Noun),
        Description = NullIfEmpty(g.Description),
        Color = g.Color,
        Types = g.SubIdeologies.Select(s => new SubIdeologyDto
        {
            Id = s.Id,
            Name = NullIfEmpty(s.Name),
            Description = NullIfEmpty(s.Description),
            CanBeRandomlySelected = s.CanBeRandomlySelected,
            ExtraScript = NullIfEmpty(s.ExtraScript),
        }).ToList(),
        Rules = g.Rules.Count == 0 ? null : new Dictionary<string, bool>(g.Rules),
        CanHostGovernmentInExile = g.CanHostGovernmentInExile,
        CanCollaborate = g.CanCollaborate,
        AiBehaviour = NullIfEmpty(g.AiBehaviour),
        WarImpactOnWorldTension = g.WarImpactOnWorldTension,
        FactionImpactOnWorldTension = g.FactionImpactOnWorldTension,
        ExtraScript = NullIfEmpty(g.ExtraScript),
    };

    private static IdeologyGroup FromDto(IdeologyDto dto)
    {
        var g = new IdeologyGroup(dto.Id)
        {
            Name = dto.Name ?? "",
            Noun = dto.Noun ?? "",
            Description = dto.Description ?? "",
            CanHostGovernmentInExile = dto.CanHostGovernmentInExile,
            CanCollaborate = dto.CanCollaborate,
            AiBehaviour = dto.AiBehaviour ?? "",
            WarImpactOnWorldTension = dto.WarImpactOnWorldTension,
            FactionImpactOnWorldTension = dto.FactionImpactOnWorldTension,
            ExtraScript = dto.ExtraScript ?? "",
        };
        if (dto.Color is { } color)
            g.Color = color;

        if (dto.Types is { } types)
        {
            foreach (var t in types)
            {
                g.SubIdeologies.Add(new SubIdeology(t.Id)
                {
                    Name = t.Name ?? "",
                    Description = t.Description ?? "",
                    CanBeRandomlySelected = t.CanBeRandomlySelected,
                    ExtraScript = t.ExtraScript ?? "",
                });
            }
        }
        else
        {
            foreach (var id in dto.SubIdeologies ?? new List<string>())
                g.SubIdeologies.Add(new SubIdeology(id));
        }

        foreach (var pair in dto.Rules ?? new Dictionary<string, bool>())
            g.Rules[pair.Key] = pair.Value;

        return g;
    }

    private static string? NullIfEmpty(string? text) => string.IsNullOrEmpty(text) ? null : text;

    private static CountryDto ToDto(Country c) => new()
    {
        Tag = c.Tag,
        Name = c.Name,
        DefinitieName = c.DefinitieName,
        Adjective = c.Adjective,
        CapitalStateId = c.CapitalStateId,
        RulingIdeology = c.RulingIdeology,
        InitialLeaderSubIdeology = c.InitialLeaderSubIdeology,
        ElectionsAllowed = c.ElectionsAllowed,
        ElectionFrequency = c.ElectionFrequency,
        LastElection = c.LastElection,
        PartyPopularity = new Dictionary<string, int>(c.PartyPopularity),
        PartyNames = new Dictionary<string, PartyName>(c.PartyNames),
        IdeologyNames = new Dictionary<string, string>(c.IdeologyNames),
        IdeologyDefiniteNames = new Dictionary<string, string>(c.IdeologyDefiniteNames),
        IdeologyAdjectives = new Dictionary<string, string>(c.IdeologyAdjectives),
        Stability = c.Stability,
        WarSupport = c.WarSupport,
        ResearchSlots = c.ResearchSlots,
        Convoys = c.Convoys,
        Subjects = new List<SubjectRelation>(c.Subjects),
        StartingTechnologies = new List<string>(c.StartingTechnologies),
        StartingLaws = new List<string>(c.StartingLaws),
        Stockpile = new Dictionary<string, int>(c.Stockpile),
        CosmeticIdentities = new List<CosmeticIdentity>(c.CosmeticIdentities),
        StartingCosmeticTag = c.StartingCosmeticTag,
        HistoryScript = c.HistoryScript,
        GraphicalCulture = c.GraphicalCulture,
        GraphicalCulture2d = c.GraphicalCulture2d,
        MapColor = c.MapColor,
        Flags = c.Flags.ToDictionary(p => p.Key, p => p.Value.Copy()),
        StartingSpirits = c.StartingSpirits.Count == 0 ? null : new List<string>(c.StartingSpirits),
        Forces = c.Forces.IsEmpty ? null : c.Forces,
        Variants = c.Variants.Count == 0 ? null : c.Variants,
        NamesFrom = string.IsNullOrEmpty(c.NamesFrom) ? null : c.NamesFrom,
        MaleNames = c.MaleNames.Count == 0 ? null : new List<string>(c.MaleNames),
        FemaleNames = c.FemaleNames.Count == 0 ? null : new List<string>(c.FemaleNames),
        Surnames = c.Surnames.Count == 0 ? null : new List<string>(c.Surnames),
    };

    private static Country FromDto(CountryDto dto)
    {
        var c = new Country(dto.Tag, dto.Name);

        c.DefinitieName = dto.DefinitieName ?? c.DefinitieName;
        c.Adjective = dto.Adjective ?? c.Adjective;
        c.CapitalStateId = dto.CapitalStateId;

        c.RulingIdeology = dto.RulingIdeology ?? c.RulingIdeology;
        c.InitialLeaderSubIdeology = dto.InitialLeaderSubIdeology ?? c.InitialLeaderSubIdeology;
        c.ElectionsAllowed = dto.ElectionsAllowed ?? c.ElectionsAllowed;
        c.ElectionFrequency = dto.ElectionFrequency ?? c.ElectionFrequency;
        c.LastElection = dto.LastElection;

        if (dto.PartyPopularity is { } popularity)
            foreach (var pair in popularity) c.PartyPopularity[pair.Key] = pair.Value;
        if (dto.PartyNames is { } partyNames)
            foreach (var pair in partyNames) c.PartyNames[pair.Key] = pair.Value;
        if (dto.IdeologyNames is { } ideologyNames)
            foreach (var pair in ideologyNames) c.IdeologyNames[pair.Key] = pair.Value;
        if (dto.IdeologyDefiniteNames is { } definiteNames)
            foreach (var pair in definiteNames) c.IdeologyDefiniteNames[pair.Key] = pair.Value;
        if (dto.IdeologyAdjectives is { } adjectives)
            foreach (var pair in adjectives) c.IdeologyAdjectives[pair.Key] = pair.Value;

        c.Stability = dto.Stability ?? c.Stability;
        c.WarSupport = dto.WarSupport ?? c.WarSupport;
        c.ResearchSlots = dto.ResearchSlots ?? c.ResearchSlots;
        c.Convoys = dto.Convoys ?? c.Convoys;

        if (dto.Subjects is { } subjects) c.Subjects.AddRange(subjects);
        if (dto.StartingTechnologies is { } techs) c.StartingTechnologies.AddRange(techs);
        if (dto.StartingLaws is { } laws) c.StartingLaws.AddRange(laws);
        if (dto.Stockpile is { } stockpile)
            foreach (var pair in stockpile) c.Stockpile[pair.Key] = pair.Value;
        if (dto.CosmeticIdentities is { } identities) c.CosmeticIdentities.AddRange(identities);
        c.StartingCosmeticTag = dto.StartingCosmeticTag ?? c.StartingCosmeticTag;

        c.HistoryScript = dto.HistoryScript ?? c.HistoryScript;
        c.GraphicalCulture = dto.GraphicalCulture ?? c.GraphicalCulture;
        c.GraphicalCulture2d = dto.GraphicalCulture2d ?? c.GraphicalCulture2d;
        c.MapColor = dto.MapColor ?? c.MapColor;
        if (dto.Flags is { } flags)
            foreach (var pair in flags) c.Flags[pair.Key] = pair.Value;

        c.StartingSpirits = dto.StartingSpirits ?? new List<string>();
        c.Forces = dto.Forces?.Cleaned() ?? new StartingForces();
        c.Variants = (dto.Variants ?? new()).Where(v => v != null).Select(v => v.Cleaned()).ToList();
        c.NamesFrom = dto.NamesFrom ?? "";
        c.MaleNames = dto.MaleNames ?? new List<string>();
        c.FemaleNames = dto.FemaleNames ?? new List<string>();
        c.Surnames = dto.Surnames ?? new List<string>();

        return c;
        
    }

    public static void Save(ModProject project, string path)
    {
        var json = Serialize(project);

        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        // write the new version next to the target first, so a failed write never damages the old file.
        var temp = path + ".tmp";
        File.WriteAllText(temp, json, new UTF8Encoding(false));

        if (File.Exists(path))
        {
            File.Copy(path, path + ".bak", overwrite: true);
            File.Move(temp, path, overwrite: true);
        }
        else
        {
            File.Move(temp, path);
        }

        project.FilePath = path;
    }

    public static ModProject Load(string path)
    {
        var project = Deserialize(File.ReadAllText(path));
        project.FilePath = path;
        return project;
    }
}