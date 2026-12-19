namespace Antril.Tests;

/// <summary>
/// Function bodies: a mistake inside a bigger expression or statement is that one mistake (the rest is not reported
/// again because of it), and the constructs written seldom (lambdas whose result is inferred, `?.` chains through calls,
/// function values in fields and properties, folded literal arithmetic, pointers on either side of `+`, values whose
/// methods change them) run as written.
/// </summary>
public sealed class BodyBindingTests : CheckedTest
{
    private void Prints(string what, string source, string expected)
    {
        string printed = ProgramRun.Prints(source);
        Check(what, printed == expected.Replace("\r\n", "\n"), printed);
    }

    /// <summary>Calls preserve pattern locals and infer types from the applicable overload and the expected result.</summary>
    [Fact]
    public void Calls_keep_inference_and_declarations_local_to_the_chosen_overload() => Prints("applicable calls", """
        class Node
        {
            public:
                Self() : Node => this;
                Make<T>() : T? => null;
                Test(bool value) : bool => value;
        }
        ext(Node n) { public: Test(i32 value) : bool => false; }
        Shift(Node? n) : i32? => n?.Self().Make();
        Pack(str tag) : i32 => 10;
        Pack(str tag, variadic str[] args) : i32 => 20;
        Pack(variadic i32[] args) : i32 => args.Length;
        Pick(i32 value, bool flags) : i32 => -1;
        Pick<T>(T value, T[] items) : i32 => items.Length;
        Make<T>(variadic T[] args) : T? => null;
        Main() : i32
        {
            Node n = new Node();
            any x = (any)1;
            Console.WriteLine(n.Test(x is i32 found));
            Console.WriteLine(Pack("x"));
            Console.WriteLine(Pack(1));
            Console.WriteLine(Pack(1, 2));
            Console.WriteLine(Pick("x", []));
            i32? result = Make();
            Console.WriteLine(result ?? (Shift(n) ?? 42));
            return 0;
        }
        """, "true\n10\n1\n2\n0\n42\n");

    /// <summary>A field or property that holds a function is called before a function outside the type with its name, as a method is.</summary>
    [Fact]
    public void A_type_s_own_function_values_come_before_functions_outside_it() => Prints("own function values", """
        Make() : i32 => 1;
        Twice(i32 n) : i32 => n + n;
        Size() : i32 => 3;
        class Maker
        {
            func<i32> : i32 Make;
            i32 Size = 7;
            func<i32> : i32 Twice { get => n => n * 20; }
            public:
                new() { Make = n => n * 10; }
                Run() : str => Make(4) + " " + Twice(2) + " " + Size();
        }
        Main() { Console.WriteLine(new Maker().Run() + " " + Make() + " " + Twice(2)); }
        """, "40 40 3 1 4\n");

    /// <summary>A function value that may be null, tested and bound by a pattern, is the function itself (not one held in an `any`).</summary>
    [Fact]
    public void A_function_that_may_be_null_is_bound_by_a_pattern() => Prints("nullable function values", """
        class Holder
        {
            public:
                func<i32>? Twice;
                func? Say;
                Run()
                {
                    if (Twice is func<i32> f)
                        f(21);
                    else
                        Console.WriteLine("none");
                    if (Say is func say)
                        say();
                }
        }
        Show(any? x) : str => x is func<i32> : i32 f ? "held " + f(4) : x is func ? "other" : "no";
        Main()
        {
            Holder h = new Holder();
            h.Run();
            func<i32> twice = n => Console.WriteLine(n * 2);
            h.Twice = twice;
            h.Say = () => Console.WriteLine("said");
            h.Run();
            func<i32> : i32 g = n => n + 1;
            func plain = () => { };
            Console.WriteLine(Show(g) + " " + Show(plain) + " " + Show(null));
        }
        """, "none\n42\nsaid\nheld 5 other no\n");

