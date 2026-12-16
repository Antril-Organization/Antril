using System.Text;

namespace Antril.Syntax
{
    /// <summary>
    /// Antril's one style, with no options (what <c>larva fmt</c> and the editor's "format document" write): every line
    /// indented with tabs, one per open <c>{</c>, <c>(</c> and <c>[</c>; an access word on its own line (<c>public:</c>)
    /// one level inside its type's braces, and the members after it one more; no spaces at the end of a line; at most one
    /// blank line in a row, none at the start or end of the file; the file ends with one line end, of the kind it uses.
    /// Only the space at the start and end of lines, and blank lines, change: what is inside a line, and the lines of a
    /// block comment, are left as written.
    /// </summary>
    public static class Formatter
    {
        private static readonly string[] AccessWords = ["public", "private", "internal", "protected", "file", "friendly", "inherited"];

        public static string Format(string text)
        {
            string newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            var lines = text.Replace("\r\n", "\n").Split('\n');
            var output = new List<string>(lines.Length);
            // One entry per open bracket: its character, and for a brace whether an access word was seen inside it.
            var open = new List<(char Bracket, bool Labelled)>();
            var state = State.Code;
            int interpolation = 0;
            foreach (string raw in lines)
            {
                // A line that starts inside a comment or a string is the comment's or the string's: kept as it is.
                if (state != State.Code)
                {
                    output.Add(raw.TrimEnd());
                    Scan(raw, ref state, ref interpolation, open);
                    continue;
                }
                string line = raw.Trim();
                if (line.Length == 0)
                {
                    if (output.Count > 0 && output[^1].Length != 0)
                        output.Add("");
                    continue;
                }
                // Closing brackets at the start of the line close before the line is indented.
                int closers = 0;
                var depthBefore = open.ToList();
                while (closers < line.Length && line[closers] is '}' or ')' or ']' && depthBefore.Count > 0)
                {
                    depthBefore.RemoveAt(depthBefore.Count - 1);
                    closers++;
                }
                bool label = IsAccessLabel(line);
                int depth = 0;
                for (int i = 0; i < depthBefore.Count; i++)
                {
                    depth++;
                    // Inside a brace with an access word: one more, but the access word itself stays at the brace's level.
                    if (depthBefore[i].Bracket == '{' && depthBefore[i].Labelled && !(label && i == depthBefore.Count - 1))
                        depth++;
                }
                output.Add(new string('\t', depth) + line);
                if (label && open.Count > 0 && open[^1].Bracket == '{')
                    open[^1] = ('{', true);
                Scan(line, ref state, ref interpolation, open);
            }
            while (output.Count > 0 && output[^1].Length == 0)
                output.RemoveAt(output.Count - 1);
            return output.Count == 0 ? "" : string.Join(newline, output) + newline;
        }

        private static bool IsAccessLabel(string line)
        {
            foreach (string word in AccessWords)
            {
                if (!line.StartsWith(word, StringComparison.Ordinal))
                    continue;
                string rest = line[word.Length..].TrimStart();
                if (rest.StartsWith(':') && !rest.StartsWith("::", StringComparison.Ordinal))
                {
                    rest = rest[1..].TrimStart();
                    return rest.Length == 0 || rest.StartsWith("//", StringComparison.Ordinal);
                }
            }
            return false;
        }

        private enum State { Code, BlockComment, String, Character }

        /// <summary>Follows one line: the brackets it opens and closes in code, and whether it ends inside a comment or a string.</summary>
        private static void Scan(string line, ref State state, ref int interpolation, List<(char Bracket, bool Labelled)> open)
        {
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                char next = i + 1 < line.Length ? line[i + 1] : '\0';
                switch (state)
                {
                    case State.BlockComment:
                        if (c == '*' && next == '/')
                        {
                            state = State.Code;
                            i++;
                        }
                        break;
                    case State.String:
                        if (c == '\\')
                            i++;
                        else if (c == '"')
                            state = State.Code;
                        else if (interpolation > 0 && c == '{' && next != '{')
                        {
                            // A hole of an interpolated string: code until its `}` (its braces are not the file's).
                            int depth = 1;
                            int j = i + 1;
                            for (; j < line.Length && depth > 0; j++)
                                depth += line[j] == '{' ? 1 : line[j] == '}' ? -1 : 0;
                            i = j - 1;
                        }
                        else if (interpolation > 0 && c == '{')
                            i++;
                        break;
                    case State.Character:
                        if (c == '\\')
                            i++;
                        else if (c == '\'')
                            state = State.Code;
                        break;
                    default:
                        if (c == '/' && next == '/')
                            return;
                        if (c == '/' && next == '*')
                        {
                            state = State.BlockComment;
                            i++;
                        }
                        else if (c == '"')
                        {
                            interpolation = i > 0 && line[i - 1] == '$' ? 1 : 0;
                            state = State.String;
                        }
                        else if (c == '\'')
                            state = State.Character;
                        else if (c is '{' or '(' or '[')
                            open.Add((c, false));
                        else if (c is '}' or ')' or ']' && open.Count > 0)
                            open.RemoveAt(open.Count - 1);
                        break;
                }
            }
            // A string ends with its line in Antril (an unterminated one is the lexer's to report).
            if (state is State.String or State.Character)
                state = State.Code;
        }
    }
}
