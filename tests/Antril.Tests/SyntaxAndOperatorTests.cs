using Antril.Binding;
using Antril.Services;
using Antril.Syntax;
using H = Larva.Hir;

namespace Antril.Tests;

/// <summary>
/// What the lexer and the parser read seldom (compound assignments, `>>=`, separators before a suffix, relational
/// patterns, arrays of arrays of two dimensions), declared operators' precedence (by a bare level, by an enum of the
/// program or of a library) and their table across assemblies, `derive` and `static if`, quoted calls and conditionals:
/// what they print, and the one diagnostic of each mistake.
/// </summary>
public sealed class SyntaxAndOperatorTests : CheckedTest
{
    private static readonly Lazy<H.HirAssembly> core = new(CoreLibrary.Read);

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
    public void Contextual_variadic_and_parenthesized_null_assertions_parse_without_eating_operands()
    {
        var result = ProgramRun.Compile("""
            into namespace Types
            {
                public class variadic { public: class Inner { } }
                Plain(variadic x) { }
                Array(variadic[] x) { }
                Qualified(variadic.Inner x) { }
                Packed(variadic i32[] x) { }
            }
            Unwrap(i32? x) : i32 => (x)!;
            Invert(bool x) : any => (any)!x;
            """);
        Check("named variadic types, a variadic parameter, postfix ! and cast-of-prefix ! compile",
            result.Success, ProgramRun.Said(result));
    }

    [Fact]
    public void Seldom_written_operators_and_literals() => Prints("compound assignments, patterns, literals", """
        Main() : i32
        {
            i32 a = 100; a /= 3; Console.WriteLine(a);
            a %= 7; Console.WriteLine(a);
            i32 b = 256; b >>= 2; Console.WriteLine(b);
            i32[,]?[] grid = new i32[2][,]?;
            Console.WriteLine(grid.Length);
            Console.WriteLine(3 is <= 3);
            Console.WriteLine(3 is != 3);
            Console.WriteLine(1_000_ + 1_i32);
            Console.WriteLine((i32)'\0');
            return 0;
        }
        """, "33\n5\n64\n2\ntrue\nfalse\n1001\n0\n");

    /// <summary>`new T?[n]` takes every element type (a primitive's `?` was read as a conditional's).</summary>
    [Fact]
    public void New_arrays_of_nullable_elements() => Prints("new T?[n]", """
        public value V { public: i32 x; }
        public enum E { A, B }
        Pick(bool empty) : i32[] => empty ? new i32[0] : [1, 2];
        Main() : i32
        {
            i32?[] a = new i32?[0]; Console.WriteLine(a.Length);
            i32?[] b = new i32?[3]; b[1] = 7;
            loop (i32? x in b) { Console.WriteLine(x ?? -1); }
            bool?[] c = new bool?[2]; c[0] = false; Console.WriteLine(c[0] ?? true); Console.WriteLine(c[1] == null);
            f64?[] d = new f64?[1]; d[0] = 2.5; Console.WriteLine(d[0] ?? 0.0);
            u8?[] e = new u8?[1]; Console.WriteLine(e[0] == null);
            i32?[,] g = new i32?[2, 2]; g[1, 1] = 4; Console.WriteLine(g[1, 1] ?? 0); Console.WriteLine(g[0, 0] == null);
            i32?[][] h = [[null, 5]];
            Console.WriteLine(h[0][1] ?? 0);
            str?[] s = new str?[1]; Console.WriteLine(s[0] == null);
            V?[] v = new V?[1]; Console.WriteLine(v[0] == null);
            E?[] n = new E?[1]; Console.WriteLine(n[0] == null);
            Console.WriteLine(Pick(true).Length + Pick(false).Length);
            return 0;
        }
        """, "0\n-1\n7\n-1\nfalse\ntrue\n2.5\ntrue\n4\ntrue\n5\ntrue\ntrue\ntrue\n2\n");

