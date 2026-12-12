using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// How the Equipment page groups equipment: what the production screen shows it under.
public enum EquipmentCategory { Land, Armour, Naval, Air }

// One of the mod's equipment types or archetypes (common/units/equipment), or a changed copy of
// one of the game's. Its lines are in Body: year, archetype, parent, stats, resources, module
// slots; the page shows the usual ones as boxes and the rest as script.
public sealed class EquipmentType : ScriptItem
{
    // one of the game's: the whole block is here, and export puts it in the game's file in its place
    public bool IsGame { get; set; }

    // <id>_short: the name the production screen uses where there is little room
    public string ShortName { get; set; } = "";

    public override string PictureKey => "picture";

    // the numbers the game's equipment has, in the order the page shows them
    public static readonly IReadOnlyList<(string Key, string Label, EquipmentCategory? Only)> Stats = new (string, string, EquipmentCategory?)[]
    {
        ("reliability", "Reliability", null),
        ("maximum_speed", "Speed", null),
        ("fuel_consumption", "Fuel use", null),
        ("defense", "Defense", EquipmentCategory.Land),
        ("breakthrough", "Breakthrough", EquipmentCategory.Land),
        ("hardness", "Hardness", EquipmentCategory.Land),
        ("armor_value", "Armor", null),
        ("soft_attack", "Soft attack", EquipmentCategory.Land),
        ("hard_attack", "Hard attack", EquipmentCategory.Land),
        ("ap_attack", "Piercing", EquipmentCategory.Land),
        ("air_attack", "Air attack", null),
        ("max_strength", "HP", null),
        ("max_organisation", "Organisation", null),
        ("weight", "Weight", null),
        ("naval_speed", "Naval speed", EquipmentCategory.Naval),
        ("naval_range", "Naval range", EquipmentCategory.Naval),
        ("lg_attack", "Light attack", EquipmentCategory.Naval),
        ("lg_armor_piercing", "Light piercing", EquipmentCategory.Naval),
        ("hg_attack", "Heavy attack", EquipmentCategory.Naval),
        ("hg_armor_piercing", "Heavy piercing", EquipmentCategory.Naval),
        ("torpedo_attack", "Torpedo", EquipmentCategory.Naval),
        ("sub_attack", "Depth charges", EquipmentCategory.Naval),
        ("anti_air_attack", "Anti-air", EquipmentCategory.Naval),
        ("surface_detection", "Surface detection", EquipmentCategory.Naval),
        ("sub_detection", "Sub detection", EquipmentCategory.Naval),
        ("surface_visibility", "Surface visibility", EquipmentCategory.Naval),
        ("sub_visibility", "Sub visibility", EquipmentCategory.Naval),
        ("naval_dominance_factor", "Naval dominance", EquipmentCategory.Naval),
        ("naval_weather_penalty_factor", "Weather penalty", EquipmentCategory.Naval),
        ("carrier_size", "Carrier size", EquipmentCategory.Naval),
        ("air_range", "Air range", EquipmentCategory.Air),
        ("air_agility", "Agility", EquipmentCategory.Air),
        ("air_defence", "Air defence", EquipmentCategory.Air),
        ("air_superiority", "Air superiority", EquipmentCategory.Air),
        ("air_ground_attack", "Ground attack", EquipmentCategory.Air),
        ("air_bombing", "Bombing", EquipmentCategory.Air),
        ("naval_strike_attack", "Naval attack", EquipmentCategory.Air),
        ("naval_strike_targetting", "Naval targeting", EquipmentCategory.Air),
    };

