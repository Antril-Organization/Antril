using System.Text.Json;
using Antril.Binding;
using Antril.Syntax;

namespace Antril.Tests;

/// <summary>
/// Every place the compiler reports a diagnostic from, reached by the smallest program that makes that mistake:
/// Diagnostics/sites.json lists them (the code, the source file and line that reports it, what the mistake is, the
/// program). Found by measuring which reporting lines no other test ran; a new diagnostic gets its case there.
/// </summary>
public sealed class DiagnosticSiteTests : CheckedTest
{
    private sealed record Site(string Code, string Where, string What, string Core, string Source);

    /// <summary>A core library with nothing but the root class: for the diagnostics said when a program lacks System.String, System.Type…</summary>
    private const string MinimalCore = "into namespace System { public class Any { } }";

    /// <summary>
    /// Code longer than any person writes (generated): it compiles or is refused with a diagnostic that says where, and
    /// never takes the compiler down.
    /// </summary>
    [Fact]
    public void Huge_expressions_compile_or_are_refused_with_a_diagnostic()
    {
        (string What, string Source)[] huge =
        [
            ("a sum of 30000 terms", "F(i32 x) : i32 => " + string.Join("+", Enumerable.Repeat("x", 30000)) + ";"),
            ("a sum of 12000 terms", "F(i32 x) : i32 => " + string.Join("+", Enumerable.Repeat("x", 12000)) + ";"),
            ("5000 strings joined", "import System; F(str x) : str => " + string.Join("+", Enumerable.Repeat("x", 5000)) + ";"),
            ("12000 calls in a chain", "class N { public: Me() : N => this; } F(N a) : N => a" + string.Concat(Enumerable.Repeat(".Me()", 12000)) + ";"),
            ("12000 members in a chain", "class N { public: N? n; } F(N a) : N? => a" + string.Concat(Enumerable.Repeat("!.n", 12000)) + ";"),
            ("a pattern of 12000 alternatives", "F(i32 x) : bool => x is " + string.Join(" or ", Enumerable.Repeat("1", 12000)) + ";"),
            ("12000 conditions", "F(bool x) : bool => " + string.Join(" && ", Enumerable.Repeat("x", 12000)) + ";"),
            ("3000 nested parentheses", "F(i32 x) : i32 => " + new string('(', 3000) + "x" + new string(')', 3000) + ";"),
            ("3000 nested blocks", "F() " + string.Concat(Enumerable.Repeat("{ ", 3000)) + string.Concat(Enumerable.Repeat("} ", 3000))),
            ("3000 nested array types", "F(i32" + string.Concat(Enumerable.Repeat("[]", 3000)) + " x) { }"),
            ("3000 nested generic types", "class B<T> { } F(" + string.Concat(Enumerable.Repeat("B<", 3000)) + "i32" + new string('>', 3000) + " x) { }"),
            ("3000 unary operators", "F(i32 x) : i32 => " + new string('-', 3000).Replace("--", "- -") + "x;"),
        ];
        foreach (var (what, source) in huge)
        {
            var result = AntrilCompiler.Compile([.. CoreLibrary.Sources, new SourceText(source, "huge.ant")], "Huge");
            Check($"{what}: compiled, or refused with a diagnostic that has a code and a place",
                result.Success || result.Diagnostics.All(d => d.Code.StartsWith("AN", StringComparison.Ordinal)), string.Join("; ", result.Diagnostics.Take(3).Select(d => d.ToString()[..Math.Min(160, d.ToString().Length)])));
        }
    }

