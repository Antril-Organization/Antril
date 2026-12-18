namespace Antril.Syntax
{
    /// <summary>A range of characters in a source file.</summary>
    public readonly record struct TextSpan(int Start, int Length)
    {
        public int End => Start + Length;
        public static TextSpan FromBounds(int start, int end) => new(start, Math.Max(0, end - start));
        public override string ToString() => $"{Start}..{End}";
    }

    /// <summary>A source file: its text, its path, and where its lines start.</summary>
    public sealed class SourceText
    {
        private int[]? lineStarts;

        public SourceText(string text, string path = "")
        {
            Text = text;
            Path = path;
        }

        public string Text { get; }
        public string Path { get; }

        /// <summary>A piece of text a compiled library carries (a `derive` interface, a variadic template): no file to open.</summary>
        public bool FromLibrary { get; init; }

        /// <summary>
        /// Where code the pack wrote for a view (a .view file's members) starts: from there types may be named by an
        /// expression's, <c>$type(expr)</c> and <c>$element(collection)</c>, which nobody writes by hand.
        /// </summary>
        public int ViewFrom { get; init; } = int.MaxValue;

        public static SourceText FromFile(string path) => new(File.ReadAllText(path), path);

        public string this[TextSpan span] => Text.Substring(span.Start, Math.Min(span.Length, Text.Length - span.Start));

        /// <summary>1-based line and column of <paramref name="position"/>.</summary>
        public (int Line, int Column) LineColumn(int position)
        {
            lineStarts ??= LineStarts(Text);
            int index = Array.BinarySearch(lineStarts, position);
            if (index < 0)
                index = ~index - 1;
            return (index + 1, position - lineStarts[index] + 1);
        }

        private static int[] LineStarts(string text)
        {
            var starts = new List<int> { 0 };
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n')
                    starts.Add(i + 1);
            }
            return [.. starts];
        }

        /// <summary>
        /// The <c>///</c> lines just above <paramref name="position"/> (attribute lines between them and it skipped), joined
        /// with line breaks; null when there are none.
        /// </summary>
        public string? DocBefore(int position)
        {
            int end = position;
            while (end > 0 && Text[end - 1] != '\n')
                end--;
            List<string>? lines = null;
            while (end > 0)
            {
                int lineEnd = end - 1; // the line break ending the line above
                int lineStart = lineEnd;
                while (lineStart > 0 && Text[lineStart - 1] != '\n')
                    lineStart--;
                var line = Text.AsSpan(lineStart, lineEnd - lineStart).Trim();
                if (line.StartsWith("///"))
                    (lines ??= []).Add(line[3..].Trim().ToString());
                else if (lines is not null || !(line.StartsWith("[") && line.EndsWith("]")))
                    break;
                end = lineStart;
            }
            if (lines is null)
                return null;
            lines.Reverse();
            return string.Join("\n", lines);
        }

        public override string ToString() => Path;
    }

    public enum DiagnosticSeverity : byte { Error, Warning }

    /// <summary>Another place a diagnostic is about (the `{` a missing `}` closes, the first declaration of a name), in its file or in another, with what it is there.</summary>
    public sealed record RelatedPlace(SourceText Source, TextSpan Span, string Message)
    {
        /// <summary>As a note under the diagnostic: <c>file(line,column): note: message</c>.</summary>
        public override string ToString()
        {
            var (line, column) = Source.LineColumn(Span.Start);
            return $"{Source.Path}({line},{column}): note: {Message}";
        }
    }

    /// <summary>An edit that fixes what a diagnostic says: <see cref="Text"/> in place of <see cref="Span"/> (an editor's quick fix).</summary>
    public sealed record SuggestedFix(string Title, TextSpan Span, string Text);

    public sealed record Diagnostic(DiagnosticSeverity Severity, string Code, string Message, SourceText Source, TextSpan Span)
    {
        public bool IsError => Severity == DiagnosticSeverity.Error;

        /// <summary>Other places the diagnostic is about.</summary>
        public IReadOnlyList<RelatedPlace> Related { get; init; } = [];

        /// <summary>The edits that fix it, the likeliest first.</summary>
        public IReadOnlyList<SuggestedFix> Fixes { get; init; } = [];

        public override string ToString()
        {
            var (line, column) = Source.LineColumn(Span.Start);
            string where = Source.Path.Length > 0 ? $"{Source.Path}({line},{column})" : $"({line},{column})";
            return $"{where}: {(IsError ? "error" : "warning")} {Code}: {Message}";
        }
    }

    /// <summary>Diagnostics in the order they were reported. Not thread-safe: each file reports into its own bag.</summary>
    public sealed partial class DiagnosticBag : List<Diagnostic>
    {
        public bool HasErrors => this.Any(d => d.IsError);

        public void Error(string code, string message, SourceText source, TextSpan span) =>
            Add(Suggested(new Diagnostic(DiagnosticSeverity.Error, code, message, source, span)));

        /// <summary>A fix of the diagnostic reported last.</summary>
        public void Fix(string title, TextSpan span, string text)
        {
            if (Count > 0)
                this[^1] = this[^1] with { Fixes = [.. this[^1].Fixes, new SuggestedFix(title, span, text)] };
        }

        /// <summary>Another place the diagnostic reported last is about (not a compiled library's: it has no file to open).</summary>
        public void Relate(SourceText source, TextSpan span, string message)
        {
            if (Count > 0 && !source.FromLibrary)
                this[^1] = this[^1] with { Related = [.. this[^1].Related, new RelatedPlace(source, span, message)] };
        }

        /// <summary>
        /// A message that names the name to write (": did you mean `Count`?", ": Antril writes `i32`") fixes itself: that
        /// name in place of the one at the diagnostic's place.
        /// </summary>
        private static Diagnostic Suggested(Diagnostic diagnostic)
        {
            var match = SuggestedName().Match(diagnostic.Message);
            if (!match.Success || diagnostic.Span.Start >= diagnostic.Source.Text.Length)
                return diagnostic;
            string text = diagnostic.Source.Text;
            int end = diagnostic.Span.Start;
            while (end < text.Length && end < diagnostic.Span.End && (char.IsLetterOrDigit(text[end]) || text[end] == '_'))
                end++;
            if (end == diagnostic.Span.Start)
                return diagnostic;
            string name = match.Groups[1].Value;
            return diagnostic with { Fixes = [new SuggestedFix($"Change to `{name}`", TextSpan.FromBounds(diagnostic.Span.Start, end), name)] };
        }

        [System.Text.RegularExpressions.GeneratedRegex(@"(?:did you mean|Antril writes) `([A-Za-z_][A-Za-z0-9_]*)`")]
        private static partial System.Text.RegularExpressions.Regex SuggestedName();

        public void Warning(string code, string message, SourceText source, TextSpan span) =>
            Add(new Diagnostic(DiagnosticSeverity.Warning, code, message, source, span));
    }
}