    [Fact]
    public void Variadic_calls_expand_an_array_or_null_when_it_is_only_applicable_as_an_element() =>
        Prints("whole array or one element", """
            Count(variadic i32[][] items) : i32 => items.Length;
            Nulls(variadic str?[] items) : i32 => items.Length;
            Main()
            {
                i32[] item = [1, 2];
                i32[][] whole = [[1], [2]];
                Console.WriteLine(Count(item));
                Console.WriteLine(Count(whole));
                Console.WriteLine(Nulls(null));
            }
            """, "1\n2\n1\n");

    [Fact]
    public void Exception_names_inherit_final_implementations_but_still_override_virtual_ones() =>
        Prints("exception name dispatch", """
            public base class NamedError : Exception
            {
                public: final override TypeName() : str => "custom";
            }
            public base class IntermediateError : NamedError { }
            public class LeafError : IntermediateError { }
            public class OrdinaryError : Exception { }
            Main()
            {
                Exception leaf = new LeafError();
                Exception ordinary = new OrdinaryError();
                Console.WriteLine(leaf.TypeName());
                Console.WriteLine(ordinary.TypeName());
            }
            """, "custom\nOrdinaryError\n");

    /// <summary>A mistake inside a construct: its diagnostic, and no other one.</summary>
    [Fact]
    public void A_mistake_inside_a_construct_is_reported_once()
    {
        (string Source, string Code, string Says, string What)[] cases =
        [
            ("F() { loop (i32 x in nope) { i32 y = x; } }", "AN2033", "`nope`", "a loop over an unknown collection"),
            ("public class C { } F() { loop (i32 x in new C()) { i32 y = x; } }", "AN2053", "`Iterator`", "a loop over an object with no iterator"),
            ("F() : i32? => nope?.Length;", "AN2033", "`nope`", "`?.` on an unknown name"),
            ("F() : i32 => nope[0];", "AN2033", "`nope`", "an index of an unknown name"),
            ("unsafe F(i32* p) : i32 => p[nope];", "AN2033", "`nope`", "a pointer's index that is unknown"),
            ("F() : str => nameof(Nope[]);", "AN1014", "`Nope`", "`nameof` of an unknown type"),
            ("F() : (i32, i32) => (1, nope);", "AN2033", "`nope`", "a tuple with an unknown item"),
            ("public base class B { public: virtual M(i32 x) : i32 => x; } public class D : B { public: override M(i32 x) : i32 => base.M(\"s\"); }", "AN2084", "expected `i32`, found `str`", "a base call with a wrong argument"),
            ("into namespace Util { Twice(i32 x) : i32 => x * 2; } F() : i32 => Util.Twice(\"s\");", "AN2084", "expected `i32`, found `str`", "a namespace's function with a wrong argument"),
            ("F() : i32 => nope(1, 2);", "AN2045", "`nope`", "a call of an unknown function with arguments"),
            ("F() : i32 => nope.M(1, 2);", "AN2033", "`nope`", "a method of an unknown receiver with arguments"),
            ("F(i32[,] a) : i32 => a.GetLength(nope);", "AN2033", "`nope`", "`GetLength` of an unknown dimension"),
            ("public interface I { M(i32 x) : i32; } F(I i) : i32 => i.M(\"s\");", "AN2084", "expected `i32`, found `str`", "an interface's method with a wrong argument"),
            ("public interface I { M(i32 x) : i32; } F<T : I>(T t) : i32 => t.M(\"s\");", "AN2084", "expected `i32`, found `str`", "a constraint's method with a wrong argument"),
            ("public class C { public: M(i32 x) : i32 => x; } F(C c) : i32 => c.M(\"s\");", "AN2084", "expected `i32`, found `str`", "a class's method with a wrong argument"),
            ("public interface I<T> { static Make(i32 x) : T; } F<T : I<T>>() : T => T.Make(\"s\");", "AN2084", "expected `i32`, found `str`", "a static method of a constraint with a wrong argument"),
            ("G<T>(T x) : T => x; F() : i32 => G<i32, i32>(1);", "AN2056", "`G` takes 1 type argument, not 2", "too many type arguments"),
            ("F() { any x = new Nope(1, 2); }", "AN1014", "`Nope`", "`new` of an unknown type with arguments"),
            ("F<T : new(i32)>() : T => new T(nope);", "AN2033", "`nope`", "`new T(…)` with an unknown argument"),
            ("F<T : new(i32)>() : T => new T(\"s\");", "AN2125", "`T : new(", "`new T(…)` with an argument no constraint takes"),
            ("public class C { public: new(i32 x) { } } F() : C => new C(\"s\");", "AN2084", "expected `i32`, found `str`", "a constructor with a wrong argument"),
            ("public value P { public: i32 x; } Add<T : op +(T, T) : T>(T a, T b) : T => a + b; F() : P => Add(new P(), new P());", "AN2154", "`P` has no `op +(P, P) : P`", "a type argument without the operator a constraint asks for"),
            ("public value P { public: i32 x; } public class Calc<T : op +(T, T) : T> { public: static Sum(T a, T b) : T => a + b; } F() : P => Calc<P>.Sum(new P(), new P());", "AN2154", "`P` has no `op +(P, P) : P`", "... written for a static member"),
            ("public value P { public: i32 x; } public class Calc<T : op +(T, T) : T> { } F(Calc<P> c) { }", "AN2154", "`P` has no `op +(P, P) : P`", "... written as a parameter's type"),
            ("F() : i32 => -nope;", "AN2033", "`nope`", "`-` of an unknown name"),
            ("F() : i32 { &i32 r = &(1 + 2); return 0; }", "AN2145", "borrows a place", "`&` of a value"),
            ("F() : i32 { &i32 r = &nope; return 0; }", "AN2033", "`nope`", "`&` of an unknown name"),
            ("F() : bool { bool b = true; b += true; return b; }", "AN2074", "`+=` works on numbers, not a `bool`", "`+=` on a bool"),
            ("F() : i32 => nope ?? 1;", "AN2033", "`nope`", "`??` after an unknown name"),
            ("F(i32? a) : i32 => a ?? nope;", "AN2033", "`nope`", "`??` before an unknown name"),
            ("public value V { public: i32 x; op <+>(V a, V b) : V precedence(PrecedenceLevel.Additive) => a; } F(V v) : V => v <+> nope;", "AN2033", "`nope`", "a declared operator with an unknown operand"),
            ("F() : i32 { any x = nope with { X = 1 }; return 0; }", "AN2033", "`nope`", "`with` on an unknown name"),
            ("F() : bool => nope is (1, 2);", "AN2033", "`nope`", "a positional pattern on an unknown name"),
            ("F(any x) : i32 => x switch { Nope n => 1, _ => 2 };", "AN1014", "`Nope`", "a type pattern of an unknown type"),
            ("unsafe F(i32* p) : i32* => p * 2;", "AN2122", "`*` on a pointer", "a pointer multiplied"),
            ("public value Counter { public: i32 n; Bump() { n++; } BumpTwice() { this.Bump(); } } public class Holder { public: readonly Counter c; } F(Holder h) { h.c.BumpTwice(); }",
                "AN2070", "`BumpTwice` changes the value", "a readonly value changed by its method through `this.`"),
            ("public value Counter { public: i32 n; Bump() { n++; } } public value Outer { public: Counter c; Inc() { c.Bump(); } } public class Holder { public: readonly Outer o; } F(Holder h) { h.o.Inc(); }",
                "AN2070", "`Inc` changes the value", "a readonly value changed through a value it holds"),
            ("public value Counter { public: i32 n; A() : i32 => B(); B() : i32 => A(); } public class Holder { public: readonly Counter c; } F(Holder h) : i32 => h.c.A();",
                "", "", "a readonly value's methods that call each other and change nothing"),
            ("public record value P { public: i32 x; } public class Holder { public: readonly P p; } F(Holder h) : str => h.p.ToString();",
                "", "", "a readonly record's ToString, which the compiler writes"),
        ];
        foreach (var (source, code, says, what) in cases)
        {
            var result = ProgramRun.Compile(source);
            string all = ProgramRun.Said(result);
            if (code.Length == 0)
                Check($"accepted: {what}", result.Success, all);
            else
                Check($"{code}: {what}", result.Diagnostics.Count == 1 && result.Diagnostics[0].Code == code && all.Contains(says, StringComparison.Ordinal), all);
        }
    }