    /// <summary>A level of 30 (`Lv.Top`, the same as `Lv.High`) is below `Additive`: `<+>` binds tighter than `<*>` here.</summary>
    [Fact]
    public void Precedence_by_a_level_s_name_and_by_an_enum_of_the_program() => Prints("precedence", """
        public enum Lv { Low = 10, Mid, High = 30, Top = High }
        public value V
        {
        public:
            i32 x;
            new(i32 x) { this.x = x; }
            op <+>(V a, V b) : V precedence(Additive) => new V(a.x + b.x);
            op <*>(V a, V b) : V precedence(Lv.Top) => new V(a.x * b.x);
            op <->(V a, V b) : V precedence(Lv.Mid) => new V(a.x - b.x);
        }
        Main() : i32 { V r = new V(1) <+> new V(2) <*> new V(3); Console.WriteLine(r.x); V s = new V(10) <-> new V(1); Console.WriteLine(s.x); return 0; }
        """, "9\n9\n");

    /// <summary>
    /// A library's operators: a program that uses them parses them with the library's precedence (`<*>` binds tighter than
    /// `<+>`: only then do the operand types meet), and a program's operator may take its level from a library's enum.
    /// </summary>
    [Fact]
    public void A_library_s_operators_keep_their_precedence_in_a_program()
    {
        const string library = """
            into namespace Ops
            {
                public enum Levels { Tight = 300 }
                public value W { public: i32 x; new(i32 x) { this.x = x; } }
                public value V
                {
                public:
                    i32 x;
                    new(i32 x) { this.x = x; }
                    op <+>(V a, W b) : W precedence(PrecedenceLevel.Additive) => new W(a.x + b.x);
                    op <*>(V a, V b) : W precedence(PrecedenceLevel.Multiplicative) => new W(a.x * b.x);
                }
            }
            """;
        var lib = AntrilCompiler.Compile([new SourceText(library, "ops.ant")], [core.Value], "Ops");
        Check("the library compiles", lib.Success, string.Join("; ", lib.Diagnostics.Take(3)));
        if (!lib.Success)
            return;
        const string program = """
            import Ops;
            F() : i32 => (new V(1) <+> new V(2) <*> new V(3)).x;
            public value Mine { public: i32 x; op <%%>(Mine a, Mine b) : Mine precedence(Levels.Tight) => a; }
            """;
        var used = AntrilCompiler.Compile([new SourceText(program, "use.ant")], [core.Value, lib.Assembly!], "Use");
        Check("the program parses `<+>` and `<*>` with the library's levels, and takes a level from its enum", used.Success, string.Join("; ", used.Diagnostics.Take(3)));
    }

    /// <summary>A document that declares operators analyzed twice: the second analysis reads it from the parse cache.</summary>
    [Fact]
    public void A_document_with_its_own_operators_is_parsed_once_for_two_analyses()
    {
        var workspace = new AntrilWorkspace([core.Value]);
        var source = new SourceText("""
            public value V { public: i32 x; op <+>(V a, V b) : V precedence(PrecedenceLevel.Additive) => a; left op ~~(V a) : V => a; right op !!(V a) : V => a; }
            F(V a) : V => ~~a <+> a!!;
            """, "ops.ant");
        var first = workspace.Analyze(source);
        var second = workspace.Analyze(source);
        Check("both analyses find no problem", first.Problems.Count == 0 && second.Problems.Count == 0, string.Join("; ", second.Problems.Select(p => p.Message)));
        workspace.Parsed.Clear();
        Check("and after the cache is cleared, the same", workspace.Analyze(source).Problems.Count == 0);
    }

    [Fact]
    public void Derived_members_with_properties_and_static_conditions() => Prints("derive", """
        public interface IDescribe<TSelf : IDescribe<TSelf>>
        {
            derive Describe() : str
            {
                str s = "";
                static loop (field F f in TSelf)
                {
                    static if (f.Name.EndsWith("e") && 1 < 2 && 2 <= 2 && 3 > 1 && 3 >= 3 && 1 == 1 && "a" != "b" && true == true)
                        s = s + nameof(f) + ";";
                }
                return s;
            }
        }
        public class P : IDescribe<P> { public: i32 x = 1; i32 Size { get; set; } i32 Price { get; set; } }
        Main() : i32 { Console.WriteLine(new P().Describe()); return 0; }
        """, "Size;Price;\n");

