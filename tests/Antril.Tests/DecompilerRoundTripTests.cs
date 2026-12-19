using Antril.Binding;
using Antril.Services;
using Antril.Syntax;
using Larva.Hir.Services;
using H = Larva.Hir;

namespace Antril.Tests;

/// <summary>
/// The decompiler on the constructs written seldom: statements (`using`, `delete`, `region`, `checked`, `yield`, a
/// guarded switch section), expressions (`?.`, `as`, `await`, `typeof`, ranges, borrows, `with`, `x!`, declared
/// operators, `this(…)` and `base(…)`, method groups) and patterns (relational, ranges, `var`, positional, property,
/// `and`). Each decompiled text must say the construct as a program writes it and compile again to the same text.
/// </summary>
public sealed class DecompilerRoundTripTests : CheckedTest
{
    private static readonly Lazy<H.HirAssembly> core = new(CoreLibrary.Read);

    /// <summary>
    /// <paramref name="program"/> compiled against System.Core, each of its <paramref name="types"/> decompiled (the first
    /// must say each of <paramref name="says"/>), those texts compiled again together and decompiled to the same texts.
    /// </summary>
    private void RoundTrip(string what, string program, string[] types, params string[] says)
    {
        var compiled = AntrilCompiler.Compile([new SourceText(program, "first.ant")], [core.Value], "first");
        Check($"{what}: the program compiles", compiled.Success, string.Join("; ", compiled.Diagnostics.Take(3)));
        if (!compiled.Success)
            return;
        var catalog = HirCatalog.Create(compiled.Assembly!, core.Value);
        string[] texts = [.. types.Select(t => AntrilView.Instance.Decompile(catalog.Find(t)!))];
        foreach (string said in says)
            Check($"{what}: the decompiled text says `{said}`", texts[0].Contains(said, StringComparison.Ordinal), texts[0]);
        var again = AntrilCompiler.Compile([.. texts.Select((t, i) => new SourceText(t, $"again{i}.ant"))], [core.Value], "again");
        Check($"{what}: the decompiled text compiles again", again.Success, string.Join("; ", again.Diagnostics.Take(3)) + "\n" + texts[0]);
        if (!again.Success)
            return;
        var catalogAgain = HirCatalog.Create(again.Assembly!, core.Value);
        for (int i = 0; i < types.Length; i++)
        {
            string twice = AntrilView.Instance.Decompile(catalogAgain.Find(types[i])!);
            // The first line names the assembly: the rest is the same.
            Check($"{what}: {types[i]} decompiles again to the same text", twice[twice.IndexOf('\n')..] == texts[i][texts[i].IndexOf('\n')..], twice);
        }
    }

    [Fact]
    public void A_null_pointer_is_written_null() => RoundTrip("null pointers", """
        public class Holder
        {
            void* kept = null;
            public:
                Empty() : bool
                {
                    u8* none = null;
                    unsafe { return none == null && kept == null && Which((i32*)null) == 2; }
                }
                static Which(u8* at) : i32 => 1;
                static Which(i32* at) : i32 => 2;
        }
        """, ["Holder"], "u8* none = null;", "Which((i32*)null)");

    [Fact]
    public void Type_arguments_a_call_needs_are_written() => RoundTrip("type arguments", """
        import System.Threading.Tasks;
        public class Work
        {
            func<i32>? then;
            public:
                One() : i32 => 1;
                Later() : Task<i32> => Task.Run<i32>(() => One());
                Now() : Task<i32> => Task<i32>.FromResult(2);
                Keep() { then = n => One(); }
        }
        """, ["Work"], "Task.Run<i32>(() => One())", "Task<i32>.FromResult(2)");

