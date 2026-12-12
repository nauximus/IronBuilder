using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using HOI4Builder.Core.Map;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

public enum UnitKind { Battalion, Support, RegimentalSupport, Ship, Plane, Other }

public sealed record UnitType(string Id, string Name, UnitKind Kind, string Abbreviation, string Group, double Width, int Manpower,
    IReadOnlyDictionary<string, int> Needs, bool NeedsTechnology, bool IsHq, int WingSize);

public sealed record NameGroup(string Id, string Name, IReadOnlyList<string> Countries);

// A working set of modules for a hull or airframe.
public sealed record EquipmentDesign(string Name, IReadOnlyList<KeyValuePair<string, string>> Modules);

// One equipment block of the game's files. File is null for the copies the game makes of an
// airframe's tiers for its other roles (duplicate_archetypes), which no file holds.
public sealed record GameEquipmentBlock(string Id, PdxBlock Body, string? Archetype, string? Parent, bool IsArchetype, string? File);

// What the game's files (and an imported mod's) say about units: types, hulls, airframes, designs,
// name groups and the technologies they need. Read once per set of folders, each part when needed.
public sealed class GameForces
{
    public const string NavalDlc = "Man the Guns";
    public const string AirDlc = "By Blood Alone";

    private static readonly ConcurrentDictionary<string, GameForces> Cache = new(StringComparer.Ordinal);

    private readonly IReadOnlyList<string> _folders;
    private readonly Lazy<IReadOnlyDictionary<string, UnitType>> _units;
    private readonly Lazy<EquipmentFiles> _equipment;
    private readonly Lazy<IReadOnlyDictionary<string, IReadOnlyList<string>>> _technologies;
    private readonly Lazy<IReadOnlyList<NameGroup>> _nameGroups;
    private readonly Lazy<IReadOnlyDictionary<string, List<EquipmentDesign>>> _gameDesigns;
    private readonly Lazy<IReadOnlyDictionary<string, string>> _moduleCategories;
    private readonly Lazy<IReadOnlyDictionary<string, string>> _oldPlanes;

    private GameForces(IReadOnlyList<string> folders)
    {
        _folders = folders;
        _units = new(ReadUnits);
        _equipment = new(ReadEquipment);
        _technologies = new(ReadTechnologies);
        _nameGroups = new(ReadNameGroups);
        _gameDesigns = new(ReadGameDesigns);
        _moduleCategories = new(ReadModuleCategories);
        _oldPlanes = new(ReadOldPlanes);
    }

    public static GameForces For(ModProject project)
    {
        var folders = MapData.SourceFolders(project).Where(Directory.Exists).ToList();
        return Cache.GetOrAdd(string.Join("|", folders), _ => new GameForces(folders));
    }

    // What the game has before this mod: the install, and the mod a submod builds on. An imported
    // mod's own equipment is the project's, not the game's.
    public static GameForces Base(ModProject project) =>
        Of((project.isSubmod ? MapData.SourceFolders(project) : new[] { project.GameInstallFolder ?? "" }).ToArray());

    public static GameForces Of(params string[] folders)
    {
        var there = folders.Where(f => f.Length > 0 && Directory.Exists(f)).ToList();
        return Cache.GetOrAdd(string.Join("|", there), _ => new GameForces(there));
    }

    public static void ClearCache()
    {
        Cache.Clear();
        GameTechnologies.ClearCache();
    }

    // common/units by id; empty without an install
    public IReadOnlyDictionary<string, UnitType> Units => _units.Value;

    public UnitType? Unit(string id) => Units.GetValueOrDefault(id);

    public IReadOnlyList<NameGroup> NameGroups => _nameGroups.Value;

    public string NameOf(string id) =>
        _folders.Select(f => GameLocalisation.English(f).GetValueOrDefault(id)).LastOrDefault(n => !string.IsNullOrEmpty(n))?.Trim() ?? "";

    // ---------------- Ships ----------------

    private IReadOnlyList<string>? _hulls;