    /// <summary>
    /// A name, a type or a member that is not found, and one that is a slip of the keyboard away: the error offers it
    /// ("did you mean"); a name nothing is close to gets no guess.
    /// </summary>
    [Fact]
    public void An_unknown_name_offers_the_one_it_probably_means()
    {
        (string Source, string Code, string Says, string What)[] cases =
        [
            ("F() : i32 { i32 total = 1; return totl; }", "AN2033", "unknown name `totl`: did you mean `total`?", "a local, a letter short"),
            ("F(i32 count) : i32 => cuont;", "AN2033", "did you mean `count`?", "a parameter, two letters swapped"),
            ("i32 total = 0; F() : i32 => Total;", "AN2033", "did you mean `total`?", "a namespace's field, in another case"),
            ("i32 total = 0; F() : i32 { return totla; }", "AN2033", "did you mean `total`?", "a namespace's field"),
            ("F() { Consle.WriteLine(1); }", "AN2033", "did you mean `Console`?", "a type of an imported namespace, used as a name"),
            ("F() { Lsit<i32> items = new List<i32>(); }", "AN1014", "unknown type `Lsit`: did you mean `List`?", "a type"),
            ("public class Box { public: i32 Count; } F(Box b) : i32 => b.Cuont;", "AN2039", "`Box` has no member `Cuont`: did you mean `Count`?", "a field"),
            ("public class Box { public: Grow() { } } F(Box b) { b.Grwo(); }", "AN2053", "`Box` has no method `Grwo`: did you mean `Grow`?", "a method"),
            ("Twice(i32 x) : i32 => x * 2; F() : i32 => Twcie(2);", "AN2045", "unknown function `Twcie`: did you mean `Twice`?", "a namespace's function"),
            ("F() : i32 { i32 total = 1; return zebra; }", "AN2033", "unknown name `zebra`", "nothing close: no guess"),
            ("F() : i32 { int x = 1; return x; }", "AN1014", "unknown type `int`: Antril writes `i32`", "another language's `int`"),
            ("F() : string => \"x\";", "AN1014", "unknown type `string`: Antril writes `str`", "another language's `string`"),
            ("Pick(i32 a, i32[] b) { } Pick(bool a, bool[] b) { } F() { Pick(\"x\", []); }", "AN2057", "no `Pick` takes (str, an empty array)", "an empty array is said as that, not `[]`"),
            ("G(i32 a, i32 b) { } F() { G(1); }", "AN2056", "`G` takes 2 arguments, not 1", "a real plural"),
            ("Pick(i32 a, str b) { } Pick(bool a, bool b) { } F() { Pick(\"x\", 1); }", "AN2057",
                "no `Pick` takes (str, i32): `Pick(i32 a, str b)`: argument 1 is a `str`, not a `i32`; `Pick(bool a, bool b)`: argument 1 is a `str`, not a `bool`", "overloads, each with the argument it does not take"),
            ("F() : i32 { return; }", "AN2008", "`return` needs a value here: this function returns a `i32`", "a bare return in a function with a result"),
            ("F() { return 1; }", "AN2009", "this function returns nothing: drop the value, or declare what it returns (`F() : T`)", "a value returned by a function without a result"),
            ("F() { i32 x = 1; delete x; }", "AN2012", "`delete` frees an object, not a `i32`", "delete of a number"),
            ("F(i32[] a) : i32 => a[\"x\"];", "AN2044", "an index is an integer, not a `str`", "an index that is a string"),
            ("F(bool b) : i32 { if (b) { return 1; } }", "AN2001", "the end of its body is reached without a `return`", "a path without return"),
        ];
        foreach (var (source, code, says, what) in cases)
        {
            var result = ProgramRun.Compile("import System.Collections;\n" + source);
            string all = ProgramRun.Said(result);
            bool guessed = all.Contains("did you mean", StringComparison.Ordinal);
            Check($"{code}: {what}", result.Diagnostics.Any(d => d.Code == code) && all.Contains(says, StringComparison.Ordinal)
                && (says.Contains("did you mean", StringComparison.Ordinal) || !guessed), all);
        }
        // A type that could not be worked out is never shown (`?`), nor taken for `i32`: what follows from it is not said again.
        foreach (var (source, what) in new[]
        {
            ("F() { List<Nope> items = new List<Nope>(); items.Add(1); }", "a list of an unknown type, then a call on it"),
            ("F() { Nope[] items = new Nope[2]; i32 n = items[0]; }", "an array of an unknown type, then an element of it"),
            ("F(Nope n) : i32 => n + 1;", "a parameter of an unknown type, in an operation"),
        })
        {
            var result = ProgramRun.Compile("import System.Collections;\n" + source);
            string all = ProgramRun.Said(result);
            Check($"only the unknown type is said: {what}", result.Diagnostics.All(d => d.Code == "AN1014") && !all.Contains("`?`", StringComparison.Ordinal)
                && !all.Contains('\u0001') && !all.Contains("could not be worked out", StringComparison.Ordinal), all);
        }
    }

