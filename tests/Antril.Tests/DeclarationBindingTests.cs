using Antril.Binding;
using Antril.Syntax;

namespace Antril.Tests;

/// <summary>
/// Declarations the binder reads seldom: operator constraints met by primitives, `fixedsize`, a primitive by its type's
/// name, inline arrays sized by `sizeof`, enum members from a later enum by a qualified name, two extension blocks of one
/// type, type arguments inferred through arrays, nullables and functions; and the one diagnostic of each mistake in a
/// declaration (an unknown type inside another, a static `fixed` field, `[Import]` with a number…).
/// </summary>
public sealed class DeclarationBindingTests : CheckedTest
{
    private void Prints(string what, string source, string expected)
    {
        string printed = ProgramRun.Prints(source);
        Check(what, printed == expected.Replace("\r\n", "\n"), printed);
    }

    private void Refused(string what, string source, string code, params string[] says)
    {
        var result = ProgramRun.Compile(source);
        string all = ProgramRun.Said(result);
        Check($"{code}: {what}", !result.Success && result.Diagnostics.Count == 1 && result.Diagnostics[0].Code == code
            && says.All(w => all.Contains(w, StringComparison.Ordinal)), all);
    }

    [Fact]
    public void Shared_namespace_keeps_reference_members_visible()
    {
        var library = AntrilCompiler.Compile("into namespace Shared { public const i32 Limit = 41; public Twice(i32 x) : i32 => x * 2; }");
        Check("the reference compiles", library.Success, string.Join("; ", library.Diagnostics));
        if (!library.Success)
            return;
        var result = AntrilCompiler.Compile([new SourceText("""
            import Limit from Shared as Max;
            import Twice from Shared as Double;
            into namespace Shared
            {
                Twice(bool flag) : i32 => flag ? 1 : 0;
                Own() : i32 => Twice(Limit) + Twice(true);
            }
            const i32 Both = Max + Shared.Limit;
            F() : i32 => Shared.Twice(Double(Both));
            """, "use.ant")], [library.Assembly!], "Consumer");
        Check("picked imports, qualified constants and both forms of call bind", result.Success, string.Join("; ", result.Diagnostics));
    }

    [Fact]
    public void Operator_constraints_met_by_primitives() => Prints("primitives' operators", """
        Not<T : op !(T) : T>(T x) : T => !x;
        Flip<T : op ~(T) : T>(T x) : T => ~x;
        And<T : op &(T, T) : T>(T a, T b) : T => a & b;
        Fs<T : fixedsize>(T x) : T => x;
        Main() : i32 { Console.WriteLine($"{Not(true)} {Flip(5)} {And(6, 3)} {And(true, false)} {Fs(3)}"); return 0; }
        """, "false -6 2 false 3\n");

    [Fact]
    public void A_bool_does_not_meet_a_complement_constraint()
    {
        var result = ProgramRun.Compile("Flip<T : op ~(T) : T>(T x) : T => ~x; F() : bool => Flip(true);");
        Check("one diagnostic that says `bool` has no `~`", result.Diagnostics.Count == 1 && result.Diagnostics[0].ToString() is var said
            && said.Contains("bool", StringComparison.Ordinal) && said.Contains('~'), ProgramRun.Said(result));
    }

    [Fact]
    public void Constraints_on_shifts_and_on_declared_operators_parse()
    {
        Prints("a shift constraint", "Shl<T : op <<(T, i32) : T>(T a) : T => a << 2; Main() : i32 { Console.WriteLine(Shl(1)); return 0; }", "4\n");
        var result = ProgramRun.Compile("public value V { public: i32 x; op <+>(V a, V b) : V precedence(PrecedenceLevel.Additive) => a; } Mix<T : op <+>(T, T) : T>(T a, T b) : T => a;");
        Check("a constraint on `<+>` parses", result.Success, ProgramRun.Said(result));
    }

    [Fact(Skip = "bug: `a <+> b` on a `T : op <+>(T, T) : T` is AN2123: the HIR has no expression for an operator of the program's own that a constraint requires, so the binder has nothing to bind it to (Larva)")]
    public void A_declared_operator_required_by_a_constraint_is_used()
    {
        var result = ProgramRun.Compile("public value V { public: i32 x; op <+>(V a, V b) : V precedence(PrecedenceLevel.Additive) => a; } Mix<T : op <+>(T, T) : T>(T a, T b) : T => a <+> b;");
        Check("`a <+> b` on a constrained T", result.Success, ProgramRun.Said(result));
    }

