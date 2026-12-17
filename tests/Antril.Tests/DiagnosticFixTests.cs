using Antril.Syntax;

namespace Antril.Tests;

/// <summary>
/// Diagnostics carry what fixes them (an editor's quick fixes) and the other places they are about: each fix, applied
/// to the program, leaves a program that compiles; a `}` missing at the end of a file points at the `{` it closes.
/// </summary>
public sealed class DiagnosticFixTests : CheckedTest
{
    [Fact]
    public void A_fix_applied_leaves_a_program_that_compiles()
    {
        (string Source, string Code, string Title, string What)[] cases =
        [
            ("F()\n{\n    i32 x = 1\n    i32 y = x;\n}", "AN0010", "Add `;`", "a `;` missing at a line's end"),
            ("F() { Consle.WriteLine(1); }", "AN2033", "Change to `Console`", "a name it probably means"),
            ("F() : i32 { int x = 1; return x; }", "AN1014", "Change to `i32`", "another language's `int`"),
            ("public class Box { public: i32 Count; } F(Box b) : i32 => b.Cuont;", "AN2039", "Change to `Count`", "a member it probably means"),
            ("public class P { public: i32 x; new(i32 x) { this.x = x; } new() : this(0) { } }", "AN0043", "Remove `this`", "`: this(…)`"),
            ("F() { List<i32> items = new List<i32>(); }", "AN1014", "Import `System.Collections`", "a type of a namespace not imported"),
            ("F() : bool => File.Exists(\"x\");", "AN2033", "Import `System.IO`", "a name of a namespace not imported"),
        ];
        foreach (var (source, code, title, what) in cases)
        {
            var result = ProgramRun.Compile(source);
            var diagnostic = result.Diagnostics.FirstOrDefault(d => d.Code == code);
            var fix = diagnostic?.Fixes.FirstOrDefault(f => f.Title == title);
            Check($"{code}: {what}: its fix is `{title}`", fix?.Title == title, ProgramRun.Said(result) + " / " + string.Join(", ", diagnostic?.Fixes.Select(f => f.Title) ?? []));
            if (fix?.Title != title)
                continue;
            // The program's own text is what the diagnostic's places count in (ProgramRun may add imports before it).
            string text = diagnostic!.Source.Text;
            string fixedText = text[..fix!.Span.Start] + fix.Text + text[fix.Span.End..];
            int prefix = text.Length - source.Length;
            var again = ProgramRun.Compile(fixedText[prefix..]);
            Check($"{code}: {what}: fixed, it compiles", again.Diagnostics.Count(d => d.IsError) == 0, fixedText[prefix..] + " → " + ProgramRun.Said(again));
        }
    }

    [Fact]
    public void A_missing_brace_points_at_the_one_it_closes()
    {
        const string source = "F()\n{\n    if (true)\n    {\n        i32 x = 1;\n}\n";
        var result = ProgramRun.Compile(source);
        var missing = result.Diagnostics.FirstOrDefault(d => d.Code == "AN0010" && d.Message.Contains("end of file", StringComparison.Ordinal));
        var related = missing?.Related.FirstOrDefault();
        string text = missing?.Source.Text ?? "";
        Check("the `}` missing at the end of the file: the `{` that is not closed",
            related is { Message: "this `{` is not closed" } && text[related.Span.Start] == '{' && missing!.Source.LineColumn(related.Span.Start).Line == missing.Source.LineColumn(text.IndexOf("{\n", StringComparison.Ordinal)).Line,
            ProgramRun.Said(result) + " / " + (related is null ? "none" : $"{missing!.Source.LineColumn(related.Span.Start)} {related.Message}"));
    }
}