    /// <summary>A `static loop` that repeats a field, a function and a property per type, and the pack as a generic type's arguments after another.</summary>
    [Fact]
    public void Variadic_members_of_every_kind() => Prints("variadic", """
        public class Keyed<K, TRest...> { public: K key; TRest rest; }
        public value Bag<TArgs...>
        {
        public:
            static loop (T in TArgs)
            {
                T item;
                Get() : T => item;
                i32 Size { get => 1; }
            }
            new(TArgs value) { static loop (T in TArgs) item = value; }
            Same() : Keyed<i32, TArgs> => new Keyed<i32, TArgs>();
        }
        Main() : i32
        {
            Bag<i32, bool> b = new Bag<i32, bool>(7, true);
            Console.WriteLine(b.Get0() + b.Size0 + b.Size1);
            Console.WriteLine(b.Get1());
            Keyed<i32, i32, bool> k = b.Same();
            Console.WriteLine(k.key);
            return 0;
        }
        """, "9\ntrue\n0\n");

    [Fact]
    public void Quoted_functions_with_calls_and_conditionals() => Prints("quoted", """
        Twice(i32 x) : i32 => x * 2;
        Show(const func<i32> : i32 f) : str => f.Body.ToString();
        Main() : i32 { Console.WriteLine(Show(x => Twice(x) > 3 ? x : -x)); Console.WriteLine(Show(x => x switch { 1 => 2, _ => 3 })); return 0; }
        """, "((Twice(x) > 3) ? x : -x)\nx switch { 1 => 2, _ => 3 }\n");

    [Fact]
    public void Mistakes_of_declarations_are_one_diagnostic_each()
    {
        Refused("a conversion outside a type", "op (i64)(i32 m) => m;", "AN0022", "inside the type");
        Refused("a property's body with braces of its own", "public class C { public: i32 P { foo { bar } } }", "AN0015", "found `foo`");
        Refused("associativity given to a built-in operator", "public value V { public: i32 x; op +(V a, V b) : V associativity(Associativity.Right) => a; }", "AN1066", "`+` is built in");
        Refused("an associativity that is a number", "public value V { public: i32 x; op <+>(V a, V b) : V precedence(PrecedenceLevel.Additive) associativity(3) => a; }", "AN1069", "Associativity.Left");
        Refused("`derive` on a class's function", "public class C { public: derive F() : i32 => 1; }", "AN1425", "interface's function");
        Refused("`derive` on a nested type's function", "public class C { public class D { public: derive F() : i32 => 1; } }", "AN1425", "interface's function");
        Refused("`derive` on a namespace's function", "derive F() : i32 => 1;", "AN1425", "interface's function");
        Refused("a `static loop` in a namespace", "static loop (T in TArgs) { }", "AN1420", "variadic template");
        Refused("a field before the start of its value", "import System.Runtime.InteropServices;\n[ValueLayout(Layout.Explicit)] public value V { public: [FieldOffset(-1)] i32 x; }", "AN1082", "at -1");
        Refused("an export with an empty name", "[Export(\"\")] F() : i32 => 1;", "AN1055", "`[Export]`");
        Refused("a `static if` on what a field loop does not know", """
            public interface IDescribe<TSelf : IDescribe<TSelf>> { derive Describe() : str { str s = ""; static loop (field F f in TSelf) { static if (f.Name == s) s = s + nameof(f); } return s; } }
            public class P : IDescribe<P> { public: i32 x = 1; }
            """, "AN1424", "`static if`");
    }

    [Fact]
    public void A_stray_at_or_hash_is_one_diagnostic()
    {
        Refused("a stray `@`", "F() : i32 => 1 @ 2;", "AN0001");
        Refused("a stray `#`", "F() : i32 => 1 # 2;", "AN0001");
    }

    [Fact]
    public void A_float_in_another_radix_is_one_diagnostic()
    {
        Refused("a hexadecimal float", "F() : f64 => 0x1.5;", "AN0003", "decimal");
        Refused("a binary float", "F() : f64 => 0b1.1;", "AN0003", "decimal");
    }

    [Fact]
    public void A_side_on_a_conversion_is_one_diagnostic() =>
        Refused("`left` on a conversion", "public value M { public: i64 c; left op (i64)(M m) => m.c; }", "AN0025", "`left` and `right`");