    [Fact]
    public void Declarations_written_seldom()
    {
        Prints("a primitive by its type's name", "F(Int32 x) : i32 => x + 1; Main() : i32 { Console.WriteLine(F(1)); return 0; }", "2\n");
        Prints("inline arrays sized by `sizeof`", """
            public value V { public: fixed u8[sizeof(i32) * 2] a; fixed u8[2 * sizeof(i64)] b; fixed u8[sizeof(i16)] c; }
            Main() : i32 { V v = new V(); Console.WriteLine(v.a.Length + v.b.Length + v.c.Length); return 0; }
            """, "26\n");
        Prints("an enum member from a later enum by a qualified name, and its negation", """
            into namespace App { public enum B { Y = 3 } }
            public enum A { X = App.B.Y, Z = -X }
            Main() : i32 { Console.WriteLine((i32)A.X * 10 + (i32)A.Z); return 0; }
            """, "27\n");
        Prints("two extension blocks of one type", """
            ext(i32 n) { public: Twice() : i32 => n * 2; }
            ext(i32 n) { public: Thrice() : i32 => n * 3; }
            Main() : i32 { Console.WriteLine(4.Twice() + 4.Thrice()); return 0; }
            """, "20\n");
        Prints("type arguments inferred through arrays, nullables and functions", """
            A<T>(T[] a) : i32 => a.Length;
            N<T>(T? a) : bool => a == null;
            Fn<T>(func<T> : i32 f, T x) : i32 => f(x);
            Main() : i32 { Console.WriteLine(A([1, 2]) + Fn((i32 x) => x * 2, 4)); str? s = null; Console.WriteLine(N(s)); return 0; }
            """, "10\ntrue\n");
        var exported = ProgramRun.Compile("[Export(\"named_f\")] F() : i32 => 1;");
        Check("an export under a name of its own", exported.Success, ProgramRun.Said(exported));
    }

    [Fact]
    public void A_type_argument_is_inferred_through_a_reference() => Prints("through a reference", """
        R<T>(&T a) : i32 => 1;
        Main() : i32 { i32 v = 3; Console.WriteLine(R(&v)); return 0; }
        """, "1\n");

    [Fact]
    public void A_mistake_in_a_declaration_is_one_diagnostic()
    {
        Refused("an unknown type argument", "import System.Collections; F(List<Nope> x) { }", "AN1014", "`Nope`");
        Refused("an inline array of an unknown type", "public value V { public: fixed Nope[4] items; }", "AN1014", "`Nope`");
        Refused("an inline array sized by an unknown type", "public value V { public: fixed u8[sizeof(Nope)] a; }", "AN1014", "`Nope`");
        Refused("a nullable of an unknown type", "F(Nope? x) { }", "AN1014", "`Nope`");
        Refused("a function type with an unknown parameter", "F(func<Nope> : i32 f) { }", "AN1014", "`Nope`");
        Refused("a constructor with an unknown parameter type", "public class C { public: new(Nope x) { } }", "AN1014", "`Nope`");
        Refused("a property of an unknown type", "public class C { public: Nope P { get; } }", "AN1014", "`Nope`");
        Refused("a static `fixed` field", "public value V { public: static fixed i32[4] items; }", "AN1074", "not static");
        Refused("`[Import]` with a number", "[Import(1)] F() : i32;", "AN1052", "`[Import]`");
        Refused("a virtual field", "public base class B { public: virtual i32 x; }", "AN1102", "`x`");
        Refused("an interface that extends one twice, converted to another", """
            public interface A { } public interface B : A { } public interface C : A { } public interface D : B, C { } public interface Other { }
            public class K : D { }
            F(K k) : Other => k;
            """, "AN2084", "`Other`");
    }

    [Fact]
    public void A_program_without_the_core_library_s_string_is_told()
    {
        var result = AntrilCompiler.Compile([new SourceText("into namespace System { public class Any { } }", "core.ant"), new SourceText("F(str s) { }", "p.ant")], "P");
        Check("AN1013: `str` without System.String", !result.Success && result.Diagnostics.Any(d => d.Code == "AN1013" && d.ToString().Contains("System.String", StringComparison.Ordinal)),
            string.Join("; ", result.Diagnostics));
    }
}