    // the hulls and other ships a ship can be given (names with Man the Guns)
    public IReadOnlyList<string> Hulls => _hulls ??= _equipment.Value.Blocks
        .Where(e => !e.Value.IsArchetype && (e.Key.StartsWith("ship_hull_", StringComparison.Ordinal) || IsPlainShip(e.Key)))
        .Select(e => e.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();

    private bool IsPlainShip(string id) => _equipment.Value.Blocks[id].Archetype is "support_ship" or "repair_ship";

    private static readonly Dictionary<string, string> HullOfType = new(StringComparer.Ordinal)
    {
        ["destroyer"] = "ship_hull_light", ["light_cruiser"] = "ship_hull_cruiser", ["heavy_cruiser"] = "ship_hull_cruiser",
        ["battle_cruiser"] = "ship_hull_heavy", ["battleship"] = "ship_hull_heavy",
        ["carrier"] = "ship_hull_carrier", ["submarine"] = "ship_hull_submarine",
    };

    public IReadOnlyList<string> HullsFor(string shipType) =>
        HullOfType.TryGetValue(shipType, out var archetype)
            ? Hulls.Where(h => ArchetypeOf(h) == archetype).OrderBy(h => h == archetype + "_1" ? 0 : 1).ThenBy(h => h, StringComparer.Ordinal).ToList()
            : Hulls;

    public string? ArchetypeOf(string equipment) => _equipment.Value.Blocks.GetValueOrDefault(equipment)?.Archetype;

    public bool IsEquipment(string id) => _equipment.Value.Blocks.ContainsKey(id);

    public IEnumerable<string> EquipmentIds => _equipment.Value.Blocks.Keys;

    // ---------------- Equipment, for the Equipment page ----------------

    public GameEquipmentBlock? Equipment(string id) =>
        _equipment.Value.Blocks.TryGetValue(id, out var b)
            ? new GameEquipmentBlock(id, b.Body, b.Archetype, b.Parent, b.IsArchetype, b.File) : null;

    // module -> its category (tank_engine_type...)
    public IReadOnlyDictionary<string, string> ModuleCategories => _moduleCategories.Value;

    private IReadOnlyDictionary<string, int>? _upgrades;

    // common/units/equipment/upgrades: id -> highest level
    public IReadOnlyDictionary<string, int> Upgrades => _upgrades ??= ReadUpgrades();

    // the files of common/units/equipment, by relative path
    public IEnumerable<string> EquipmentFilePaths => Files("common/units/equipment")
        .Select(f => "common/units/equipment/" + Path.GetFileName(f)).ToList();

    public IReadOnlyCollection<string> ModuleIds => _moduleIds ??= _moduleCategories.Value.Keys.ToHashSet(StringComparer.Ordinal);
    private HashSet<string>? _moduleIds;

    public bool HasEquipment => _equipment.Value.Blocks.Count > 0;

    public bool IsHull(string id) => Hulls.Contains(id);

    // The equipment a ship of this type and hull is without Man the Guns: destroyer_1 for ship_hull_light_1.
    public string? OldShip(string type, string hull)
    {
        var blocks = _equipment.Value.Blocks;
        if (!hull.StartsWith("ship_hull_", StringComparison.Ordinal))
            return blocks.ContainsKey(hull) ? hull : null;
        if (hull.Contains("super_heavy") && blocks.ContainsKey("SH_battleship_1"))
            return "SH_battleship_1";

        // ship_hull_nuclear_submarine is nuclear_submarine without the DLC
        var plain = hull["ship_hull_".Length..];
        if (blocks.ContainsKey(plain) && !blocks[plain].IsArchetype)
            return plain;
        var tier = Regex.Match(hull, @"_(\d)$") is { Success: true } m ? int.Parse(m.Groups[1].Value) : 1;
        for (; tier >= 1; tier--)
            if (blocks.ContainsKey($"{type}_{tier}"))
                return $"{type}_{tier}";
        return Enumerable.Range(1, 4).Select(n => $"{type}_{n}").FirstOrDefault(blocks.ContainsKey);
    }

    // the hull of a ship named as without the DLC (destroyer_1), or null
    public string? HullOfOldShip(string old) =>
        Regex.Match(old, @"^(\w+?)_(\d)$") is { Success: true } m && HullOfType.TryGetValue(m.Groups[1].Value, out var hull)
            && Hulls.Contains($"{hull}_{m.Groups[2].Value}") ? $"{hull}_{m.Groups[2].Value}" : null;

    // ---------------- Planes ----------------

    private IReadOnlyList<string>? _planes;

    // airframes (names with By Blood Alone) and the planes without one, like transport planes
    public IReadOnlyList<string> Planes => _planes ??= _equipment.Value.Blocks
        .Where(e => !e.Value.IsArchetype && e.Value.Archetype is { } a && PlaneUnits.ContainsKey(a))
        .Select(e => e.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();

    private IReadOnlyDictionary<string, UnitType>? _planeUnits;

    // archetype -> the kind of plane that flies it
    private IReadOnlyDictionary<string, UnitType> PlaneUnits => _planeUnits ??= Units.Values.Where(u => u.Kind == UnitKind.Plane)
        .SelectMany(u => u.Needs.Keys.Select(n => (n, u))).GroupBy(x => x.n).ToDictionary(g => g.Key, g => g.First().u, StringComparer.Ordinal);

    public UnitType? UnitOfPlane(string plane) => ArchetypeOf(plane) is { } a ? PlaneUnits.GetValueOrDefault(a) : null;

    public bool IsCarrierPlane(string plane) => plane.StartsWith("cv_", StringComparison.Ordinal);

    // What the plane is without By Blood Alone: fighter_equipment_0 for small_plane_airframe_0.
    public string? OldPlane(string plane)
    {
        if (!plane.Contains("_airframe"))
            return plane;
        if (_oldPlanes.Value.TryGetValue(plane, out var old))
            return old;
        // not every airframe has one (CAS starts at CAS_equipment_1)
        return ArchetypeOf(plane) is not { } archetype ? null : _oldPlanes.Value
            .Where(p => ArchetypeOf(p.Key) == archetype).OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Value).FirstOrDefault();
    }

    public string? PlaneOfOld(string old) =>
        _oldPlanes.Value.Where(p => p.Value == old).OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key).FirstOrDefault();