    [Fact]
    public void Overload_arguments_and_declared_shift_grouping_survive_printing()
    {
        RoundTrip("overload and shifts", """
            import System;
            public value Bits
            {
                public:
                    op <<(Bits x, i32 y) : Bits => x;
                    op +(Bits x, i32 y) : Bits => x;
            }
            public class Use
            {
                public:
                    static Which(any? x) : i32 => 1;
                    static Which(i32? x) : i32 => 2;
                    Value(i32? x) : i32 => Which((any?)x);
                    Checked(i32 x) : i32? => (any)x as i32;
                    Shift(Bits x, i32 a, i32 b) : Bits => (x << a) + b;
                    Add(Bits x, i32 a, i32 b) : Bits => x << (a + b);
            }
            """, ["Use", "Bits"], "Which((any?)x)", "(any)x as i32", "(x << a) + b", "x << a + b");
    }

    [Fact]
    public void Statements_written_seldom()
    {
        RoundTrip("statements", """
            import System;
            import System.Collections;
            into namespace Shop
            {
                public class Box { }
                public class S
                {
                    public:
                        Deletes() { Box b = new Box(); delete b; }
                        Regions() : i32 { i32 n = 0; region { n = 2; } return n; }
                        Checks(i32 x) : i32 { i32 n = x; checked { n = n + 1; } unchecked { n = n * 2; } return n; }
                        Guarded(i32 x, i32 y) : i32 { switch (x) { 1 when y > 0 => return 10; _ => return 0; } }
                        Steps() : i32 { i32 t = 0; loop (i32 i = 0; i < 4; i++) t += i; return t; }
                }
            }
            """, ["Shop.S", "Shop.Box"], "delete b;", "region", "checked", "unchecked", " when ");
    }

    [Fact]
    public void Expressions_written_seldom()
    {
        RoundTrip("expressions", """
            import System;
            import System.Collections;
            into namespace Shop
            {
                public record class Pt { public: i32 X; i32 Y; new(i32 x, i32 y) { X = x; Y = y; } }
                public class Node { public: Node? next; i32 v; i32 Len { get => v; } }
                public class Grid { public: i32[] cells = [1, 2, 3]; At(i32 i) : i32 => cells[i]; }
                public class Counter<T> { public: static i32 Total; }
                public record value Vec
                {
                public:
                    i32 X; i32 Y;
                    new(i32 x, i32 y) { X = x; Y = y; }
                    op <+>(Vec a, Vec b) : Vec precedence(PrecedenceLevel.Additive) => new Vec(a.X + b.X, a.Y + b.Y);
                    left op ~~(Vec a) : i32 => a.X * a.Y;
                }
                public class E
                {
                    public:
                        Conditional(Node? n) : i32? => n?.v;
                        ConditionalProperty(Node? n) : i32? => n?.Len;
                        As(any x) : Node? => x as Node;
                        AsValue(any x) : i32? => x as i32;
                        TypeName() : Type => typeof(Node);
                        Grids(Grid g) : i32 => g[1];
                        Dims(i32[,] a) : i32 => a.GetLength(1);
                        Statics() : i32 => Counter<i64>.Total;
                        Pre(i32 x) : i32 { i32 y = x; ++y; --y; return ++y; }
                        Forced(Node? n) : i32 => n!.v;
                        Joined(i32? n) : str => "n=" + n;
                        Moved(Pt p) : Pt => p with { X = 10 };
                        Ops(Vec a, Vec b) : i32 => ~~(a <+> b);
                        Checked(i32 x) : i32 => checked(x + 1) + unchecked(x * 2);
                        Group() : func<i32> : str => Show;
                        Show(i32 x) : str => x.ToString();
                        Lambda() : func<i32> : i32 => x => x + 1;
                }
            }
            """, ["Shop.E", "Shop.Pt", "Shop.Node", "Shop.Grid", "Shop.Counter", "Shop.Vec"], "?.v", " as Node", "typeof(Node)", "g[1]", ".GetLength(1)", "Counter<i64>.Total", "++y", "n!.v", "with { X = 10 }", "<+>", "checked(", "=> this.Show;");
    }

