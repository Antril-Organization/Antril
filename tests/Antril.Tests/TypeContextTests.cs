using System.Text;

namespace Antril.Tests;

/// <summary>
/// Every kind of type in every place a program can put one (a field, a static, a lambda, an iterator, a task, an any,
/// an array, a base class, …), written with the type and through a type parameter: each program that compiles builds and
/// prints what it should on the native back ends and WebAssembly. What fails here is a compiler error a user would meet
/// in a program that is right.
/// </summary>
public sealed class TypeContextTests : CheckedTest
{
    /// <summary>A type, two of its values, and the text of one called <c>x</c>.</summary>
    public sealed record Sample(string Type, string A, string B, string Shown);

    /// <summary>
    /// What is done with two values <c>a</c> and <c>b</c> (<c>n</c> is 1, <c>show</c> gives a value's text) and which are
    /// shown. <c>$T</c> is the type, <c>$P</c> the type parameters (or nothing) and <c>$N</c> the case's number.
    /// </summary>
    public sealed record Use(string Name, string Body, string Shows, string Declared = "");

    private const string Declared = """
        import System;
        import System.Collections;
        import System.Threading;
        import System.Threading.Tasks;
        public enum Level : u8 { Low, Mid, High }
        public interface INamed { Name() : str; }
        public class Thing : INamed { public: i32 Id; new(i32 Id); Name() : str => "thing" + Id; }
        public class Other : INamed { public: Name() : str => "other"; }
        public value Mix { public: u8 A; str S; f64 F; new(u8 A, str S, f64 F); }
        public value Duo<K, V> { public: K First; V Second; new(K First, V Second); }
        NList(i32 n) : List<Mix?> { List<Mix?> l = new List<Mix?>(); loop (i32 i = 0..n) l.Add(n == 1 ? new Mix(1, "z", 0.5) : null); return l; }
        """;

