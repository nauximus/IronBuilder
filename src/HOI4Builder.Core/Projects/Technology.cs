using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// Where a technology is drawn: a folder (tab) of the research screen and a place on its grid.
public sealed record TechPlace(string Folder, int X, int Y);

// Something a technology lists, with the number that goes with it: the cost factor of a path, the
// level of a building; empty when there is none.
public sealed record TechEntry(string Id, string Value = "");

// One of the mod's technologies, or a changed copy of one of the game's. The parts below are read
// out of the script; Body keeps the rest of it: cost, year, modifiers, bonuses, effects.
public sealed class Technology : ScriptItem
{
    // one of the game's: the whole technology is here, and export puts it in the game's place
    public bool IsGame { get; set; }

    public List<TechPlace> Places { get; } = new();
    public List<TechEntry> Paths { get; } = new();          // what it leads to
    public List<string> Categories { get; } = new();
    public List<string> Equipment { get; } = new();
    public List<string> Modules { get; } = new();
    public List<string> Units { get; } = new();
    public List<TechEntry> Buildings { get; } = new();
    public List<string> Exclusives { get; } = new();        // XOR
    public List<string> Requires { get; } = new();          // dependencies: all of them, besides a path

    // "icon" is not the game's key: the game finds a technology's picture by the sprite's name, GFX_<id>_medium
    public override string PictureKey => "icon";

    public override IReadOnlyList<ScriptField> Fields { get; } = new[]
    {
        new ScriptField("icon", "Icon", ScriptFieldKind.Text, Optional: true),
        new ScriptField("start_year", "Year", ScriptFieldKind.Integer, Optional: true),
        new ScriptField("research_cost", "Research cost", ScriptFieldKind.Decimal, Optional: true),
        new ScriptField("sub_tech_index", "Place in its box", ScriptFieldKind.Integer, Optional: true),
        new ScriptField("show_equipment_icon", "Show the equipment's icon", ScriptFieldKind.YesNo, "no", true),
        new ScriptField("force_use_small_tech_layout", "Small box", ScriptFieldKind.YesNo, "no", true),
    };

    public override IReadOnlyList<string> Sections { get; } = new[] { "allow", "allow_branch", "on_research_complete", "ai_will_do" };

    public bool UnlocksEquipment => Equipment.Count > 0;

    public HealthTarget Target => new(HealthArea.Technology, TechnologyId: Id);

    // a copy that shares no list with this one
    public Technology Copy()
    {
        var copy = CopyTo(new Technology { IsGame = IsGame });
        copy.Places.AddRange(Places);
        copy.Paths.AddRange(Paths);
        copy.Categories.AddRange(Categories);
        copy.Equipment.AddRange(Equipment);
        copy.Modules.AddRange(Modules);
        copy.Units.AddRange(Units);
        copy.Buildings.AddRange(Buildings);
        copy.Exclusives.AddRange(Exclusives);
        copy.Requires.AddRange(Requires);
        return copy;
    }

    public static Technology Read(string id, PdxBlock block, bool isGame = false)
    {
        var tech = new Technology { Id = id, IsGame = isGame };
        tech.Take(block);
        return tech;
    }

    // Moves the parts this class knows out of a technology's block; a line with more to it than
    // the page shows stays in Body.
    public void Take(PdxBlock block)
    {
        var body = new PdxBlock();
        body.DanglingComments.AddRange(block.DanglingComments);
        foreach (var entry in block.Entries)
            if (entry.Operator != PdxOperator.Equal || entry.Value is not PdxBlock b || !TakeEntry(entry.Key, b))
                body.Entries.Add(entry);
        Body = body;
    }

    private bool TakeEntry(string? key, PdxBlock b)
    {
        bool Words(List<string> list)
        {
            if (b.Entries.Any(e => !e.IsBare || e.Value is not PdxScalar))
                return false;
            list.AddRange(b.BareScalars().Where(w => !list.Contains(w)));
            return true;
        }

        bool Pair(string idKey, string valueKey, List<TechEntry> list)
        {
            if (b.GetString(idKey) is not { Length: > 0 } id
                || b.Entries.Any(e => e.Value is not PdxScalar || e.Key != idKey && e.Key != valueKey) || list.Any(x => x.Id == id))
                return false;
            list.Add(new TechEntry(id, b.GetString(valueKey) ?? ""));
            return true;
        }

        switch (key)
        {
            case "folder" when b.GetString("name") is { } folder && b.GetBlock("position") is { } at
                               && at.GetInt("x") is { } x && at.GetInt("y") is { } y && b.Entries.Count == 2 && at.Entries.Count == 2:
                Places.Add(new TechPlace(folder, x, y));
                return true;
            case "path":
                return Pair("leads_to_tech", "research_cost_coeff", Paths);
            case "enable_building":
                return Pair("building", "level", Buildings);
            case "categories":
                return Words(Categories);
            case "enable_equipments":
                return Words(Equipment);
            case "enable_equipment_modules":
                return Words(Modules);
            case "enable_subunits":
                return Words(Units);
            case "XOR" or "xor":
                return Words(Exclusives);
            case "dependencies" when b.Entries.All(e => e is { Key: not null, Value: PdxScalar { Text: "1" } }):
                Requires.AddRange(b.Entries.Select(e => e.Key!).Where(k => !Requires.Contains(k)));
                return true;
            default:
                return false;
        }
    }