    /// <summary>
    /// A syntax error in one file does not hide the other files' mistakes: they are checked in the same build (only the
    /// broken file's syntax errors are said about it, not what the parser had to guess).
    /// </summary>
    [Fact]
    public void A_file_without_syntax_errors_is_checked_beside_one_with_them()
    {
        var result = Antril.Binding.AntrilCompiler.Compile(
        [
            new Antril.Syntax.SourceText("into namespace App\n{\n    Broken() : i32 { return 1 }\n    Lost() : i32 => nothing;\n}\n", "broken.ant"),
            new Antril.Syntax.SourceText("into namespace App\n{\n    Main() : i32\n    {\n        str text = 5;\n        return Broken();\n    }\n}\n", "fine.ant"),
        ], "TwoFiles");
        string all = string.Join("\n", result.Diagnostics);
        Check("the syntax error of the broken file is reported", result.Diagnostics.Any(d => d.Source.Path == "broken.ant" && d.IsError), all);
        Check("the other file's type error is reported in the same build", result.Diagnostics.Any(d => d.Source.Path == "fine.ant" && d.IsError), all);
        Check("the broken file has only its syntax errors (no `unknown name` of what the parser guessed)",
            result.Diagnostics.Where(d => d.Source.Path == "broken.ant").All(d => d.Code.StartsWith("AN0", StringComparison.Ordinal)), all);
        Check("nothing is built", result.Assembly is null && !result.Success, all);
    }