    /// <summary>What a diagnostic says: the mistake that was made (not one that follows from it), in the words a program is written in.</summary>
    [Fact]
    public void Diagnostics_say_the_mistake_in_the_program_s_words()
    {
        (string Source, string Code, string Says, string Never, string What)[] cases =
        [
            ("F<T : fixed(0)>(T a) : T => a;", "AN0028", "", "AN0010", "a wrong constraint of a generic function is that mistake, not a cascade of syntax errors"),
            ("F(i32 a) : i32 => a switch { _ => null };", "AN2084", "null", "T2147483646", "`null` where a number goes is called `null`"),
            ("F(i32* p) : str => \"a\" + p;", "AN2097", "ToString", "arithmetic", "a pointer joined to a string is no pointer arithmetic"),
            ("class B<T> { public: static i32? Seed = 4; }", "AN1022", "nullable", "", "a nullable static of a generic type with a value"),
            ("ext(i32 n) { Twice() : i32 => n * 2; } F() : i32 => 3.Twice();", "AN1401", "extension block", "$ext", "an extension's function without `public:`"),
            ("G(i32 a) { } G(bool a) { } F() { G(1.5); }", "AN2057", "`G`", "", "the function no overload of which takes the arguments is named in backticks"),
            ("F(i32 x) { x<i32>(1); }", "AN2055", "type arguments", "later phase", "type arguments on a call of a local"),
            ("class C { public: into namespace N { } }", "AN1018", "inside a type", "later phase", "a namespace block inside a type"),
            ("F(i32 into, i32 b) : i32 => b; G() : i32 => 1;", "AN0010", "`into` is a word of the language", "expected", "a word of the language as a parameter's name is that one mistake"),
            ("enum Kind { class, Other }", "AN0010", "`class` is a word of the language", "expected", "and as an enum member's"),
            ("F(any x) : bool => x is i32 n and > 40;", "AN2086", "test its type first", "AN2090", "a comparison of what is not a number yet is that one mistake"),
            ("value P<T : snumber> { public: T x; new(T x); new() : this(default(T)); public op +(P<T> a, P<T> b) : P<T> => new P<T>(a.x + b.x); }",
                "AN0043", "`: (…)`", "AN0019", "`: this(…)` in a constructor's head is that one mistake, not a cascade of syntax errors"),
            ("F<T : number>(T x) : T => x; class P { } G() { F(new P()); }", "AN2094", "System.INumber", "[System.Core]", "a library's type by its name, without the library's"),
        ];
        foreach (var (source, code, says, never, what) in cases)
        {
            var result = AntrilCompiler.Compile([.. CoreLibrary.Sources, new SourceText("import System;\n" + source, "said.ant")], "Said");
            string all = string.Join("; ", result.Diagnostics.Select(d => d.ToString()));
            Check($"{code}: {what}", !result.Success && result.Diagnostics.Any(d => d.Code == code && d.ToString().Contains(says, StringComparison.Ordinal))
                && (never.Length == 0 || !all.Contains(never, StringComparison.Ordinal)), all[..Math.Min(400, all.Length)]);
        }
    }

    [Fact]
    public void Every_listed_diagnostic_site_reports_its_code()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Diagnostics", "sites.json")));
        var sites = document.RootElement.EnumerateArray().Select(e => new Site(e.GetProperty("code").GetString()!, e.GetProperty("site").GetString()!,
            e.GetProperty("what").GetString()!, e.GetProperty("core").GetString()!, e.GetProperty("source").GetString()!)).ToArray();
        Check($"the list has its cases ({sites.Length})", sites.Length >= 200);
        var library = CoreLibrary.Sources;
        var reported = new string[sites.Length];
        Parallel.For(0, sites.Length, i =>
        {
            var site = sites[i];
            List<SourceText> sources = site.Core == "minimal" ? [new SourceText(MinimalCore, "core.ant")] : [.. library];
            sources.Add(new SourceText(site.Source, "wrong.ant"));
            try
            {
                var result = AntrilCompiler.Compile(sources, "Wrong");
                reported[i] = result.Success ? "compiled" : string.Join("; ", result.Diagnostics.Take(4).Select(d => d.ToString()));
                if (!result.Success && result.Diagnostics.Any(d => d.Code == site.Code))
                    reported[i] = "";
            }
            catch (Exception e)
            {
                reported[i] = $"the compiler threw {e.GetType().Name}: {e.Message}";
            }
        });
        for (int i = 0; i < sites.Length; i++)
            Check($"{sites[i].Code} ({sites[i].Where}): {sites[i].What}", reported[i].Length == 0, reported[i]);
    }
}
