using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Map;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// One tree of a folder of the research screen: the box its root technology and all that follow from
// it are drawn in. Format says which way it grows: in UP and UPPER_LEFT x goes right and y down, in
// LEFT y goes right and x down.
public sealed record TechTree(string Folder, string Root, double X, double Y, double SlotWidth, double SlotHeight, bool Sideways)
{
    public (double X, double Y) At(TechPlace place) =>
        Sideways ? (X + place.Y * SlotWidth, Y + place.X * SlotHeight) : (X + place.X * SlotWidth, Y + place.Y * SlotHeight);

    // the place nearest to a point
    public (int X, int Y) PlaceAt(double x, double y)
    {
        int right = (int)Math.Round((x - X) / SlotWidth), down = (int)Math.Round((y - Y) / SlotHeight);
        return Sideways ? (down, right) : (right, down);
    }
}

// The game's technologies and research screen; for a submod, those of the mod it changes. Read once
// per set of folders.
public sealed class GameTechnologies
{
    public const string Folder = "common/technologies";
    public const string ScreenPath = "interface/countrytechtreeview.gui";

    private static readonly ConcurrentDictionary<string, GameTechnologies> Cache = new(StringComparer.Ordinal);

    private readonly IReadOnlyList<string> _folders;
    private readonly Dictionary<string, Technology> _all = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _files = new(StringComparer.Ordinal);
    private readonly Lazy<IReadOnlyList<TechTree>> _trees;
    private readonly Lazy<IReadOnlyList<(string Id, string Name)>> _tabs;

    private GameTechnologies(IReadOnlyList<string> folders)
    {
        _folders = folders;
        _trees = new(ReadTrees);
        _tabs = new(ReadTabs);
        var paths = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var dir in folders.Select(f => Path.Combine(f, Folder)).Where(Directory.Exists))
            paths.UnionWith(Directory.EnumerateFiles(dir, "*.txt").Select(f => Folder + "/" + Path.GetFileName(f)));
        Files = paths.ToList();