    // the planes to offer: those with By Blood Alone, which export turns into the others
    public IEnumerable<string> PlaneChoices => Planes.Any(p => p.Contains("_airframe"))
        ? Planes.Where(p => p.Contains("_airframe") || p.StartsWith("transport_plane", StringComparison.Ordinal)) : Planes;

    // fighter_equipment_0 and destroyer_1, from a mod made without the DLC, as they are with it
    public string WithDlc(string equipment) => PlaneOfOld(equipment) ?? HullOfOldShip(equipment) ?? equipment;

    // ---------------- Technologies ----------------

    // the technologies that unlock a unit type or equipment; empty when none does
    public IReadOnlyList<string> TechnologiesFor(string id) => _technologies.Value.GetValueOrDefault(id) ?? Array.Empty<string>();

    // ---------------- Designs ----------------

    private readonly ConcurrentDictionary<(string, string), EquipmentDesign?> _designs = new();

    // the working default export gives a ship that names no design
    public EquipmentDesign? ShipDesign(string type, string hull) => _designs.GetOrAdd((type, hull), _ => MakeShipDesign(type, hull));

    private EquipmentDesign? MakeShipDesign(string type, string hull) =>
        OldShip(type, hull) is { } old && _equipment.Value.Blocks.TryGetValue(old, out var block) && hull.StartsWith("ship_hull_", StringComparison.Ordinal)
            ? Fit(hull, NameOf(hull) + (type is "heavy_cruiser" or "battle_cruiser" ? " " + NameOf(type) : ""), block.DefaultModules)
              ?? GameDesign(hull)
            : GameDesign(hull);

