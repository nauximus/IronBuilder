using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Focuses;

// An entry of a block shown as a row. Index is its position in the block; Negated is NOT = { entry }.
public sealed record ScriptRow(int Index, ScriptRowType Type, IReadOnlyList<string> Values, bool Negated);

// Reads a script block as rows plus the rest, and builds changed copies of it. The block and its
// entries are never modified, so undo can put the old block back; entries that are not rows are
// carried over untouched and in place.
public static class ScriptRows
{
    public static List<ScriptRow> Read(PdxBlock? block, IReadOnlyList<ScriptRowType> types)
    {
        var rows = new List<ScriptRow>();
        for (int i = 0; i < (block?.Entries.Count ?? 0); i++)
            if (ReadEntry(block!.Entries[i], types, i) is { } row)
                rows.Add(row);
        return rows;
    }

    private static ScriptRow? ReadEntry(PdxEntry entry, IReadOnlyList<ScriptRowType> types, int index)
    {
        var negated = false;
        // only triggers can be negated
        if (entry is { Key: "NOT", KeyQuoted: false, Operator: PdxOperator.Equal, Value: PdxBlock { Entries.Count: 1 } not }
            && ReferenceEquals(types, ScriptRowCatalog.Triggers) && ScriptRowType.IsPlain(not))
        {
            entry = not.Entries[0];
            negated = true;
        }

        foreach (var type in types)
            if (type.Read(entry) is { } values)
                return new ScriptRow(index, type, values, negated);
        return null;
    }

    public static PdxEntry Build(ScriptRowType type, IReadOnlyList<string> values, bool negated)
    {
        var entry = type.Build(values);
        if (!negated)
            return entry;
        var not = new PdxBlock();
        not.Entries.Add(entry);
        return new PdxEntry("NOT", not);
    }

    public static PdxBlock Add(PdxBlock? block, PdxEntry entry)
    {
        var copy = Copy(block);
        copy.Entries.Add(entry);
        return copy;
    }

    public static PdxBlock Replace(PdxBlock block, int index, PdxEntry entry)
    {
        var copy = Copy(block);
        entry.LeadingComments.AddRange(block.Entries[index].LeadingComments);
        entry.TrailingComment = block.Entries[index].TrailingComment;
        copy.Entries[index] = entry;
        return copy;
    }

    // null when nothing is left; the entry's comments move to what follows it
    public static PdxBlock? Remove(PdxBlock block, int index)
    {
        var copy = Copy(block);
        var removed = block.Entries[index];
        copy.Entries.RemoveAt(index);

        var comments = removed.LeadingComments.ToList();
        if (removed.TrailingComment != null)
            comments.Add(removed.TrailingComment);
        if (comments.Count > 0)
        {
            if (index < copy.Entries.Count)
            {
                var next = CopyEntry(copy.Entries[index]);
                next.LeadingComments.InsertRange(0, comments);
                copy.Entries[index] = next;
            }
            else
                copy.DanglingComments.InsertRange(0, comments);
        }
        return OrNull(copy);
    }

    // the script that is not shown as rows
    public static string AdvancedText(PdxBlock? block, IReadOnlyList<ScriptRowType> types)
    {
        if (block is null)
            return "";
        var rows = Read(block, types).Select(r => r.Index).ToHashSet();
        var rest = new PdxBlock();
        rest.Entries.AddRange(block.Entries.Where((_, i) => !rows.Contains(i)));
        rest.DanglingComments.AddRange(block.DanglingComments);
        return PdxWriter.Write(rest).TrimEnd('\n');
    }

    // replaces the script that is not shown as rows: new entries take the old ones' places in order
    public static PdxBlock? WithAdvanced(PdxBlock? block, PdxBlock advanced, IReadOnlyList<ScriptRowType> types)
    {
        return WithRest(block, advanced, Read(block, types).Select(r => r.Index).ToHashSet());
    }

    // the same for any set of entries to leave alone
    public static PdxBlock? WithRest(PdxBlock? block, PdxBlock advanced, IReadOnlySet<int> rows)
    {
        var pending = new Queue<PdxEntry>(advanced.Entries);
        var result = new PdxBlock { Tag = block?.Tag };
        var after = -1;   // where entries beyond the old count go

        for (int i = 0; i < (block?.Entries.Count ?? 0); i++)
        {
            if (rows.Contains(i))
                result.Entries.Add(block!.Entries[i]);
            else if (pending.TryDequeue(out var next))
            {
                result.Entries.Add(next);
                after = result.Entries.Count;
            }
        }

        result.Entries.InsertRange(after < 0 ? result.Entries.Count : after, pending);
        result.DanglingComments.AddRange(advanced.DanglingComments);
        return OrNull(result);
    }

    private static PdxBlock? OrNull(PdxBlock block) =>
        block.Entries.Count == 0 && block.DanglingComments.Count == 0 ? null : block;

    internal static PdxBlock Copy(PdxBlock? block)
    {
        var copy = new PdxBlock { Tag = block?.Tag };
        if (block != null)
        {
            copy.Entries.AddRange(block.Entries);
            copy.DanglingComments.AddRange(block.DanglingComments);
        }
        return copy;
    }

    internal static PdxEntry CopyEntry(PdxEntry e, PdxValue? value = null)
    {
        var copy = new PdxEntry(e.Key, value ?? e.Value) { KeyQuoted = e.KeyQuoted, Operator = e.Operator, TrailingComment = e.TrailingComment };
        copy.LeadingComments.AddRange(e.LeadingComments);
        return copy;
    }
}
