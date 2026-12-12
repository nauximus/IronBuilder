using System.Globalization;
using System.Text.RegularExpressions;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// Finds and changes blocks in the text of a game file, leaving the rest of it as it was written.
public static class TechnologyText
{
    // Key = { ... }: Start is the key's position, Open and Close those of its braces
    public sealed record Block(string Key, int Start, int Open, int Close);

    public static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);

    // the blocks directly between two positions of the text
    public static List<Block> Blocks(string text, int from = 0, int to = -1)
    {
        if (to < 0)
            to = text.Length;
        var blocks = new List<Block>();
        int depth = 0, wordStart = 0, open = 0;
        string word = "", key = "";
        bool equals = false;

        for (int i = from; i < to;)
        {
            char c = text[i];
            if (char.IsWhiteSpace(c) || c == '﻿')
                i++;
            else if (c == '#')
                i = End(text, text.IndexOf('\n', i), to);
            else if (c == '{')
            {
                if (depth++ == 0)
                    (key, open) = (equals ? word : "", i);
                word = "";
                equals = false;
                i++;
            }
            else if (c == '}')
            {
                if (depth > 0 && --depth == 0 && key.Length > 0)
                    blocks.Add(new Block(key, wordStart, open, i));
                word = "";
                equals = false;
                i++;
            }
            else if (c == '=')
            {
                equals = true;
                i++;
            }
            else
            {
                int start = i;
                if (c == '"')
                    i = End(text, text.IndexOf('"', i + 1) is var q && q >= 0 ? q + 1 : -1, to);
                else
                    while (i < to && !char.IsWhiteSpace(text[i]) && "{}=#\"".IndexOf(text[i]) < 0)
                        i++;
                if (depth == 0)
                {
                    word = text[start..i];
                    wordStart = start;
                }
                equals = false;
            }
        }
        return blocks;
    }

    private static int End(string text, int found, int to) => found < 0 || found > to ? to : found;

    public static List<Block> Inside(string text, Block block) => Blocks(text, block.Open + 1, block.Close);

    private static readonly Regex NameLine = new(@"\G[\s\S]*?\bname\s*=\s*""?([^""\s}]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // the first name = in a block of a .gui file
    public static string NameOf(string text, Block block) =>
        NameLine.Match(text, block.Open, block.Close - block.Open) is { Success: true } m ? m.Groups[1].Value : "";

    // ---------------- Technology files ----------------

    private static IEnumerable<Block> Children(string text, string root) =>
        Blocks(text).Where(b => b.Key == root).SelectMany(b => Inside(text, b));

    // The file with these technologies (or the blocks of another root, such as equipments) in place
    // of its own ones; null takes one out.
    public static string Replace(string text, IReadOnlyDictionary<string, PdxBlock?> technologies, string rootKey = "technologies")
    {
        foreach (var block in Children(text, rootKey).OrderByDescending(b => b.Start).ToList())
        {
            if (!technologies.TryGetValue(block.Key, out var now))
                continue;
            var written = "";
            if (now != null)
            {
                var root = new PdxBlock();
                root.Entries.Add(new PdxEntry(block.Key, now));
                written = PdxWriter.Write(root).TrimEnd('\n').Replace("\n", "\n\t");
            }
            text = text[..block.Start] + written + text[(block.Close + 1)..];
        }
        return text;
    }

    // ---------------- The research screen ----------------

    public static List<(string Folder, Block Block)> Folders(string gui) => Blocks(gui)
        .Where(b => b.Key.Equals("guiTypes", StringComparison.OrdinalIgnoreCase)).SelectMany(b => Containers(gui, b))
        .Where(b => NameOf(gui, b) == "countrytechtreeview").SelectMany(b => Containers(gui, b))
        .Select(b => (NameOf(gui, b), b)).ToList();

    private static IEnumerable<Block> Containers(string gui, Block block) =>
        Inside(gui, block).Where(b => b.Key.Equals("containerWindowType", StringComparison.OrdinalIgnoreCase));

    public static List<Block> Grids(string gui, Block folder) =>
        Inside(gui, folder).Where(b => b.Key.Equals("gridboxtype", StringComparison.OrdinalIgnoreCase)).ToList();

    private static readonly Regex GridName = new(@"\bname\s*=\s*""?[^""\s}]+""?", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // Gives technologies a tree of their own in a folder, at the place of the folder's first one.
    public static string AddTrees(string gui, IEnumerable<(string Folder, string Root)> trees, List<string> missing)
    {
        foreach (var group in trees.GroupBy(t => t.Folder))
        {
            var folder = Folders(gui).FirstOrDefault(f => f.Folder == group.Key).Block;
            var grids = folder is null ? new() : Grids(gui, folder);
            if (grids.Count == 0)
            {
                missing.Add(group.Key);
                continue;
            }
            var names = grids.Select(g => NameOf(gui, g)).ToHashSet(StringComparer.Ordinal);
            var like = gui[grids[0].Start..(grids[0].Close + 1)];
            var added = string.Concat(group.Select(t => t.Root + "_tree").Where(names.Add)
                .Select(name => "\n\t\t\t" + GridName.Replace(like, $"name = \"{name}\"", 1)));
            gui = gui.Insert(grids[^1].Close + 1, added);
        }
        return gui;
    }
}