        foreach (var path in Files)
        {
            if (ReadText(path) is not { } text || ReadFile(text) is not { } technologies)
                continue;
            foreach (var tech in technologies)
            {
                tech.IsGame = true;
                _all[tech.Id] = tech;
                _files[tech.Id] = path;
            }
        }
    }

    public static GameTechnologies For(ModProject project) =>
        For((project.isSubmod ? MapData.SourceFolders(project) : new[] { project.GameInstallFolder ?? "" }).ToArray());

    public static GameTechnologies For(params string[] folders)
    {
        var there = folders.Where(f => f.Length > 0 && Directory.Exists(f)).ToList();
        return Cache.GetOrAdd(string.Join("|", there), _ => new GameTechnologies(there));
    }

    public static void ClearCache() => Cache.Clear();

    public bool IsKnown => _all.Count > 0;
    public IReadOnlyDictionary<string, Technology> All => _all;

    // the game's technology files, and the one a technology is in
    public IReadOnlyList<string> Files { get; }
    public string? FileOf(string id) => _files.GetValueOrDefault(id);

    public IReadOnlyList<TechTree> Trees => _trees.Value;

    // the folders of the research screen that hold technologies
    public IReadOnlyList<(string Id, string Name)> Tabs => _tabs.Value;

    public string TabName(string id) => Tabs.FirstOrDefault(t => t.Id == id).Name is { Length: > 0 } name ? name : id;

    // the name the research screen shows: a technology that unlocks equipment has the equipment's
    public string NameOf(Technology tech)
    {
        if (_folders.Count == 0)
            return tech.Id;
        var names = GameLocalisation.English(_folders[0]);
        foreach (var id in tech.Equipment.Append("").Prepend(tech.Id))
            if (names.TryGetValue(id, out var name) && name.Length > 0 && !name.StartsWith('$'))
                return name;
        return tech.Id;
    }

    private string? ReadText(string relative)
    {
        foreach (var folder in _folders.Reverse())
            if (TryRead(Path.Combine(folder, relative)) is { } text)
                return text;
        return null;
    }

    internal static string? TryRead(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path).Replace("\r\n", "\n") : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // ---------------- Reading ----------------

    // the technologies in a file, or null when it can't be read
    internal static List<Technology>? ReadFile(string text)
    {
        if (!PdxParser.TryParse(text, out var root, out _))
            return null;
        var found = new List<Technology>();
        foreach (var block in root.FindAll("technologies").Select(e => e.Value).OfType<PdxBlock>())
        {
            // @names for numbers, mostly places on the grid; they only hold in their own file
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var e in root.Entries.Concat(block.Entries))
                if (e is { Key: { } k, Value: PdxScalar s } && k.StartsWith('@'))
                    values[k] = s.Text;
            foreach (var e in block.Entries)
                if (e is { Key: { Length: > 0 } id, Value: PdxBlock body })
                    found.Add(Technology.Read(id, Resolve(body, values)));
        }
        return found;
    }

    private static PdxBlock Resolve(PdxBlock block, Dictionary<string, string> values)
    {
        foreach (var e in block.Entries)
        {
            if (e.Value is PdxBlock child)
                Resolve(child, values);
            else if (e.Value is PdxScalar s && s.Text.StartsWith('@') && values.TryGetValue(s.Text, out var value))
                s.Text = value;
        }
        return block;
    }

    private IReadOnlyList<(string, string)> ReadTabs()
    {
        var tabs = new List<(string, string)>();
        var names = _folders.Count == 0 ? new Dictionary<string, string>() : GameLocalisation.English(_folders[0]);
        var shown = Trees.Select(t => t.Folder).Concat(_all.Values.SelectMany(t => t.Places).Select(p => p.Folder)).ToHashSet(StringComparer.Ordinal);
        foreach (var dir in _folders.Select(f => Path.Combine(f, "common/technology_tags")).Where(Directory.Exists))
            foreach (var file in Directory.EnumerateFiles(dir, "*.txt").OrderBy(f => f, StringComparer.Ordinal))
                if (TryRead(file) is { } text && PdxParser.TryParse(text, out var root, out _))
                    foreach (var e in root.FindAll("technology_folders").Select(e => e.Value).OfType<PdxBlock>().SelectMany(b => b.Entries))
                        if (e is { Key: { } id, Value: PdxBlock b } && b.GetString("doctrine") != "yes" && shown.Contains(id) && tabs.All(t => t.Item1 != id))
                            tabs.Add((id, NameOfTab(id, names)));
        return tabs;
    }

    // some are drawn instead of others by those who have a DLC
    private static string NameOfTab(string id, IReadOnlyDictionary<string, string> names)
    {
        var name = names.GetValueOrDefault(id, id);
        if (name.Length > 2 && name.StartsWith('$') && name.EndsWith('$'))
            name = names.GetValueOrDefault(name[1..^1], id);
        return id.StartsWith("nsb_", StringComparison.Ordinal) ? name + " - No Step Back"
            : id.StartsWith("mtg", StringComparison.Ordinal) ? name + " - " + GameForces.NavalDlc
            : id.StartsWith("bba_", StringComparison.Ordinal) ? name + " - " + GameForces.AirDlc : name;
    }

    private static readonly Regex Position = new(@"\bposition\s*=\s*\{\s*x\s*=\s*(-?[\d.]+)(%*)\s*y\s*=\s*(-?[\d.]+)(%*)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex Size = new(@"(?<!slot)\bsize\s*=\s*\{\s*width\s*=\s*([\d.]+)(%*)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex Slot = new(@"\bslotsize\s*=\s*\{\s*width\s*=\s*([\d.]+)\s*height\s*=\s*([\d.]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex Format = new(@"\bformat\s*=\s*""?(\w+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private IReadOnlyList<TechTree> ReadTrees()
    {
        var trees = new List<TechTree>();
        if (ReadText(ScreenPath) is not { } gui)
            return trees;
        foreach (var (folder, block) in TechnologyText.Folders(gui))
            foreach (var grid in TechnologyText.Grids(gui, block))
            {
                var name = TechnologyText.NameOf(gui, grid);
                if (!name.EndsWith("_tree", StringComparison.Ordinal))
                    continue;
                var text = Regex.Replace(gui[grid.Open..grid.Close], "#[^\n]*", "");
                double N(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : 0;
                double Part(string n, string percent) => percent.Length > 0 ? N(n) * 14 : N(n);   // of a window about 1400 wide
                var at = Position.Match(text);
                var slot = Slot.Match(text);
                var format = Format.Match(text).Groups[1].Value.ToUpperInvariant();
                var size = Size.Match(text);
                // UP grows from the middle of its box
                var x = Part(at.Groups[1].Value, at.Groups[2].Value)
                    + (format == "UP" && size.Success ? Part(size.Groups[1].Value, size.Groups[2].Value) / 2 : 0);
                trees.Add(new TechTree(folder, name[..^5], x, Part(at.Groups[3].Value, at.Groups[4].Value),
                    slot.Success ? Math.Max(10, N(slot.Groups[1].Value)) : 70, slot.Success ? Math.Max(10, N(slot.Groups[2].Value)) : 70, format == "LEFT"));
            }
        return trees;
    }
}

// A technology in its place on the research screen. Tree is null for one the game has no tree for.
public sealed record TechNode(Technology Tech, TechPlace Place, TechTree? Tree, double X, double Y, bool IsProject);

// Where everything in a folder of the research screen is drawn.
public sealed class TechLayout
{
    public required string Folder { get; init; }
    public required IReadOnlyList<TechNode> Nodes { get; init; }

    // the project's technologies that start a tree of their own here, which export adds to the research screen
    public required IReadOnlyList<Technology> NewRoots { get; init; }

    public TechNode? Find(string id) => Nodes.FirstOrDefault(n => n.Tech.Id == id);

    public static TechLayout For(ModProject project, string folder)
    {
        var game = GameTechnologies.For(project);
        var here = ProjectTechnologies.Effective(project).Where(t => t.Places.Any(p => p.Folder == folder))
            .DistinctBy(t => t.Id).ToDictionary(t => t.Id, StringComparer.Ordinal);
        var trees = game.Trees.Where(t => t.Folder == folder).ToList();

        // each technology belongs to the tree of the root a path in this folder comes from
        var tree = new Dictionary<string, TechTree>(StringComparer.Ordinal);
        void Fill(IEnumerable<(string Id, TechTree Tree)> roots)
        {
            var queue = new Queue<(string Id, TechTree Tree)>(roots);
            while (queue.TryDequeue(out var next))
            {
                if (!here.TryGetValue(next.Id, out var tech) || !tree.TryAdd(next.Id, next.Tree))
                    continue;
                foreach (var path in tech.Paths)
                    queue.Enqueue((path.Id, next.Tree));
            }
        }
        Fill(trees.Select(t => (t.Root, t)));

        // what nothing leads to starts a tree; then what is left over: a loop's technologies
        var roots = new List<Technology>();
        var own = project.Technologies.Where(t => !t.IsGame && here.GetValueOrDefault(t.Id) == t).ToList();
        if (trees.Count > 0)
        {
            var led = here.Values.SelectMany(t => t.Paths).Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var t in own.Where(t => !led.Contains(t.Id)).Concat(own))
            {
                if (tree.ContainsKey(t.Id))
                    continue;
                roots.Add(t);
                Fill(new[] { (t.Id, trees[0] with { Root = t.Id }) });
            }
        }

        var project_ = project.Technologies.ToHashSet();
        var nodes = new List<TechNode>();
        foreach (var t in here.Values)
        {
            var at = tree.GetValueOrDefault(t.Id);
            // the game hides its own technologies that are in no tree
            if (at is null && !project_.Contains(t) && trees.Count > 0)
                continue;
            var place = t.Places.First(p => p.Folder == folder);
            var (x, y) = (at ?? new TechTree(folder, t.Id, 0, 0, 70, 70, false)).At(place);
            nodes.Add(new TechNode(t, place, at, x, y, project_.Contains(t)));
        }
        return new TechLayout { Folder = folder, Nodes = nodes, NewRoots = roots };
    }
}