    /// <summary>A generic type named alone in a pattern (`x is List`): one error asking for its arguments, not a failed build.</summary>
    [Fact]
    public void A_generic_type_named_alone_in_a_pattern_asks_for_its_arguments()
    {
        var result = ProgramRun.Compile("import System.Collections;\nF(any x) : bool => x is List;");
        Check("one error names the type and asks for its arguments", result.Diagnostics.Count == 1 && result.Diagnostics[0].Code == "AN1012"
            && result.Diagnostics[0].ToString().Contains("`List` takes 1 type argument", StringComparison.Ordinal), ProgramRun.Said(result));
    }

    [Fact]
    public void An_unknown_name_in_a_pattern_is_named()
    {
        var result = ProgramRun.Compile("F(any x) : bool => x is Nope;");
        Check("the unknown name is said", result.Diagnostics.Count == 1 && result.Diagnostics[0].ToString().Contains("`Nope`", StringComparison.Ordinal), ProgramRun.Said(result));
    }

    /// <summary>
    /// A type's name as the whole pattern (`x is str`, no name bound): tested as the type written, as `x is str s` is.
    /// It was the open `String&lt;T&gt;`, and the build failed with "T0 is not in scope".
    /// </summary>
    [Fact]
    public void A_type_tested_without_a_name_is_the_type_written() => Prints("is str without a name", """
        import System.Collections;
        Text(any? v) : i32 { if (v is str) return 1; return 0; }
        NotText(any? v) : bool => v is not str;
        Kind(any v) : str => v switch { str => "text", List<i32> => "list", _ => "other" };
        Main() : i32
        {
            Console.WriteLine(Text("xy"));
            Console.WriteLine(Text(null));
            Console.WriteLine(Text(new List<i32>()));
            Console.WriteLine(NotText(null));
            Console.WriteLine(Kind("a"));
            Console.WriteLine(Kind(new List<i32>()));
            Console.WriteLine(Kind(new List<str>()));
            return 0;
        }
        """, "1\n0\n0\ntrue\ntext\nlist\nother\n");