    private static readonly Dictionary<string, Sample> Samples = new()
    {
        ["a nullable number"] = new("i32?", "5", "null", @"x is i32 q ? """" + q : ""null"""),
        ["a value with a text"] = new("Mix", """new Mix(1, "m", 2.5)""", """new Mix(2, "n", 0.5)""", "x.A + x.S + x.F"),
        ["a nullable value"] = new("Mix?", """new Mix(1, "m", 2.5)""", "null", @"x is Mix q ? q.S : ""null"""),
        ["a generic value"] = new("Duo<i32, str>", """new Duo<i32, str>(1, "d")""", """new Duo<i32, str>(2, "e")""", "x.First + x.Second"),
        ["an interface"] = new("INamed", "new Thing(6)", "new Other()", "x.Name()"),
        ["a generic of a nullable"] = new("Duo<i32?, Level>?", "new Duo<i32?, Level>(5, Level.Mid)", "null", @"x is null ? ""null"" : ""v"""),
        ["a list of nullable values"] = new("List<Mix?>", "NList(1)", "NList(2)", @""""" + x.Count + (x[0] is Mix q ? q.S : ""null"")"),
    };

    private static readonly Use[] Uses =
    [
        new("local", "$T x = a; x = b; $T y = x; return show(y) + show(a);", "BA"),
        new("cond", "$T x = n > 0 ? a : b; $T y = n < 0 ? a : b; return show(x) + show(y);", "AB"),
        new("switch", "$T x = n switch { 1 => a, _ => b }; return show(x) + show(n switch { 2 => a, _ => b });", "AB"),
        new("lambda", "func : $T f = () => a; func<$T> g = v => { a = v; }; g(b); return show(f());", "B"),
        new("lambda2", "func<$T> : func : $T f = v => () => v; return show(f(a)()) + show(f(b)());", "AB"),
        new("looplam", "List<func : $T> all = new List<func : $T>(); loop (i32 i = 0..3) { $T each = i == 1 ? b : a; all.Add(() => each); } return show(all[0]()) + show(all[1]()) + show(all[2]());", "ABA"),
        new("array", "$T[] all = [a, b, a]; all[0] = all[1]; return show(all[0]) + show(all[2]);", "BA"),
        new("loop", """str s = ""; loop ($T v in [b, a]) s = s + show(v); return s;""", "BA"),
        new("list", """List<$T> l = new List<$T>(); l.Add(a); l.Add(b); l[0] = l[1]; l.Insert(0, a); str s = ""; loop ($T v in l) s = s + show(v); return s;""", "ABB"),
        new("dict", """Dictionary<str, $T> d = new Dictionary<str, $T>(); d.Set("x", a); d.Set("y", b); d["x"] = b; return show(d["x"]) + show(d.Get("y"));""", "BB"),
        new("queue", "Queue<$T> q = new Queue<$T>(); q.Enqueue(a); q.Enqueue(b); Stack<$T> s = new Stack<$T>(); s.Push(q.Dequeue()); s.Push(q.Dequeue()); return show(s.Pop()) + show(s.Pop());", "BA"),
        new("nullable", """$T? x = a; $T? y = null; str s = ""; if (x is $T v) s = show(v); if (y is $T w) s = s + show(w); return s + show(y ?? b);""", "AB"),
        new("tuple", "($T, i32) t = (a, 1); (i32, ($T, $T)) u = (2, (b, a)); t.Item1 = b; return show(t.Item1) + show(u.Item2.Item2);", "BA"),
        new("class", "H$N$P h = new H$N$P(a); h.V = b; h.W = a; h.Put(h.W); return show(h.V) + show(h.Prop);", "AA", "class H$N$P { public: $T V; $T? W; new($T v) { V = v; } Put($T? v) { if (v is $T x) V = x; } $T Prop { get => V; set => V = value; } }"),
        new("auto", "H$N$P h = new H$N$P(a); h.V = b; return show(h.V);", "B", "class H$N$P { public: $T V { get; set; } new($T v) { V = v; } }"),
        new("value", """V$N$P h = new V$N$P(a, 3); V$N$P k = h; k.A = b; return show(h.A) + show(k.A) + (h.N == 3 ? "" : "?");""", "AB", "value V$N$P { public: u8 Z; $T A; i32 N; new($T a, i32 n) { A = a; N = n; } }"),
        new("record", "R$N$P h = new R$N$P(a, 3); R$N$P k = h with { A = b }; return show(h.A) + show(k.A);", "AB", "record class R$N$P { public: $T A; i32 N; new($T A, i32 N); }"),
        new("static", "S$N$P.V = a; S$N$P.V = b; return show(S$N$P.V ?? a);", "B", "static class S$N$P { public: $T? V; }"),
        new("virtual", "B$N$P h = n == 1 ? new D$N$P() : new C$N$P(); B$N$P k = new C$N$P(); return show(h.Pick(a, b)) + show(k.Pick(a, b));", "BA", "base class B$N$P { public: virtual Pick($T x, $T y) : $T => x; }\nclass D$N$P : B$N$P { public: override Pick($T x, $T y) : $T => y; }\nclass C$N$P : B$N$P { public: $T? Z; }"),
        new("iface", "I$N$P h = new K$N$P(); return show(h.Pick(a, b));", "B", "interface I$N$P { Pick($T x, $T y) : $T; }\nclass K$N$P : I$N$P { public: Pick($T x, $T y) : $T => y; }"),
        new("iter", """str s = ""; loop ($T v in It$N$P(a, b)) s = s + show(v); return s;""", "ABA", "It$N$P($T x, $T y) : Iterator<$T> { $T keep = x; yield keep; try { yield y; } finally { y = x; } yield y; }"),
        new("async", "return show(As$N$P(a, b).Result);", "B", "async As$N$P($T x, $T y) : Task<$T> { $T keep = x; await Task.Yield(); keep = y; $T other = await Task<$T>.FromResult(keep); await Task.Yield(); return other; }"),
        new("asynctry", "return show(At$N$P(a, b).Result);", "B", """async At$N$P($T x, $T y) : Task<$T> { $T keep = x; try { await Task.Yield(); throw new InvalidOperationException("e"); } catch (InvalidOperationException e) { keep = y; } finally { await Task.Yield(); } return keep; }"""),
        new("try", """$T x = a; try { x = b; if (n > 0) throw new InvalidOperationException("e"); x = a; } catch (InvalidOperationException e) { return show(x) + show(a); } finally { x = a; } return "no";""", "BA"),
        new("tryret", "return show(Tr$N$P(a, b, 1));", "A", "Tr$N$P($T x, $T y, i32 n) : $T { try { if (n > 0) return x; } finally { x = y; } return y; }"),
        new("throw", "try { throw new E$N$PException(b); } catch (E$N$PException e) { return show(e.V); }", "B", """exception E$N$P { public: $T V; new($T v) : base("m") { V = v; } }"""),
        new("boxed", """any x = a; any y = b; return (x is $T v ? show(v) : "no") + (y is $T w ? show(w) : "no");""", "AB"),
        new("cast", "any x = a; $T y = ($T)x; return show(y);", "A"),
        new("variadic", "return Va$N$P(show, a, b, a);", "ABA", """Va$N$P(func<$T> : str show, variadic $T[] all) : str { str s = ""; loop ($T v in all) s = s + show(v); return s; }"""),
        new("group", "func<$T> : $T f = Id$N; return show(f(a));", "A", "Id$N$P($T x) : $T => x;"),
        new("seq", "List<$T> l = Ls$N$P(a, b).Where(v => n > 0).Select(v => v).ToList(); return show(l[0]) + show(l[1]);", "AB", "Ls$N$P($T x, $T y) : List<$T> { List<$T> l = new List<$T>(); l.Add(x); l.Add(y); return l; }"),
        new("extarr", "$T[][] all = [[a], [b, a]]; return show(all[1][0]) + show(all[1][1]);", "BA"),
        new("grid", "$T?[,] g = new $T?[2, 2]; g[1, 0] = a; g[0, 1] = b; return show(g[1, 0] ?? b);", "A"),
        new("inherit", "D$N$P h = new D$N$P(a); return show(h.V) + show(h.Get());", "AA", "base class B$N<Q> { public: Q V; new(Q v) { V = v; } virtual Get() : Q => V; }\nclass D$N$P : B$N<$T> { public: new($T v) : base(v) { } override Get() : $T => base.Get(); }"),
        new("locfn", "func<bool> : $T Pick = first => first ? a : b; return show(Pick(true)) + show(Pick(false));", "AB"),
        new("lock", "A$N$P h = new A$N$P(); h.X = a; h.X = b; $T? r = h.X; return show(r ?? a);", "B", "class A$N$P { Mutex m = new Mutex(); $T? x; public: $T? X { get { m.Lock(); try { return x; } finally { m.Unlock(); } } set { m.Lock(); try { x = value; } finally { m.Unlock(); } } } }"),
        new("pattern", """return (a, n) switch { (var v, 1) => show(v), (var w, _) => show(w) + "no" };""", "A"),
        new("decon", """if ((a, b) is (var x, var y)) return show(y) + show(x); return "no";""", "BA"),
        new("itlam", """func : Iterator<$T> f = () => Il$N$P(a); str s = ""; loop ($T v in f()) { func : $T g = () => v; s = s + show(g()); } return s;""", "AA", "Il$N$P($T x) : Iterator<$T> { $T z = x; loop (i32 i = 0..2) { func : $T q = () => z; yield q(); } }"),
        new("gasync", "return show(Ga$N<$T, i32>(a, 4, b).Result.Item1);", "A", "async Ga$N<Q, R>(Q x, R y, Q z) : Task<(Q, R)> { (Q, R) t = (x, y); await Task.Yield(); func : Q f = () => t.Item1; await Task.Yield(); return (f(), t.Item2); }"),
    ];

    public static TheoryData<string> Kinds => [.. Samples.Keys];

    [Theory, MemberData(nameof(Kinds))]
    public void A_type_works_wherever_it_is_written(string kind)
    {
        var sample = Samples[kind];
        // What is nullable already has no `?` of its own, and a nullable is tested as what it holds.
        bool nullable = sample.Type.EndsWith('?');
        var uses = Uses.Where(u => !(nullable && u.Name is "nullable" or "class" or "static" or "grid" or "lock" or "boxed" or "cast"))
            .Where(u => !(kind == "a list of nullable values" && u.Name is "nullable" or "class" or "boxed")).ToList();
        var (source, expected) = Program(sample, uses);
        BuildAndRun(source, expected, []);
    }

    /// <summary>One function per use and form, so a failure says which; Main calls them all.</summary>
    private static (string Source, string Expected) Program(Sample sample, List<Use> uses)
    {
        var source = new StringBuilder(Declared).AppendLine();
        var main = new StringBuilder();
        var expected = new StringBuilder();
        int number = 0;
        foreach (var use in uses)
        {
            foreach (bool generic in new[] { false, true })
            {
                // An `any` is tested for what a type is, not for a type parameter; a record's fields need ToString() and Hash().
                if (generic && use.Name == "boxed" || !generic && use.Name == "record" && sample.Type != "i32?")
                    continue;
                string type = generic ? "T" : sample.Type, parameters = generic ? "<T>" : "", name = $"{use.Name}{(generic ? "<T>" : "")}";
                string In(string text) => (type.EndsWith('?') ? text.Replace("$T?", type) : text)
                    .Replace("E$N$PException", $"E{number}Exception{parameters}").Replace("$N", $"{number}").Replace("$P", parameters).Replace("$T", type);
                source.AppendLine(In(use.Declared));
                source.AppendLine($"F{number}{parameters}({type} a, {type} b, func<{type}> : str show, i32 n) : str {{ {In(use.Body)} }}");
                source.AppendLine($"Go{number}() {{ func<{sample.Type}> : str show = x => {sample.Shown}; str got = F{number}{(generic ? $"<{sample.Type}>" : "")}({sample.A}, {sample.B}, show, 1); "
                    + $"str want = {string.Join(" + ", use.Shows.Select(s => $"show({(s == 'A' ? sample.A : sample.B)})"))}; Console.WriteLine(\"{name} \" + (got == want ? \"ok\" : got + \" not \" + want)); }}");
                main.AppendLine($"\tGo{number}();");
                expected.Append($"{name} ok\n");
                number++;
            }
        }
        return (source.Append("Main()\n{\n").Append(main).Append("}\n").ToString(), expected.ToString().TrimEnd());
    }


    /// <summary>
    /// A static of a value that holds objects, with reference counting: what the static holds is counted once, when it is
    /// read and when it is replaced (each object is freed when its last owner goes, not before, and the one the static
    /// keeps is never freed).
    /// </summary>
    private const string Counted = """
        import System;
        class Res { public: i32 Id; new(i32 Id); destroy() { Console.WriteLine("free " + Id); } }
        value In { public: Res R; i32 N; new(Res R, i32 N); }
        value Mix { public: u8 A; In I; str S; new(u8 A, In I, str S); }
        static class S { public: Mix V = new Mix(1, new In(new Res(1), 1), "a"); }
        Make(i32 n) : Mix => new Mix(2, new In(new Res(n), n), "s" + n);
        Read() : i32 { Mix m = S.V; Mix k = m; return k.I.R.Id + S.V.I.N; }
        Put(i32 n) { S.V = Make(n); }
        Text() : str => S.V.S + " " + Read();
        Main()
        {
            Console.WriteLine(Read());
            loop (i32 i = 2..4) { Put(i); Console.WriteLine(Text()); }
            Mix got = S.V = Make(9);
            S.V = S.V;
            S.V = Make(10);
            Console.WriteLine("kept " + got.I.R.Id + Text());
        }
        """;

    private const string CountedPrints = "2\nfree 1\ns2 4\nfree 2\ns3 6\nfree 3\nkept 9s10 20\nfree 9";

    [Fact]
    public void A_static_value_that_holds_objects_counts_them()
    {
        BuildAndRun(Counted, CountedPrints, ["gc: refcount"]);

        string traced = ProgramRun.Prints(Counted["import System;\n".Length..]);
        Check("the VM, traced: the same values", string.Join('\n', traced.Split('\n').Where(l => !l.StartsWith("free", StringComparison.Ordinal))).TrimEnd() == "2\ns2 4\ns3 6\nkept 9s10 20", traced);
    }

    /// <summary>A static and an array of nullable values that hold objects start as null.</summary>
    [Fact]
    public void Statics_and_arrays_of_nullable_values_start_as_null()
    {
        const string source = """
            import System;
            value Mix { public: i32 A; str S; new(i32 A, str S); }
            value Half { public: i32? N; (i32, str) T; }
            static class S { public: Mix? V; (i32, str)? T; Half H; }
            Main()
            {
                Console.WriteLine(S.V is Mix m ? m.S : "none");
                S.V = new Mix(1, "x");
                Console.WriteLine(S.V is Mix q ? q.S : "none");
                Mix?[] all = new Mix?[2];
                all[1] = new Mix(2, "y");
                Console.WriteLine((all[0] is null) + " " + (all[1] is Mix w ? w.S : "none"));
                Console.WriteLine(S.T is null);
                Half h = new Half();
                h.N = 5;
                h.T = (6, "t");
                S.H = h;
                Console.WriteLine((S.H.N ?? 0) + S.H.T.Item2);
            }
            """;
        const string expected = "none\nx\ntrue y\ntrue\n5t";
        BuildAndRun(source, expected, []);
        string vm = ProgramRun.Prints(source["import System;\n".Length..]);
        Check("the VM", vm.TrimEnd() == expected, vm);
    }

    /// <summary>
    /// A value that may be missing against a pattern: missing, it matches null only; else what it holds is matched (with
    /// the type named or not).
    /// </summary>
    [Fact]
    public void Patterns_match_what_a_nullable_value_holds()
    {
        const string source = """
            import System;
            value Pt { public: i32 X; i32? Y; new(i32 X, i32? Y); }
            value Held { public: str S; Pt? P; new(str S, Pt? P); }
            record value Rv { public: i32 A; str B; new(i32 A, str B); }
            class Box { public: Pt? P; i32? N; Kind? K; }
            enum Kind { One, Two }
            T1(Pt? n) : str => n switch { null => "null", Pt { X: 5 } => "five", { X: > 1 and < 4 } => "few", Pt q => "x" + q.X };
            T2(i32? z) : str => z switch { null => "none", 4 => "four", 5 or 6 => "some", 7..9 => "range", _ => "other" };
            T3(Rv? r) : str => r switch { Rv(3, var b) => b, Rv(_, "q") => "Q", null => "nil", _ => "else" };
            T4(Held? h) : str => h is Held { P: Pt { Y: 2 }, S: var s } ? s : "no";
            T5(Box b) : str => b switch { { P: { X: 1 }, N: 2 } => "both", { K: Kind.Two } => "two", { N: not null } => "n", _ => "-" };
            T6(bool? b) : str => b switch { true => "t", false => "f", null => "n" };
            T7(u16? c) : str => c switch { 'a' => "a", _ => "?" };
            Main() {
                Console.WriteLine(T1(null) + T1(new Pt(5, 1)) + T1(new Pt(2, 1)) + T1(new Pt(9, 1)));
                Console.WriteLine(T2(null) + T2(4) + T2(6) + T2(8) + T2(1));
                Console.WriteLine(T3(null) + T3(new Rv(3, "z")) + T3(new Rv(1, "q")) + T3(new Rv(1, "w")));
                Console.WriteLine(T4(null) + T4(new Held("s", null)) + T4(new Held("s", new Pt(1, 2))) + T4(new Held("s", new Pt(1, null))));
                Box a = new Box(); Console.WriteLine(T5(a)); a.N = 2; Console.WriteLine(T5(a)); a.P = new Pt(1, null); Console.WriteLine(T5(a)); a.N = null; a.K = Kind.Two; Console.WriteLine(T5(a));
                Console.WriteLine(T6(true) + T6(false) + T6(null));
                Console.WriteLine(T7('a') + T7(null));
            }
            """;
        const string expected = "nullfivefewx9\nnonefoursomerangeother\nnilzQelse\nnonosno\n-\nn\nboth\ntwo\ntfn\na?";
        BuildAndRun(source, expected, []);
        string vm = ProgramRun.Prints(source["import System;\n".Length..]);
        Check("the VM", vm.ReplaceLineEndings("\n").TrimEnd() == expected, vm);
    }

    /// <summary>An interface's value goes to an any and back through a type parameter; a null or another kind of object does not.</summary>
    [Fact]
    public void An_interface_goes_through_an_any_in_generic_code()
    {
        const string source = """
            import System;
            interface INamed { Name() : str; }
            class Thing : INamed { public: Name() : str => "thing"; }
            value Dot : INamed { public: Name() : str => "dot"; }
            Boxed<T>(T x) : any => x;
            Back<T>(any x) : T => (T)x;
            Main()
            {
                INamed named = new Thing();
                Console.WriteLine(Back<INamed>(Boxed<INamed>(named)).Name() + " " + Back<INamed>(new Dot()).Name());
                Console.WriteLine(Boxed<INamed>(named) is Thing t ? t.Name() : "lost");
            }
            """;
        const string expected = "thing dot\nthing";
        BuildAndRun(source, expected, []);
        string vm = ProgramRun.Prints(source["import System;\n".Length..]);
        Check("the VM", vm.TrimEnd() == expected, vm);
    }

    private void BuildAndRun(string source, string expected, string[] build)
    {
        foreach (var (name, output) in LarvaPrograms.Run(source, build))
        {
            string shown = output.ReplaceLineEndings("\n").TrimEnd();
            string wrong = string.Join('\n', shown.Split('\n').Where(l => !l.EndsWith(" ok", StringComparison.Ordinal)).Take(12));
            Check($"{name}: prints what it should", shown == expected, wrong.Length > 0 ? wrong : shown);
        }
    }
}