    public EquipmentDesign? PlaneDesign(string plane) => plane.Contains("_airframe") ? _designs.GetOrAdd(("", plane), _ => GameDesign(plane)) : null;

    // one of the game's own designs for it, or for another airframe of its kind that fits
    private EquipmentDesign? GameDesign(string id)
    {
        var archetype = ArchetypeOf(id);
        return _gameDesigns.Value.Where(d => d.Key == id || archetype != null && ArchetypeOf(d.Key) == archetype)
            .OrderBy(d => d.Key == id ? 0 : 1).ThenBy(d => d.Key, StringComparer.Ordinal)
            .SelectMany(d => d.Value)
            .Select(d => Fit(id, NameOf(id), d.Modules)).FirstOrDefault(d => d != null);
    }

    // keeps the modules that go in the hull's slots; null when a slot that must be filled is not
    private EquipmentDesign? Fit(string id, string name, IReadOnlyList<KeyValuePair<string, string>> modules)
    {
        var slots = _equipment.Value.SlotsOf(id);
        if (slots.Count == 0)
            return null;
        var kept = modules.Where(m => slots.TryGetValue(m.Key, out var slot)
            && (m.Value == "empty" ? !slot.Required
                : _moduleCategories.Value.TryGetValue(m.Value, out var category) && slot.Categories.Contains(category))).ToList();
        if (slots.Any(s => s.Value.Required && kept.All(k => k.Key != s.Key)))
            return null;
        return new EquipmentDesign(name.Trim().Length > 0 ? name.Trim() : id, kept);
    }

    // ---------------- Reading ----------------

    private IEnumerable<string> Files(string relative) => _folders.Select(f => Path.Combine(f, relative)).Where(Directory.Exists)
        .SelectMany(d => Directory.EnumerateFiles(d, "*.txt").OrderBy(f => f, StringComparer.Ordinal))
        .GroupBy(Path.GetFileName).Select(g => g.Last());     // a mod's file replaces the game's of the same name

    private static PdxBlock? TryRead(string file)
    {
        try
        {
            return PdxParser.ParseFile(file);
        }
        catch (Exception ex) when (ex is PdxParseException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private IEnumerable<PdxBlock> Blocks(string relative, string key) =>
        Files(relative).Select(TryRead).OfType<PdxBlock>().SelectMany(r => r.FindAll(key)).Select(e => e.Value).OfType<PdxBlock>();

    private static IEnumerable<(string Key, PdxBlock Block)> Children(PdxBlock block) =>
        block.Entries.Where(e => e is { Key: not null, Value: PdxBlock }).Select(e => (e.Key!, (PdxBlock)e.Value));

    private static double Number(PdxBlock block, string key) =>
        block.Find(key)?.Value is PdxScalar s && s.TryGetDouble(out var v) ? v : 0;

    private IReadOnlyDictionary<string, UnitType> ReadUnits()
    {
        var units = new Dictionary<string, UnitType>(StringComparer.Ordinal);
        foreach (var (id, b) in Blocks("common/units", "sub_units").SelectMany(Children))
        {
            var group = b.GetString("group") ?? "";
            var categories = b.GetBlock("categories")?.BareScalars().ToHashSet() ?? new();
            var wing = Math.Max(Number(b, "land_air_wing_size"), Number(b, "carrier_air_wing_size"));
            var kind = id == "fake_intel_unit" ? UnitKind.Other     // what players see of divisions they have no intel on
                : wing > 0 ? UnitKind.Plane
                : b.GetString("map_icon_category") is "ship" or "uboat" or "transport" ? UnitKind.Ship
                : categories.Contains("category_regimental_support_battalions") ? UnitKind.RegimentalSupport
                : group == "support" ? UnitKind.Support
                : group.Length > 0 && categories.Contains("category_army") ? UnitKind.Battalion
                : UnitKind.Other;
            var needs = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var e in (b.GetBlock("need") ?? b.GetBlock("need_equipment"))?.Entries ?? new())
                if (e is { Key: { } k, Value: PdxScalar s } && s.TryGetDouble(out var n))
                    needs[k] = (int)n;
            units[id] = new UnitType(id, NameOf(id), kind, b.GetString("abbreviation") ?? "", group, Number(b, "combat_width"),
                (int)Number(b, "manpower"), needs, b.Find("active")?.Value is PdxScalar { IsNo: true },
                b.Find("allow_in_non_army_hq")?.Value is PdxScalar { IsNo: true }, (int)Number(b, "land_air_wing_size"));
        }
        return units;
    }

    private IReadOnlyDictionary<string, IReadOnlyList<string>> ReadTechnologies()
    {
        var found = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var (tech, block) in Blocks("common/technologies", "technologies").SelectMany(Children))
            foreach (var key in new[] { "enable_equipments", "enable_subunits", "enable_equipment_modules" })
                foreach (var id in block.FindAll(key).Select(e => e.Value).OfType<PdxBlock>().SelectMany(b => b.BareScalars()))
                {
                    if (!found.TryGetValue(id, out var techs))
                        found[id] = techs = new();
                    if (!techs.Contains(tech))
                        techs.Add(tech);
                }
        return found.ToDictionary(f => f.Key, f => (IReadOnlyList<string>)f.Value, StringComparer.Ordinal);
    }