    private static readonly ScriptField[] AllFields = new[]
        {
            new ScriptField("picture", "Picture", ScriptFieldKind.Text, Optional: true),
            new ScriptField("year", "Year", ScriptFieldKind.Integer, Optional: true),
            new ScriptField("is_archetype", "Archetype", ScriptFieldKind.YesNo, "no", true),
            new ScriptField("archetype", "Of archetype", ScriptFieldKind.Text, Optional: true),
            new ScriptField("parent", "Improves on", ScriptFieldKind.Text, Optional: true),
            new ScriptField("type", "Type", ScriptFieldKind.Text, Optional: true),
            new ScriptField("is_buildable", "Can be built", ScriptFieldKind.YesNo, "yes", true),
            new ScriptField("active", "Active", ScriptFieldKind.YesNo, "no", true),
            new ScriptField("priority", "Priority", ScriptFieldKind.Integer, Optional: true),
            new ScriptField("visual_level", "Visual level", ScriptFieldKind.Integer, Optional: true),
            new ScriptField("build_cost_ic", "Cost", ScriptFieldKind.Decimal, Optional: true),
            new ScriptField("manpower", "Manpower", ScriptFieldKind.Integer, Optional: true),
            new ScriptField("lend_lease_cost", "Lend-lease cost", ScriptFieldKind.Decimal, Optional: true),
            new ScriptField("interface_category", "Production tab", ScriptFieldKind.Text, Optional: true),
            new ScriptField("group_by", "Group by", ScriptFieldKind.Text, Optional: true),
        }
        .Concat(Stats.Select(s => new ScriptField(s.Key, s.Label, ScriptFieldKind.Decimal, Optional: true))).ToArray();

    public override IReadOnlyList<ScriptField> Fields => AllFields;

    public override IReadOnlyList<string> Sections { get; } = new[] { "resources", "upgrades", "can_be_produced", "can_be_lend_leased" };

    public HealthTarget Target => new(HealthArea.Equipment, EquipmentId: Id);

    public bool IsArchetype => ItemScript.GetField(this, "is_archetype") == "yes";
    public string Archetype => IsArchetype ? Id : ItemScript.GetField(this, "archetype");
    public string Parent => ItemScript.GetField(this, "parent");

    // resource -> amount, as the resources block has them
    public IReadOnlyList<(string Id, string Amount)> Resources =>
        (ItemScript.GetBlock(this, "resources")?.Entries ?? new())
        .Where(e => e is { Key: not null, Value: PdxScalar }).Select(e => (e.Key!, ((PdxScalar)e.Value).Text)).ToList();

    public IReadOnlyList<string> Upgrades => ItemScript.GetBlock(this, "upgrades")?.BareScalars().ToList() ?? new List<string>();

    public EquipmentType Copy() => CopyTo(new EquipmentType { IsGame = IsGame, ShortName = ShortName });

    public static EquipmentType Read(string id, PdxBlock block, bool isGame = false) => new() { Id = id, IsGame = isGame, Body = block };

    public static IEditCommand SetResources(EquipmentType item, IEnumerable<(string Id, string Amount)> resources, string description)
    {
        var block = new PdxBlock();
        foreach (var (id, amount) in resources)
            block.Add(id, amount);
        return ItemScript.SetBlock(item, "resources", block.Entries.Count == 0 ? null : block, description);
    }

    public static IEditCommand SetUpgrades(EquipmentType item, IEnumerable<string> upgrades, string description)
    {
        var block = new PdxBlock();
        foreach (var id in upgrades)
            block.AddBare(id);
        return ItemScript.SetBlock(item, "upgrades", block.Entries.Count == 0 ? null : block, description);
    }
}

// A module in one slot of a variant.
public sealed record VariantModule(string Slot, string Module);

// An upgrade of a variant (the older ships and planes, and the tank designer's engine and armor).
public sealed record VariantUpgrade(string Id, int Level);

// A design a country starts with: create_equipment_variant in its history. Saved inside the country.
public sealed class EquipmentVariant
{
    public string Type { get; set; } = "";
    public string Name { get; set; } = "";
    public List<VariantModule> Modules { get; set; } = new();
    public List<VariantUpgrade> Upgrades { get; set; } = new();
    public bool Obsolete { get; set; }
    public bool WithoutTech { get; set; }          // allow_without_tech: made even if the country lacks the technology
    public string Icon { get; set; } = "";         // a sprite, GFX_..._medium
    public string Script { get; set; } = "";       // other lines of the block, such as design_team