    // the technology as the game reads it
    public PdxBlock Build()
    {
        var block = new PdxBlock();
        void Words(string key, List<string> list)
        {
            if (list.Count == 0)
                return;
            var b = block.AddBlock(key);
            foreach (var id in list)
                b.AddBare(id);
        }

        Words("enable_equipments", Equipment);
        Words("enable_equipment_modules", Modules);
        Words("enable_subunits", Units);
        foreach (var b in Buildings)
        {
            var e = block.AddBlock("enable_building").Add("building", b.Id);
            if (b.Value.Length > 0)
                e.Add("level", b.Value);
        }
        foreach (var path in Paths)
            block.AddBlock("path").Add("leads_to_tech", path.Id).Add("research_cost_coeff", path.Value.Length > 0 ? path.Value : "1");
        if (Requires.Count > 0)
        {
            var requires = block.AddBlock("dependencies");
            foreach (var id in Requires)
                requires.Add(id, "1");
        }
        Words("XOR", Exclusives);
        foreach (var place in Places)
        {
            var folder = block.AddBlock("folder").Add("name", place.Folder);
            folder.AddBlock("position").Add("x", TechnologyText.Number(place.X)).Add("y", TechnologyText.Number(place.Y));
        }
        block.Entries.AddRange(Body.Entries);
        block.DanglingComments.AddRange(Body.DanglingComments);
        Words("categories", Categories);
        return block;
    }
}

// The project's technologies, for the pages and checks that work with technologies in general.
public static class ProjectTechnologies
{
    public static IEnumerable<Technology> Own(ModProject project) => project.Technologies.Where(t => !t.IsGame);

    // the project's technology of that id, or else the game's
    public static Technology? Find(ModProject project, string id) =>
        project.Technologies.FirstOrDefault(t => t.Id == id) ?? GameTechnologies.For(project).All.GetValueOrDefault(id);

    // everything in force, with the project's in place of the game's
    public static IEnumerable<Technology> Effective(ModProject project)
    {
        var ids = project.Technologies.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        return GameTechnologies.For(project).All.Values.Where(t => !ids.Contains(t.Id)).Concat(project.Technologies);
    }

    public static string NameOf(ModProject project, Technology tech) =>
        tech.Name.Length > 0 ? tech.Name : GameTechnologies.For(project).NameOf(tech);

    // the technologies that unlock a unit type or equipment: the game's and the project's
    public static IReadOnlyList<string> Unlocking(ModProject project, string id)
    {
        var game = GameForces.For(project).TechnologiesFor(id);
        if (project.Technologies.Count == 0)
            return game;
        return game.Where(g => project.Technologies.All(t => t.Id != g))
            .Concat(project.Technologies.Where(t => t.Equipment.Contains(id) || t.Units.Contains(id)).Select(t => t.Id)).Distinct().ToList();
    }

    // The project's technology of that id. One of the game's is copied into the project first: before
    // the returned copy can be changed, run the commands added to the list.
    public static Technology? ForChange(ModProject project, string id, List<IEditCommand> commands)
    {
        if (project.Technologies.FirstOrDefault(t => t.Id == id) is { } tech)
            return tech;
        if (GameTechnologies.For(project).All.GetValueOrDefault(id) is not { } game)
            return null;
        var copy = game.Copy();
        commands.Add(new ListContentsCommand<Technology>($"Change {id}", project.Technologies, project.Technologies.Append(copy)));
        return copy;
    }

    public static IEditCommand AddPath(Technology from, string to, string cost = "1") =>
        new ListContentsCommand<TechEntry>($"Add a path from {from.Id} to {to}", from.Paths, from.Paths.Append(new TechEntry(to, cost)));

    // what else has to change when a technology gets another id
    public static IEnumerable<IEditCommand> RenameCommands(ModProject project, string from, string to)
    {
        foreach (var t in project.Technologies)
        {
            var description = $"Rename {from} to {to} in {t.Id}";
            if (t.Paths.Any(p => p.Id == from))
                yield return new ListContentsCommand<TechEntry>(description, t.Paths, t.Paths.Select(p => p.Id == from ? p with { Id = to } : p));
            foreach (var list in new[] { t.Exclusives, t.Requires })
                if (list.Contains(from))
                    yield return new ListContentsCommand<string>(description, list, list.Select(x => x == from ? to : x));
        }
        foreach (var c in project.Countries)
            if (c.StartingTechnologies.Contains(from))
                yield return new ListContentsCommand<string>($"Rename {from} to {to} in {c.Tag}", c.StartingTechnologies,
                    c.StartingTechnologies.Select(x => x == from ? to : x));
    }
}
