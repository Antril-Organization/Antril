using Antril.Binding;
using Antril.Services;
using Antril.Syntax;

namespace Antril.Tests;

/// <summary>
/// The other places a diagnostic is about (G4): the first declaration of a name said twice, what an override replaces,
/// what an interface asks for, the functions a call could mean. In the same file or in another; the editor takes them as
/// related information and the command line as notes.
/// </summary>
public sealed class RelatedPlaceTests : CheckedTest
{
    /// <summary>A program with one mistake, its code, and the places it points at: the text there (up to the line's end) and what is said of it.</summary>
    private static readonly (string Code, string Source, (string At, string Message)[] Places)[] Cases =
    [
        ("AN1002", "public class A { }\npublic class A { public: i32 x; }\nMain() { }", [("A { }", "`A` is declared here first")]),
        ("AN1020", "public class A { i32 x; str x; }\nMain() { }", [("x; str x; }", "`x` is declared here first")]),
        ("AN1020", "public class A { i32 x; public: i32 x { get => 1; } }\nMain() { }", [("x; public:", "`x` is declared here first")]),
        ("AN1020", "public enum E { One, Two, One }\nMain() { }", [("One, Two", "`One` is declared here first")]),
        ("AN1030", "public class A { F(i32 a) { } F(i32 b) { } }\nMain() { }", [("F(i32 a)", "`F` is declared here first")]),
        ("AN1031", "public class A { i32 F; F() { } }\nMain() { }", [("F; F()", "`F` is declared here first")]),
        ("AN1009", "public final class A { }\npublic class B : A { }\nMain() { }", [("A { }", "`A` is declared `final` here")]),
        ("AN1038", "public class A { public: virtual F() { } }\npublic class B : A { public: F() { } }\nMain() { }", [("F() { } }", "`F` of `A` is here")]),
        ("AN1037", "public class A { public: virtual F() : i32 => 1; }\npublic class B : A { public: override F() : str => \"\"; }\nMain() { }", [("F() : i32", "`F` of `A` is here")]),
        ("AN1039", "public class A { public: virtual F() { } }\npublic class B : A { public: final override F() { } }\npublic class C : B { public: override F() { } }\nMain() { }",
            [("F() { } }\npublic class C", "`F` of `B` is here")]),
        ("AN1034", "public base class A { public: F(); G(); }\npublic class B : A { }\nMain() { }", [("F(); G()", "`F` is abstract here"), ("G(); }", "`G` is abstract here")]),
        ("AN1045", "public interface I { F() : i32; }\npublic class A : I { }\nMain() { }", [("F() : i32; }", "`I` asks for it here")]),
        ("AN1045", "public interface I { F() : i32; }\npublic class A : I { public: F() : str => \"\"; }\nMain() { }", [("F() : i32; }", "`I` declares it here")]),
        ("AN1045", "public interface I { i32 N { get; } }\npublic class A : I { }\nMain() { }", [("N { get; } }", "`I` asks for it here")]),
        ("AN2003", "Main() { i32 x = 1; i32 x = 2; }", [("x = 1", "`x` is declared here first")]),
        ("AN2004", "F(i32 x) { i32 x = 2; }\nMain() { F(1); }", [("i32 x) {", "the parameter is here")]),
        ("AN2004", "public class A { public: new(i32 x) { i32 x = 0; } }\nMain() { }", [("i32 x) {", "the parameter is here")]),
        ("AN2152", "public record value P { public: i32 X; }\nF(P p) : P => p with { X = 2, X = 3 };\nMain() { }", [("X = 2", "the first one is here")]),
        ("AN2057", "F(i32 a) { }\nF(str a) { }\nMain() { F(true); }", [("F(i32 a)", "`F(i32 a)` is here"), ("F(str a)", "`F(str a)` is here")]),
        ("AN2057", "public class A { public: new(i32 x) { } new(bool x) { } }\nMain() { new A(\"\"); }", [("new(i32 x)", "`.new(i32 x)` is here"), ("new(bool x)", "`.new(bool x)` is here")]),
        ("AN2058", "public interface I { }\npublic interface J { }\npublic class A : I, J { public: new() { } }\nF(I a) { }\nF(J a) { }\nMain() { F(new A()); }",
            [("F(I a)", "`F(I a)` takes them"), ("F(J a)", "`F(J a)` takes them")]),
        ("AN1085", "import System.Text as T;\nimport System.Collections as T;\nMain() { }", [("T;\nimport System.Collections", "`T` is imported here first")]),
    ];

    [Fact]
    public void A_diagnostic_points_at_the_other_place_it_is_about()
    {
        foreach (var (code, source, places) in Cases)
        {
            var result = ProgramRun.Compile(source);
            var said = result.Diagnostics.Where(d => d.Code == code).ToList();
            string shown = ProgramRun.Said(result) + " / " + string.Join("; ", said.SelectMany(d => d.Related));
            Check($"{code}: said once: {source}", said.Count == 1, shown);
            if (said.Count != 1)
                continue;
            var related = said[0].Related;
            Check($"{code}: its places: {source}", related.Count == places.Length
                && places.Zip(related).All(p => p.First.Message == p.Second.Message && p.Second.Source.Text[p.Second.Span.Start..].StartsWith(p.First.At, StringComparison.Ordinal)), shown);
        }
    }