    /// <summary>
    /// What another language writes (`function`, `let`, `for`, `while`, `foreach`) is said the way Antril writes it, once,
    /// and a `;` missing at the end of a line is said right after the line's last token, not on the next line.
    /// </summary>
    [Fact]
    public void Another_languages_forms_say_how_Antril_writes_them()
    {
        (string Source, string Code, string Says, string What)[] cases =
        [
            ("function F() { }", "AN0044", "Antril has no `function`", "`function`"),
            ("fn F() { }", "AN0044", "Antril has no `fn`", "`fn`"),
            ("def F() { }", "AN0044", "Antril has no `def`", "`def`"),
            ("F() { let x = 1; }", "AN0044", "`var x = 1;`", "`let`"),
            ("F() { let mut x: i32 = 1; }", "AN0044", "Antril has no `let`", "`let mut` with a type"),
            ("F() { for (i32 i = 0; i < 3; i++) { } }", "AN0044", "`loop (i32 i = 0..n)", "`for`"),
            ("F(i32[] a) { foreach (i32 x in a) { } }", "AN0044", "`loop (T item in items)", "`foreach`"),
            ("F() { while (true) { } }", "AN0044", "`loop (condition)", "`while`"),
        ];
        foreach (var (source, code, says, what) in cases)
        {
            var result = ProgramRun.Compile(source);
            string all = ProgramRun.Said(result);
            Check($"{code}: {what}", result.Diagnostics.Count == 1 && result.Diagnostics[0].Code == code && all.Contains(says, StringComparison.Ordinal), all);
        }
        // The messages say what was expected where, and what to write.
        foreach (var (source, code, says) in new[]
        {
            ("F() { i32 x = ; }", "AN0019", "expected an expression after `=`, found `;`"),
            ("F() { str s = \"open; }", "AN0004", "this string has no closing `\"` before the end of the line"),
            ("F() { i32 x = 12abc; }", "AN0003", "invalid number `12abc`: a number is digits and a suffix"),
            ("public static 42", "AN0014", "expected a declaration after `public static`, found `42`"),
            ("class C { public: i32 P { go; } }", "AN0015", "expected `get` or `set` in a property's braces (`{ get; set; }`), found `go`"),
            ("class C { 42 }", "AN0012", "expected a declaration (a function, a field, a type, a namespace), found `42`"),
        })
        {
            var result = ProgramRun.Compile(source);
            string all = ProgramRun.Said(result);
            Check($"{code}: {says}", result.Diagnostics.Any(d => d.Code == code && d.Message.Contains(says, StringComparison.Ordinal)), all);
        }
        var missing = ProgramRun.Compile("F()\n{\n    i32 x = 1\n    i32 y = 2;\n}");
        Check("a `;` missing at a line's end: said after that line's last token", missing.Diagnostics.Count == 1
            && missing.Diagnostics[0].Source.LineColumn(missing.Diagnostics[0].Span.Start) == (4, 14)
            && missing.Diagnostics[0].Message.Contains("after `1`", StringComparison.Ordinal), ProgramRun.Said(missing));
        // One mistake, one error: what the parser expected next at the same place is not said again, and what follows is read.
        string[] once = ["F() { Foo(1, ; i32 y = 2; }", "F() { i32 x = (1 + ; }\nG() { }", "class C { public: M( { } N() { } }", "F() { i32[] a = [1, 2; i32 y = 2; }", "F() { if (x > ) { } i32 y = 2; }"];
        foreach (string broken in once)
        {
            var result = ProgramRun.Compile(broken);
            Check($"one error for one mistake: {broken}", result.Diagnostics.Count == 1, ProgramRun.Said(result));
        }
        var two = ProgramRun.Compile("class C { public: i32 x = ; M() { } N() : i32 => 1 }\nH() { }");
        Check("two mistakes in a class, two errors (the members between them are read)", two.Diagnostics.Count == 2, ProgramRun.Said(two));
        var bare = ProgramRun.Compile("F()\n{\n    return\n}");
        Check("a `return` with nothing after it: only its `;` is missing", bare.Diagnostics.Count == 1 && bare.Diagnostics[0].Message.Contains("after `return`", StringComparison.Ordinal), ProgramRun.Said(bare));
    }
}