    /// <summary>
    /// An array of a nullable type in a pattern (`x is i32?[] n`): `?` before `[]` is the element's, not the conditional's,
    /// which it stays before anything else (`x is T ? [] : [1]`). It was "expected `:`, found `n`".
    /// </summary>
    [Fact]
    public void An_array_of_a_nullable_type_in_a_pattern() => Prints("is T?[] n", """
        Count(any v) : i32 { if (v is i32?[] n) return n.Length; return -1; }
        Empty(any v) : i32[] => v is i32 ? [] : [1, 2];
        Main() : i32
        {
            Console.WriteLine(Count(new i32?[3]));
            Console.WriteLine(Count("x"));
            Console.WriteLine(new i32?[1] is i32?[]);
            Console.WriteLine(Empty(1).Length);
            Console.WriteLine(Empty("x").Length);
            return 0;
        }
        """, "3\n-1\ntrue\n0\n2\n");

    /// <summary>An array literal where only some overloads take an array: typed by those (`GetMethod(name, [])` beside `GetMethod(name, flags)`).</summary>
    [Fact]
    public void An_array_literal_takes_the_type_of_the_overloads_that_take_arrays() => Prints("array literal and overloads", """
        import System.Reflection;
        Pick(str name, i32 flags) : str => "flags";
        Pick(str name, Type[] types) : str => "types " + types.Length;
        Maybe(i32 x, i32 flags) : str => "flags";
        Maybe(i32 x, str?[]? names) : str => "names " + names!.Length;
        Main() : i32
        {
            Console.WriteLine(Pick("a", []));
            Console.WriteLine(Pick("a", [typeof(i32)]));
            Console.WriteLine(Pick("a", 1));
            Console.WriteLine(Maybe(1, []));
            Console.WriteLine(Maybe(1, ["x", null]));
            MethodInfo? method = Type.Find("System.Console")!.GetMethod(nameof(System.Console.WriteLine), []);
            method!.Invoke(null, []);
            Console.WriteLine("done");
            return 0;
        }
        """, "types 0\ntypes 1\nflags\nnames 0\nnames 2\n\ndone\n");
    /// <summary>An operator a constraint asks for, met by one a type declares: in a call and through a type written.</summary>
    [Fact]
    public void An_operator_constraint_met_by_a_declared_operator() => Prints("op + of a type for `T : op +(T, T) : T`", """
        public value P { public: i32 x; new(i32 x) { this.x = x; } op +(P a, P b) : P => new P(a.x + b.x); }
        public class Calc<T : op +(T, T) : T> { public: static Sum(T a, T b) : T => a + b; }
        Add<T : op +(T, T) : T>(T a, T b) : T => a + b;
        Main() { Console.WriteLine(Add(new P(1), new P(2)).x); Console.WriteLine(Calc<P>.Sum(new P(3), new P(4)).x); }
        """, "3\n7\n");

    [Fact]
    public void Null_compared_with_null() => Prints("null == null", """
        Main() : i32 { bool n = null == null; Console.WriteLine(n); return 0; }
        """, "true\n");