    private IReadOnlyList<NameGroup> ReadNameGroups() =>
        Files("common/units/names_divisions").Select(TryRead).OfType<PdxBlock>().SelectMany(Children)
            .Select(g => new NameGroup(g.Key, g.Block.GetString("name") ?? "",
                g.Block.GetBlock("for_countries")?.BareScalars().ToList() ?? new List<string>()))
            .DistinctBy(g => g.Id).ToList();

    private IReadOnlyDictionary<string, string> ReadModuleCategories()
    {
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (id, b) in Blocks("common/units/equipment/modules", "equipment_modules").SelectMany(Children))
            if (id != "limit")
                found[id] = b.GetString("category") ?? "";
        return found;
    }

    private sealed record Slot(bool Required, IReadOnlyList<string> Categories);

    private sealed class EquipmentBlock
    {
        public required PdxBlock Body { get; init; }
        public required string? Archetype { get; init; }
        public required string? Parent { get; init; }
        public required bool IsArchetype { get; init; }
        public string? File { get; init; }
        public IReadOnlyList<KeyValuePair<string, string>> DefaultModules => ReadModules(Body.GetBlock("default_modules"));
    }

    internal static List<KeyValuePair<string, string>> ReadModules(PdxBlock? block) =>
        (block?.Entries ?? new()).Where(e => e is { Key: not null, Value: PdxScalar })
            .Select(e => new KeyValuePair<string, string>(e.Key!, ((PdxScalar)e.Value).Text)).ToList();

    private sealed class EquipmentFiles
    {
        public Dictionary<string, EquipmentBlock> Blocks { get; } = new(StringComparer.Ordinal);

        public IReadOnlyDictionary<string, Slot> SlotsOf(string id, int depth = 0)
        {
            if (depth > 20 || !Blocks.TryGetValue(id, out var block))
                return new Dictionary<string, Slot>();
            Dictionary<string, Slot>? up = null;
            IReadOnlyDictionary<string, Slot> Up() => up ??= new Dictionary<string, Slot>(
                SlotsOf(block.Parent ?? (block.IsArchetype ? "" : block.Archetype ?? ""), depth + 1));

            if (block.Body.GetBlock("module_slots") is not { } own)
                return Up();
            var slots = new Dictionary<string, Slot>(StringComparer.Ordinal);
            foreach (var entry in own.Entries.Where(e => e.Key != null))
            {
                if (entry.Value is PdxBlock b)
                    slots[entry.Key!] = new Slot(b.Find("required")?.Value is PdxScalar { IsYes: true },
                        b.GetBlock("allowed_module_categories")?.BareScalars().ToList() ?? new List<string>());
                else if (entry.Value is PdxScalar s
                         && (s.Text == "inherit" ? Up().GetValueOrDefault(entry.Key!) : slots.GetValueOrDefault(s.Text)) is { } copy)
                    slots[entry.Key!] = copy;
            }
            return slots;
        }
    }

    private EquipmentFiles ReadEquipment()
    {
        var result = new EquipmentFiles();
        foreach (var file in Files("common/units/equipment"))
        {
            if (TryRead(file) is not { } root)
                continue;
            var relative = "common/units/equipment/" + Path.GetFileName(file);
            foreach (var (id, b) in root.FindAll("equipments").Select(e => e.Value).OfType<PdxBlock>().SelectMany(Children))
            {
                var isArchetype = b.Find("is_archetype")?.Value is PdxScalar { IsYes: true };
                result.Blocks[id] = new EquipmentBlock
                {
                    Body = b, Archetype = isArchetype ? id : b.GetString("archetype"), Parent = b.GetString("parent"), IsArchetype = isArchetype, File = relative,
                };
            }
        }

        // the roles of an airframe (CAS, naval bomber...) are copies the game makes of all its tiers
        foreach (var (id, b) in Blocks("common/units/equipment", "duplicate_archetypes").SelectMany(Children))
        {
            if (b.GetString("archetype") is not { } source || !result.Blocks.ContainsKey(source))
                continue;
            foreach (var (key, block) in result.Blocks.Where(x => x.Value.Archetype == source).ToList())
            {
                if (!key.StartsWith(source, StringComparison.Ordinal))
                    continue;
                var copy = id + key[source.Length..];
                result.Blocks.TryAdd(copy, new EquipmentBlock
                {
                    Body = block.Body, Archetype = id, IsArchetype = block.IsArchetype,
                    Parent = block.Parent ?? (block.IsArchetype ? null : source),
                });
            }
        }
        return result;
    }

    private IReadOnlyDictionary<string, int> ReadUpgrades()
    {
        var found = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (id, b) in Blocks("common/units/equipment/upgrades", "upgrades").SelectMany(Children))
            found[id] = (int)Number(b, "max_level");
        return found;
    }

    private IReadOnlyDictionary<string, string> ReadOldPlanes()
    {
        var old = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (id, b) in Blocks("common/units/equipment", "equipments").SelectMany(Children))
            if (b.GetString("derived_variant_name") is { } name)
                old[id] = name;
        foreach (var (_, b) in Blocks("common/units/equipment", "duplicate_archetypes").SelectMany(Children))
            foreach (var (id, name) in ReadModules(b.GetBlock("variant_name")))
                old[id] = name;
        return old;
    }

    // the designs the game's countries start with, by hull or airframe
    private IReadOnlyDictionary<string, List<EquipmentDesign>> ReadGameDesigns()
    {
        var found = new Dictionary<string, List<EquipmentDesign>>(StringComparer.Ordinal);
        foreach (var file in Files("history/countries"))
        {
            string text;
            try
            {
                text = File.ReadAllText(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            for (int at = 0; (at = text.IndexOf("create_equipment_variant", at, StringComparison.Ordinal)) >= 0; at++)
            {
                if (BlockAt(text, at) is not { } source || !PdxParser.TryParse(source, out var root, out _)
                    || root.GetBlock("create_equipment_variant") is not { } b || b.GetString("type") is not { } type
                    || ReadModules(b.GetBlock("modules")) is not { Count: > 0 } modules)
                    continue;
                if (!found.TryGetValue(type, out var list))
                    found[type] = list = new();
                list.Add(new EquipmentDesign(b.GetString("name") ?? "", modules));
            }
        }
        return found;
    }

    private static string? BlockAt(string text, int start)
    {
        int depth = 0;
        for (int i = text.IndexOf('{', start); i >= 0 && i < text.Length; i++)
        {
            if (text[i] == '#' && (i = text.IndexOf('\n', i)) < 0)
                return null;
            if (text[i] == '{')
                depth++;
            else if (text[i] == '}' && --depth == 0)
                return text[start..(i + 1)];
        }
        return null;
    }
}