    [Fact]
    public void Constructors_that_call_each_other()
    {
        RoundTrip("constructors", """
            import System;
            into namespace Shop
            {
                public base class B { public: i32 n; new(i32 n) { this.n = n; } }
                public class D : B
                {
                    public:
                        new() : (1) { }
                        new(i32 n) : base(n) { }
                }
            }
            """, ["Shop.D", "Shop.B"], ": (1)", "base(n)");
    }

    [Fact]
    public void Patterns_of_every_kind()
    {
        RoundTrip("patterns", """
            import System;
            into namespace Shop
            {
                public record class Pt { public: i32 X; i32 Y; new(i32 x, i32 y) { X = x; Y = y; } }
                public class P
                {
                    public:
                        Relational(i32 x) : bool => x is > 3 and < 10;
                        Ranges(i32 x) : i32 => x switch { 0..10 => 1, 10..=20 => 2, _ => 3 };
                        Var(any x) : bool => x is var v && v is i32;
                        Positional(Pt p) : bool => p is (1, 2);
                        Property(Pt p) : bool => p is { X: 1, Y: > 0 };
                        Not(Pt? x) : bool => x is not null;
                }
            }
            """, ["Shop.P", "Shop.Pt"], "> 3 and < 10", "0..10", "10..=20", "var v", "(1, 2)", "{ X: 1, Y: > 0 }");
    }

    [Fact]
    public void Declarations_written_seldom()
    {
        RoundTrip("declarations", """
            import System;
            into namespace Shop
            {
                public class Tag : Attribute { public: new(Type t) { } }
                public class Marks : Attribute { public: new(str s) { } }
                public enum Small : u8 { A = 1, B = 200 }
                public class Holder<T : attribute, U : exception, V : new(i32), W : fixed(8)> { }
                public value Money
                {
                public:
                    i64 cents;
                    new(i64 c) { cents = c; }
                    op (i64)(Money m) => m.cents;
                    op <**>(Money a, Money b) : Money precedence(PrecedenceLevel.Multiplicative) associativity(Associativity.Right) => new Money(a.cents * b.cents);
                }
                public class D
                {
                    friendly:
                        Near() : i32 => 1;
                    inherited:
                        Kin() : i32 => 2;
                    file:
                        Here() : i32 => 3;
                    public:
                        [Tag(typeof(Money))] Typed() : i32 => 4;
                        [Marks("a\0b\u0001c")] Listed() : i32 => 5;
                        Ch() : u16 => 'q';
                        Tiny() : f64 => 9.999999999999999e22;
                        Huge() : f64 => 1.0e300;
                        Pow(Money a, Money b) : Money => a <**> b <**> a;
                }
            }
            """, ["Shop.D", "Shop.Money", "Shop.Tag", "Shop.Marks", "Shop.Small", "Shop.Holder"], "friendly:", "inherited:", "file:", "typeof(Money)", "\\0");
    }

    [Fact]
    public void An_assignment_through_a_reference_decompiles_as_written()
    {
        RoundTrip("references", """
            into namespace Shop
            {
                public class R { public: Swap(&mut i32 a) { a = 1; } Read(&i32 a) : i32 => a + 1; }
            }
            """, ["Shop.R"], "&mut i32 a", "a = 1;");
    }

    [Fact]
    public void A_function_with_yield_decompiles_to_one_that_compiles()
    {
        RoundTrip("yield", """
            import System;
            import System.Collections;
            into namespace Shop
            {
                public class S
                {
                    public:
                        Counts(i32 upTo) : Iterator<i32> { loop (i32 i = 0..upTo) { if (i > 5) yield break; yield i; } }
                        Each(List<i32> items) : i32 { i32 t = 0; loop (i32 x in items) t += x; return t; }
                }
            }
            """, ["Shop.S"], "yield break;", "yield i;", " in items)");
    }

    [Fact]
    public void An_async_function_decompiles_to_one_that_compiles()
    {
        RoundTrip("await", """
            import System;
            import System.Threading.Tasks;
            into namespace Shop
            {
                public class D { public: i32 n; async Later() : Task<i32> { await Task.Yield(); return n; } }
            }
            """, ["Shop.D"], "async ", "await ");
    }
}