    [Fact]
    public void Lambdas_whose_result_is_inferred_and_breaks_inside_blocks() => Prints("lambdas and loops", """
        Apply<T>(func<i32> : T f) : T => f(2);
        Main() : i32
        {
            Console.WriteLine(Apply((i32 x) => { if (x > 1) return x * 10; return 0; }));
            Console.WriteLine(Apply((i32 x) => { return x + 0.5; }));
            loop (i32 i = 0..5) { unsafe { if (i == 2) break; } }
            loop (i32 i = 0..5) { region { if (i == 3) break; } }
            Console.WriteLine("loops");
            return 0;
        }
        """, "20\n2.5\nloops\n");

    [Fact]
    public void Members_through_null_conditional_chains_and_function_values() => Prints("chains and function values", """
        public class Node { public: Node? next; i32 v; new(i32 v) { this.v = v; } Twice() : i32 => v * 2; Maker() : func<i32> : i32 => (i32 x) => x + v; }
        public class C { public: func<i32> : i32 f; new() { f = (i32 x) => x + 1; } func<i32> : i32 P { get => (i32 x) => x * 2; } }
        public enum Color { Red, Green }
        Main() : i32
        {
            Node a = new Node(1);
            a.next = new Node(5);
            Console.WriteLine(a?.next!.Twice());
            Node? none = null;
            Console.WriteLine(none?.next!.Twice() ?? -1);
            Node? some = a;
            Console.WriteLine(some?.Maker()(10) ?? -1);
            Console.WriteLine(some?.next!.v ?? -1);
            str s = "abc";
            Console.WriteLine(s?.Length);
            Console.WriteLine(new C().f(41) + new C().P(21));
            Console.WriteLine(Color.Green.ToString());
            Console.WriteLine(nameof(i32*) + nameof(Node[]?));
            return 0;
        }
        """, "10\n-1\n11\n5\n3\n84\nGreen\nInt32*Node[]?\n");

    [Fact]
    public void Literal_arithmetic_is_folded_in_the_type_wanted() => Prints("literals folded", """
        Main() : i32
        {
            u8 a = 7 / 2;
            u8 b = 7 % 4;
            u8 c = 6 & 3;
            u8 d = 6 | 1;
            u8 e = 6 ^ 3;
            u8 f = 1 << 3;
            u8 g = 64 >> 2;
            Console.WriteLine($"{a} {b} {c} {d} {e} {f} {g}");
            f32 h = 0.1;
            Console.WriteLine(h);
            return 0;
        }
        """, "3 3 2 7 5 8 16\n0.1\n");

    [Fact]
    public void A_number_plus_a_pointer_and_null_compared_with_one() => Prints("pointers", """
        import System.Runtime.InteropServices;
        Main() : i32
        {
            unsafe
            {
                i32* p = (i32*)Marshal.AllocHGlobal(3 * 4);
                *p = 10;
                i32* q = 1 + p;
                *q = 20;
                Console.WriteLine(*q);
                Console.WriteLine(null == p);
                Console.WriteLine(q - p);
                Marshal.FreeHGlobal(p);
            }
            return 0;
        }
        """, "20\nfalse\n1\n");

    [Fact]
    public void A_value_s_methods_that_change_it() => Prints("values changed by their methods", """
        public value Counter
        {
        public:
            i32 n;
            i32[] cells;
            new() { n = 0; cells = [0, 0]; }
            Bump() { n++; }
            BumpTwice() { this.Bump(); Bump(); }
            SetCell() { cells[0] = 5; }
            Reset() { this = new Counter(); }
            Read() : i32 => n;
        }
        public value Outer { public: Counter c; new() { c = new Counter(); } Inc() { c.Bump(); } }
        Main() : i32
        {
            Counter k = new Counter();
            k.BumpTwice();
            k.SetCell();
            Console.WriteLine(k.Read());
            Outer o = new Outer();
            o.Inc();
            Console.WriteLine(o.c.n);
            k.Reset();
            Console.WriteLine(k.n);
            return 0;
        }
        """, "2\n1\n0\n");
}
