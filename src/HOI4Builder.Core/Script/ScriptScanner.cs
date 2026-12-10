namespace HOI4Builder.Core.Script;

// Value is null when a block opens. Depth is the number of blocks around the line.
public readonly record struct ScannedLine(int Depth, string Key, string? Value);

// Walks script text for its "key = value" and "key = {" lines down to a depth. It builds no tree
// and shrugs off mistakes, which makes it fit for listing ids from the game's largest files.
public static class ScriptScanner
{
    public static IEnumerable<ScannedLine> Scan(string text, int maxDepth = 2)
    {
        int depth = 0;
        string? word = null;
        bool equals = false;

        for (int i = 0; i < text.Length;)
        {
            char c = text[i];
            if (char.IsWhiteSpace(c) || c == '﻿')
                i++;
            else if (c == '#')
            {
                while (i < text.Length && text[i] != '\n')
                    i++;
            }
            else if (c == '{')
            {
                if (equals && word != null && depth <= maxDepth)
                    yield return new ScannedLine(depth, word, null);
                depth++;
                word = null;
                equals = false;
                i++;
            }
            else if (c == '}')
            {
                depth = Math.Max(0, depth - 1);
                word = null;
                equals = false;
                i++;
            }
            else if (c is '=' or '<' or '>')
            {
                equals = c == '=';
                if (!equals)
                    word = null;
                i++;
            }
            else
            {
                string token;
                if (c == '"')
                {
                    var end = text.IndexOf('"', i + 1);
                    if (end < 0)
                        end = text.Length;
                    token = text[(i + 1)..end];
                    i = Math.Min(end + 1, text.Length);
                }
                else
                {
                    int start = i;
                    while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] is not ('{' or '}' or '=' or '<' or '>' or '#' or '"'))
                        i++;
                    token = text[start..i];
                }

                if (equals && word != null)
                {
                    if (depth <= maxDepth)
                        yield return new ScannedLine(depth, word, token);
                    word = null;
                    equals = false;
                }
                else
                    word = token;
            }
        }
    }
}