    [Fact]
    public void What_is_in_a_library_has_no_place()
    {
        var result = ProgramRun.Compile("public class A : IComparable<A> { }\nMain() { }");
        var missing = result.Diagnostics.FirstOrDefault(d => d.Code == "AN1045");
        Check("an interface of System.Core: said, with no place in the sources", missing is { Related.Count: 0 }, ProgramRun.Said(result));
    }

    [Fact]
    public void What_a_library_wrote_for_the_program_has_no_place_either()
    {
        var shapes = AntrilCompiler.Compile([new SourceText("""
            // what every shape has, written once for all of them, in a file the program does not have
            public interface IShape { derive Scale(i32 a) { } }
            public class Many { public: new() { } F(i8 a) { } F(i16 a) { } F(i32 a) { } F(i64 a) { } F(u8 a) { } }
            """, "shape.ant")], [CoreLibrary.Read()], "Shapes").Assembly!;
        const string use = "public class A : IShape { i32 Scale; }\npublic class B : Many { public: new() { } F(str a) { } }\nMain() { new B().F(true); }";
        var source = new SourceText(use, "use.ant");
        var said = AntrilCompiler.Compile([source], [CoreLibrary.Read(), shapes], "Uses").Diagnostics;
        var none = said.FirstOrDefault(d => d.Code == "AN2057");
        Check("the program's candidate is shown however many the library has before it", none?.Related is [var only] && only.Source == source
            && use[only.Span.Start..].StartsWith("F(str", StringComparison.Ordinal), $"{string.Join("; ", said)}: {string.Join("; ", none?.Related ?? [])}");
        var clash = new AntrilWorkspace([CoreLibrary.Read(), shapes]).Analyze(source, []).Problems.Where(p => p.Code == "AN1031").ToList();
        Check("a derived function over the program's field: the editor says it, with no link to the library's text", clash is [{ Related.Count: 0 }],
            string.Join("; ", clash.Select(p => $"{p}: {string.Join("; ", p.Related)}")));
    }

    [Fact]
    public void A_derived_copy_points_at_where_it_was_written()
    {
        // The interface's file is the longer one: a place of it said in the class's file would be past its end.
        const string shape = "// what every shape has, written once for all of them\npublic interface IShape { derive Scale(i32 a) { } }";
        const string use = "public class A : IShape { public: new() { } }\npublic class B : A { public: new() { } Scale(str a) { } }\nMain() { new B().Scale(true); }";
        var one = new SourceText(shape, "shape.ant");
        var two = new SourceText(use, "use.ant");
        var said = AntrilCompiler.Compile([one, two], [CoreLibrary.Read()], "Derived").Diagnostics;
        var none = said.FirstOrDefault(d => d.Code == "AN2057");
        Check("a derived candidate is in the interface's file, the class's own in its file", none?.Related .Count == 2
            && none.Related.Any(r => r.Source == one && shape[r.Span.Start..].StartsWith("Scale(i32", StringComparison.Ordinal))
            && none.Related.Any(r => r.Source == two && use[r.Span.Start..].StartsWith("Scale(str", StringComparison.Ordinal)),
            $"{string.Join("; ", said)}: {string.Join("; ", none?.Related ?? [])}");

        var library = AntrilCompiler.Compile([one], [CoreLibrary.Read()], "Shapes").Assembly!;
        var compiled = AntrilCompiler.Compile([two], [CoreLibrary.Read(), library], "Uses").Diagnostics.FirstOrDefault(d => d.Code == "AN2057");
        Check("from a compiled library: only the class's own has a place to open", compiled?.Related is [var only] && only.Source == two, $"{compiled}: {string.Join("; ", compiled?.Related ?? [])}");
    }

    [Fact]
    public void The_other_place_may_be_in_another_file()
    {
        const string first = "public class Point { }\n", second = "// the second file\npublic class Point { }\nMain() { }\n";
        string folder = Path.Combine(Path.GetTempPath(), "related-places");
        var one = new SourceText(first, Path.Combine(folder, "one.ant"));
        var two = new SourceText(second, Path.Combine(folder, "two.ant"));
        var twice = AntrilCompiler.Compile([one, two], [CoreLibrary.Read()], "Two").Diagnostics.FirstOrDefault(d => d.Code == "AN1002");
        Check("AN1002 in the second file points at the first", twice?.Source == two && twice.Related is [var place] && place.Source == one
            && place.ToString() == $"{one.Path}(1,14): note: `Point` is declared here first", string.Join("; ", twice?.Related ?? []));
        var analysis = new AntrilWorkspace([CoreLibrary.Read()]).Analyze(two, [one]);
        var problem = analysis.Problems.FirstOrDefault(p => p.Code == "AN1002");
        Check("the editor says it in the open file, pointing at the other", problem is { Line: 2, Column: 14 } && problem.Related is [{ Line: 1, Column: 14, EndColumn: 19 } there] && there.Path == one.Path,
            $"{problem}: {string.Join("; ", problem?.Related ?? [])}");
        var other = new AntrilWorkspace([CoreLibrary.Read()]).Analyze(one, [two]).Problems.FirstOrDefault(p => p.Code == "AN1002");
        Check("and the same from the other file", other is { Line: 1, Column: 14 } && other.Related is [{ Line: 2, Column: 14 } back] && back.Path == two.Path, $"{other}");
    }
}