    public EquipmentVariant Copy() => new()
    {
        Type = Type, Name = Name, Modules = Modules.ToList(), Upgrades = Upgrades.ToList(),
        Obsolete = Obsolete, WithoutTech = WithoutTech, Icon = Icon, Script = Script,
    };

    internal EquipmentVariant Cleaned()
    {
        Type ??= "";
        Name ??= "";
        Icon ??= "";
        Script ??= "";
        Modules = (Modules ?? new()).Where(m => m is { Slot: not null, Module: not null }).ToList();
        Upgrades = (Upgrades ?? new()).Where(u => u is { Id: not null }).ToList();
        return this;
    }

    public string? ModuleIn(string slot) => Modules.FirstOrDefault(m => m.Slot == slot)?.Module;

    // ---------------- Script ----------------

    // the block as history writes it
    public PdxBlock Build()
    {
        var block = new PdxBlock();
        block.Add("name", Name, quoted: true);
        block.Add("type", Type);
        if (Modules.Count > 0)
        {
            var modules = block.AddBlock("modules");
            foreach (var m in Modules)
                modules.Add(m.Slot, m.Module);
        }
        if (Upgrades.Count > 0)
        {
            var upgrades = block.AddBlock("upgrades");
            foreach (var u in Upgrades)
                upgrades.Add(u.Id, u.Level.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        if (Obsolete)
            block.Add("obsolete", "yes");
        if (WithoutTech)
            block.Add("allow_without_tech", "yes");
        if (Icon.Trim().Length > 0)
            block.Add("icon", Icon.Trim(), quoted: true);
        if (Script.Trim().Length > 0 && PdxParser.TryParse(Script, out var more, out _))
        {
            block.Entries.AddRange(more.Entries);
            block.DanglingComments.AddRange(more.DanglingComments);
        }
        return block;
    }

    // a create_equipment_variant block, or null when it has no type
    public static EquipmentVariant? Read(PdxBlock block)
    {
        if (block.GetString("type") is not { Length: > 0 } type)
            return null;
        var v = new EquipmentVariant { Type = type };
        var rest = new PdxBlock();
        bool Took(PdxEntry e)
        {
            if (e.Operator != PdxOperator.Equal)
                return false;
            switch (e.Key)
            {
                case "type":
                    return e.Value is PdxScalar;
                case "name" when e.Value is PdxScalar s && v.Name.Length == 0:
                    v.Name = s.Text;
                    return true;
                case "modules" when e.Value is PdxBlock b && b.Entries.All(x => x is { Key: not null, Value: PdxScalar, Operator: PdxOperator.Equal }) && v.Modules.Count == 0:
                    v.Modules.AddRange(b.Entries.Select(x => new VariantModule(x.Key!, ((PdxScalar)x.Value).Text)));
                    return true;
                case "upgrades" when e.Value is PdxBlock b && b.Entries.All(x => x is { Key: not null, Value: PdxScalar s2 } && s2.TryGetInt(out _)) && v.Upgrades.Count == 0:
                    v.Upgrades.AddRange(b.Entries.Select(x => new VariantUpgrade(x.Key!, ((PdxScalar)x.Value).TryGetInt(out var n) ? n : 0)));
                    return true;
                case "obsolete" when e.Value is PdxScalar { IsYes: true } or PdxScalar { IsNo: true }:
                    v.Obsolete = ((PdxScalar)e.Value).IsYes;
                    return true;
                case "allow_without_tech" when e.Value is PdxScalar { IsYes: true } or PdxScalar { IsNo: true }:
                    v.WithoutTech = ((PdxScalar)e.Value).IsYes;
                    return true;
                case "icon" when e.Value is PdxScalar s && v.Icon.Length == 0:
                    v.Icon = s.Text;
                    return true;
                default:
                    return false;
            }
        }
        foreach (var e in block.Entries)
            if (!Took(e))
                rest.Entries.Add(e);
        v.Script = rest.Entries.Count == 0 ? "" : PdxWriter.Write(rest).TrimEnd();
        return v;
    }
}

// A module slot of a hull, chassis or airframe.
public sealed record EquipmentSlot(string Name, bool Required, IReadOnlyList<string> Categories)
{
    public bool IsFixed => Name.StartsWith("fixed_", StringComparison.Ordinal);
}

// An equipment type as the game will have it: the project's in place of the game's.
public sealed record EquipmentInfo(string Id, PdxBlock Body, EquipmentType? Item, string? File)
{
    public bool IsProject => Item != null;
    public bool IsArchetype => Body.Find("is_archetype")?.Value is PdxScalar { IsYes: true };
    public string? Archetype { get; init; }
    public string? Parent => Body.GetString("parent");
}

// The equipment the mod has: the game's, with the project's added and in place of the game's.
public static class ProjectEquipment
{
    public const string ArmourDlc = "No Step Back";

    public static IEnumerable<EquipmentType> Own(ModProject project) => project.Equipment.Where(e => !e.IsGame);

    public static EquipmentInfo? Find(ModProject project, string id)
    {
        if (string.IsNullOrEmpty(id))
            return null;
        if (project.Equipment.FirstOrDefault(e => e.Id == id) is { } item)
            return new EquipmentInfo(id, item.Body, item, null)
            {
                Archetype = item.IsArchetype ? id : item.Archetype is { Length: > 0 } a ? a : GameForces.Base(project).Equipment(id)?.Archetype,
            };
        return GameForces.Base(project).Equipment(id) is { } game
            ? new EquipmentInfo(id, game.Body, null, game.File) { Archetype = game.Archetype } : null;
    }

    public static bool Exists(ModProject project, string id) =>
        project.Equipment.Any(e => e.Id == id) || GameForces.Base(project).IsEquipment(id);

    // every id: the project's first
    public static IEnumerable<string> Ids(ModProject project) =>
        project.Equipment.Select(e => e.Id).Concat(GameForces.Base(project).EquipmentIds).Distinct();

    public static string NameOf(ModProject project, string id) =>
        project.Equipment.FirstOrDefault(e => e.Id == id) is { Name.Length: > 0 } item ? item.Name : GameForces.For(project).NameOf(id);

    public static string? ArchetypeOf(ModProject project, string id) => Find(project, id)?.Archetype;

    // ---------------- Stats ----------------

    // a line of the equipment, or else of its archetype, with where it came from
    public static (string Value, string From)? Value(ModProject project, string id, string key)
    {
        var info = Find(project, id);
        for (int depth = 0; info != null && depth < 3; depth++)
        {
            if (info.Body.Find(key)?.Value is PdxScalar s)
                return (s.Text, info.Id);
            if (info.Archetype is not { Length: > 0 } archetype || archetype == info.Id)
                return null;
            info = Find(project, archetype);
        }
        return null;
    }

    private static readonly HashSet<string> NavalTypes = new(StringComparer.Ordinal)
        { "capital_ship", "screen_ship", "submarine", "carrier", "convoy", "naval_transport", "naval_support", "support_ship", "floating_harbor" };

    private static readonly HashSet<string> AirTypes = new(StringComparer.Ordinal)
    {
        "fighter", "cas", "interceptor", "tactical_bomber", "strategic_bomber", "naval_bomber", "missile", "suicide", "air_transport",
        "scout_plane", "maritime_patrol_plane", "heavy_fighter", "ballistic_missile", "nuclear_missile",
    };

    // the words of type =, its own or else its archetype's
    public static IReadOnlyList<string> TypesOf(ModProject project, string id)
    {
        var info = Find(project, id);
        for (int depth = 0; info != null && depth < 3; depth++)
        {
            if (info.Body.Find("type")?.Value is PdxScalar s)
                return new[] { s.Text };
            if (info.Body.Find("type")?.Value is PdxBlock b)
                return b.BareScalars().ToList();
            if (info.Archetype is not { Length: > 0 } archetype || archetype == info.Id)
                break;
            info = Find(project, archetype);
        }
        return Array.Empty<string>();
    }

    public static EquipmentCategory CategoryOf(ModProject project, string id)
    {
        var types = TypesOf(project, id);
        if (types.Any(NavalTypes.Contains) || id.StartsWith("ship_hull", StringComparison.Ordinal))
            return EquipmentCategory.Naval;
        if (types.Any(AirTypes.Contains))
            return EquipmentCategory.Air;
        if (types.Contains("armor"))
            return EquipmentCategory.Armour;
        return Value(project, id, "interface_category")?.Value switch
        {
            "interface_category_air" => EquipmentCategory.Air,
            "interface_category_armor" => EquipmentCategory.Armour,
            "interface_category_capital_ships" or "interface_category_screen_ships" or "interface_category_other_ships" => EquipmentCategory.Naval,
            _ => EquipmentCategory.Land,
        };
    }

    // ---------------- Designers ----------------

    // the module slots, following inherit up the parent or else the archetype
    public static IReadOnlyList<EquipmentSlot> Slots(ModProject project, string id) => SlotsOf(project, id, 0);

    private static List<EquipmentSlot> SlotsOf(ModProject project, string id, int depth)
    {
        var info = depth > 20 ? null : Find(project, id);
        if (info is null)
            return new();
        List<EquipmentSlot>? up = null;
        List<EquipmentSlot> Up() => up ??= SlotsOf(project, info.Parent ?? (info.IsArchetype ? "" : info.Archetype ?? ""), depth + 1);

        var own = info.Body.Find("module_slots")?.Value;
        if (own is not PdxBlock block)
            return Up();
        var slots = new List<EquipmentSlot>();
        foreach (var entry in block.Entries.Where(e => e.Key != null))
        {
            if (entry.Value is PdxBlock b)
                slots.Add(new EquipmentSlot(entry.Key!, b.Find("required")?.Value is PdxScalar { IsYes: true },
                    b.GetBlock("allowed_module_categories")?.BareScalars().ToList() ?? new List<string>()));
            else if (entry.Value is PdxScalar s
                     && (s.Text == "inherit" ? Up().FirstOrDefault(x => x.Name == entry.Key) : slots.FirstOrDefault(x => x.Name == s.Text)) is { } copy)
                slots.Add(copy with { Name = entry.Key! });
        }
        return slots;
    }

    public static bool IsModular(ModProject project, string id) => Slots(project, id).Count > 0;

    // the upgrades a variant of it can have: its own and those up its parents and archetype
    public static IReadOnlyList<string> UpgradesOf(ModProject project, string id)
    {
        var found = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var next = new Queue<string>();
        next.Enqueue(id);
        while (next.Count > 0 && seen.Count < 30)
        {
            var at = next.Dequeue();
            if (!seen.Add(at) || Find(project, at) is not { } info)
                continue;
            if (info.Body.GetBlock("upgrades") is { } b)
                found.AddRange(b.BareScalars().Where(u => !found.Contains(u)));
            if (info.Parent is { Length: > 0 } parent)
                next.Enqueue(parent);
            if (info.Archetype is { Length: > 0 } archetype)
                next.Enqueue(archetype);
        }
        return found;
    }

    // modules that go in a slot
    public static IEnumerable<string> ModulesFor(ModProject project, EquipmentSlot slot) =>
        GameForces.For(project).ModuleCategories.Where(m => slot.Categories.Contains(m.Value)).Select(m => m.Key).OrderBy(m => m, StringComparer.Ordinal);

    // The DLC whose designer makes variants of it; null when the game has no designer for it.
    public static string? DesignerDlc(ModProject project, string id) =>
        !IsModular(project, id) ? null : CategoryOf(project, id) switch
        {
            EquipmentCategory.Naval => GameForces.NavalDlc,
            EquipmentCategory.Air => GameForces.AirDlc,
            EquipmentCategory.Armour => ArmourDlc,
            _ => null,
        };

    // The history condition a variant of it is written under: has_dlc for a design made in a
    // designer, NOT has_dlc for the game's older ships, planes and tanks that the designer replaces.
    public static (string Dlc, bool Without)? VariantCondition(ModProject project, string id)
    {
        if (DesignerDlc(project, id) is { } dlc)
            return (dlc, false);
        if (project.Equipment.Any(e => e.Id == id && !e.IsGame) || !GameForces.Base(project).IsEquipment(id))
            return null;
        return CategoryOf(project, id) switch
        {
            EquipmentCategory.Naval => (GameForces.NavalDlc, true),
            EquipmentCategory.Air => (GameForces.AirDlc, true),
            EquipmentCategory.Armour => (ArmourDlc, true),
            _ => null,
        };
    }

    // ---------------- Technologies ----------------

    // the technologies that unlock it, or its parents (the game unlocks a parent with the same tier)
    public static IReadOnlyList<string> Unlocking(ModProject project, string id) => ProjectTechnologies.Unlocking(project, id);

    // the technologies a country starts with that unlock it, or null when nothing unlocks it at all
    public static bool? CountryHas(ModProject project, Country country, string id)
    {
        var techs = Unlocking(project, id);
        if (techs.Count == 0)
            return null;
        return techs.Any(country.StartingTechnologies.Contains);
    }

    // ---------------- Variants ----------------

    // what is wrong with a variant's modules, each with the slot or module it is about
    public static IEnumerable<string> ModuleProblems(ModProject project, EquipmentVariant variant)
    {
        var slots = Slots(project, variant.Type);
        var categories = GameForces.For(project).ModuleCategories;
        if (slots.Count == 0)
        {
            if (variant.Modules.Count > 0)
                yield return $"{variant.Type} has no module slots, so its modules do nothing";
            yield break;
        }
        foreach (var m in variant.Modules)
        {
            var slot = slots.FirstOrDefault(s => s.Name == m.Slot);
            if (slot is null)
                yield return $"{variant.Type} has no slot {m.Slot}";
            else if (m.Module == "empty")
            {
                if (slot.Required)
                    yield return $"the slot {m.Slot} must not be empty";
            }
            else if (categories.Count > 0 && !categories.ContainsKey(m.Module))
                yield return $"there is no module {m.Module}";
            else if (categories.TryGetValue(m.Module, out var category) && !slot.Categories.Contains(category))
                yield return $"{m.Module} does not fit the slot {m.Slot}";
        }
        foreach (var slot in slots.Where(s => s.Required && variant.ModuleIn(s.Name) is null or "empty"))
            yield return $"the slot {slot.Name} must be filled";
    }

    // the first variant, of a country's, with a name used before
    public static bool IsRepeat(Country country, EquipmentVariant variant) =>
        country.Variants.First(v => v.Name == variant.Name && v.Type == variant.Type) != variant;

    public static IReadOnlyList<EquipmentCategory> Categories { get; } = Enum.GetValues<EquipmentCategory>();

    // what else has to change when equipment gets another id
    public static IEnumerable<IEditCommand> RenameCommands(ModProject project, string from, string to)
    {
        var description = $"Rename {from} to {to}";
        foreach (var e in project.Equipment)
            foreach (var key in new[] { "archetype", "parent" })
                if (ItemScript.GetField(e, key) == from)
                    yield return ItemScript.SetField(e, key, to, description);
        foreach (var t in project.Technologies.Where(t => t.Equipment.Contains(from)))
            yield return new ListContentsCommand<string>(description, t.Equipment, t.Equipment.Select(x => x == from ? to : x));
        foreach (var c in project.Countries)
        {
            if (c.Variants.Any(v => v.Type == from))
                yield return new ListContentsCommand<EquipmentVariant>(description, c.Variants,
                    c.Variants.Select(v => v.Type == from ? Retyped(v, to) : v).ToList());
            foreach (var ship in c.Forces.Ships.Where(s => s.Hull == from))
                yield return new PropertyChangeCommand<string>(description, () => ship.Hull, x => ship.Hull = x, to);
            foreach (var wing in c.Forces.AirWings.Where(w => w.Plane == from))
                yield return new PropertyChangeCommand<string>(description, () => wing.Plane, x => wing.Plane = x, to);
        }
    }

    private static EquipmentVariant Retyped(EquipmentVariant v, string type)
    {
        var copy = v.Copy();
        copy.Type = type;
        return copy;
    }
}
