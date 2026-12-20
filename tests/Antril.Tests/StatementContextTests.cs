using System.Text;
using System.Text.RegularExpressions;

namespace Antril.Tests;

/// <summary>
/// Every statement, and the expressions with an order or a state of their own, in every place code can go: a function, a
/// lambda, an iterator, an async function (pausing in the middle of each), a constructor, a setter, a <c>finally</c>, a
/// thread, a generic class… Each does the same wherever it is, on the native back ends and WebAssembly.
/// </summary>
public sealed class StatementContextTests : CheckedTest
{
    /// <summary>
    /// The statements, with <c>n</c> = 5 and <c>o</c> the log, and what they log. <c>$W</c> is a pause there (or nothing),
    /// <c>$R</c> leaves the function, and <c>$V(x)</c> is x logged and read through a pause.
    /// </summary>
    private static readonly (string Name, string Code, string Logs)[] Statements =
    [
        ("if", "if (n > 2) { $W o.Add(1); } else if (n == 1) o.Add(2); else { $W o.Add(3); }", "1"),
        ("range loop", "loop (i32 i = 0..3) { $W if (i == 1) continue; o.Add(i); }", "0 2"),
        ("counted loop", "loop (i32 i = 0; i < 9; i += 2) { if (i == 6) break; $W o.Add(i); }", "0 2 4"),
        ("endless loop", "loop (i32 i = 4) { if (i > 6) break; $W o.Add(i); }", "4 5 6"),
        ("while loop", "loop (n < 40) { n *= 3; $W o.Add(n); }", "15 45"),
        ("do loop", "do { n -= 3; $W o.Add(n); } loop (n > 0);", "2 -1"),
        ("loop over an array", """loop (str s in ["a", "b"]) { $W o.Add(s); }""", "a b"),
        ("loop over a list", "List<Big> l = new List<Big>(); l.Add(Mk(1)); $W l.Add(Mk(2)); loop (Big b in l) { $W o.Add(b.C); }", "b1 b2"),
        ("loop over an iterator", "loop (i32 q in Seq(3)) { $W o.Add(q); }", "0 1 2"),
        ("loop over a dictionary", """Dictionary<str, Big> d = new Dictionary<str, Big>(); d.Set("k", Mk(3)); loop (KeyValuePair<str, Big> e in d) { $W o.Add(e.Key + e.Value.C); }""", "kb3"),
        ("nested loops", "loop (i32 i = 0..3) loop (i32 j = 0..3) { if (j > i) break; $W o.Add(i * 10 + j); }", "0 10 11 20 21 22"),
        ("switch", """switch (n) { 1 => { $W o.Add("one"); } 5 => { o.Add("five"); $W o.Add(n); } _ => o.Add("else"); }""", "five 5"),
        ("switch on text", """switch ("x" + n) { "x1" => o.Add(1); "x5" => { $W o.Add(5); } _ => { } }""", "5"),
        ("switch expression", """str w = Kind.Two switch { Kind.One => "1", Kind.Two => "2", _ => "3" }; $W o.Add(w);""", "2"),
        ("switch in a loop", "loop (i32 i = 0..4) { switch (i) { 1 => continue; 3 => break; _ => { $W } } o.Add(i); }", "0 2 3"),
        ("catch", "try { $W o.Add(Fail(n)); } catch (InvalidOperationException e) { o.Add(e.Message); }", "f5"),
        ("finally in a try", """try { try { $W Fail(1); } finally { o.Add("f"); } } catch (Exception e) { o.Add(e.Message); }""", "f f1"),
        ("finally in a loop", """loop (i32 i = 0..3) { try { if (i == 1) continue; $W o.Add(i); if (i == 2) break; } finally { o.Add("f" + i); } }""", "0 f0 f1 2 f2"),
        ("catches in order", """try { $W Fail(0); } catch (KeyNotFoundException) { o.Add("k"); } catch { o.Add("any"); } finally { o.Add("end"); }""", "end"),
        ("rethrow", """try { try { $W Fail(2); } catch (InvalidOperationException e) { o.Add("in"); throw; } } catch (Exception e) { o.Add("out" + e.Message); }""", "in outf2"),
        ("throw", """try { if (n > 0) { $W throw new InvalidOperationException("t" + n); } o.Add("no"); } catch (InvalidOperationException e) { o.Add(e.Message); }""", "t5"),
        ("checked", """try { checked { i32 m = Int32.MaxValue; $W m += n; o.Add(m); } } catch (OverflowException) { o.Add("over"); }""", "over"),
        ("unchecked", "unchecked { i32 m = Int32.MaxValue; m += n; $W o.Add(m); }", "-2147483644"),
        ("unsafe", "unsafe { i32 v = 3; i32* p = &v; *p = *p + n; o.Add(v); }", "8"),
        ("lambda", "func<i32> : i32 f = q => q + n; $W n += 1; o.Add(f(10));", "16"),
        ("lambda that writes", "i32 t = 0; func<i32> add = q => { t += q; }; $W add(3); $W add(n); o.Add(t);", "8"),
        ("lambdas of a loop", "List<func : i32> fs = new List<func : i32>(); loop (i32 i = 0..3) { i32 k = i * n; fs.Add(() => k++); } $W o.Add(fs[1]() + fs[1]() + fs[2]());", "21"),
        ("null operators", """Node? a = null; $W o.Add(a?.V ?? 7); a = new Node(3); a!.Next = new Node(4); $W o.Add(a!.Next?.Name ?? "z"); o.Add(a!.Next!.V);""", "7 n4 4"),
        ("properties and indexers", """Node a = new Node(3); a.Name = "four"; $W a.Name = a.Name + "x"; o.Add(a.V); a[2] = 5; $W o.Add(a[1]); a[2] += 1; o.Add(a.V);""", "3 8 12"),
        ("values", "Pt p = new Pt(1, 2); $W p.X += 4; p.Move(n); Pt q = p; $W q.Y = 9; o.Add(p.X + p.Y); o.Add((p + q).Y);", "12 11"),
        ("big value", "Big b = Mk(1); $W Big c = b; c.A = 8; $W b = Mk(5); o.Add(b.C + c.C + c.A + b.D);", "b5b182.5"),
        ("wide numbers", """i128 x = 1; loop (i32 i = 0..100) { x = x * 2; } $W o.Add("" + x); f128 y = 1.5f128; $W o.Add("" + (y * 2f128)); u256 z = 7; z <<= 200; $W o.Add("" + (z >> 199));""", "1267650600228229401496703205376 3 14"),
        ("tuples", """(i32, str) t = (n, "x"); $W t.Item1 += 2; (i32, (str, Pt)) u = (1, (t.Item2, new Pt(3, 4))); $W o.Add(t.Item1 + u.Item2.Item1 + u.Item2.Item2.Y);""", "7x4"),
        ("tuple results", "o.Add(Two(n).Item2 + Two(3).Item1); $W if (Two(4) is (4, var s)) o.Add(s);", "t53 t4"),
        ("arrays", "i32[] a = [1, 2, n]; $W a[1] += 5; a[0]++; i32[][] j = [[1], a]; $W j[1][2] *= 2; o.Add(a[0] + a[1] * 10 + a[2] * 100);", "1072"),
        ("grid", "i32[,] g = new i32[2, 3]; g[1, 2] = n; $W g[1, 2] += 4; o.Add(g[1, 2] + g.Length);", "15"),
        ("array of values", "Big[] a = [Mk(1), Mk(2)]; $W a[1].A = 9; a[0] = a[1]; $W o.Add(a[0].C + a[0].A);", "b29"),
        ("conditions", """o.Add(n > 2 ? Count(o, 1) : Count(o, 2)); $W o.Add(n > 2 && Count(o, 3) > 0 || Count(o, 4) > 0 ? "y" : "n");""", "c1 1 c3 y"),
        ("order of evaluation", "o.Add(Count(o, 1) + Count(o, 2) * Count(o, 3)); i32[] a = [Count(o, 4), Count(o, 5)]; $W a[Count(o, 1)] = Count(o, 6); o.Add(All(Count(o, 7), a[1]));", "c1 c2 c3 7 c4 c5 c1 c6 c7 13"),
        ("interpolation", """str s = $"{n}-{n,4}|{1.5:F2}"; $W o.Add(s); o.Add($"{(n > 1 ? "a" : "b")}{$"[{n}]"}");""", "5-   5|1.50 a[5]"),
        ("records", """Rec r = new Rec(n, "s"); $W Rec q = r with { N = 8 }; o.Add(q.N + q.S + r.N); o.Add(r == new Rec(n, "s") ? "same" : "other");""", "8s5 same"),
        ("patterns", """any x = n; $W if (x is i32 k && k > 2) o.Add(k); any y = "s"; o.Add(y is str z ? z : "no"); if (new Node(n) is { V: > 2 and < 9 }) { $W o.Add("p"); }""", "5 s p"),
        ("conditional values", """Pt p = n > 2 ? new Pt(1, n) : new Pt(2, 3); $W Pt? q = n > 2 ? null : p; o.Add(p.Y); o.Add(q is null ? "null" : "v");""", "5 null"),
        ("constants", "const i32 K = 4, L = K * 2; $W o.Add(K + L + n);", "17"),
        ("increments", "i32 a = n++ + ++n; $W a <<= 2; a ^= 3; a -= n--; o.Add(a); u8 b = 250; b += 10; o.Add((i32)b); bool c = true; c = !c; o.Add(c ? 1 : 0);", "44 4 0"),
        ("nullable number", "i32? a = null; $W a = a ?? 3; i32 b = a ?? 0; o.Add(b);", "3"),
        ("typeof and sizeof", """o.Add(typeof(Node).Name + sizeof(i64)); $W o.Add(nameof(Node)); str? d = default(str?); o.Add(d is null ? "dn" : "d");""", "Node8 Node dn"),
        ("lock", """Mutex m = new Mutex(); m.Lock(); try { o.Add("in"); } finally { m.Unlock(); } $W""", "in"),
        ("objects", "loop (i32 i = 0..3) { Node k = new Node(i); $W k.Next = new Node(i + 1); o.Add(k.Next!.Name); }", "n1 n2 n3"),
        ("nested calls", """o.Add(new Node(All(1, Two(n).Item1, [4, 5][1])).Name.ToUpper().Length + ("a" + n).Length);""", "5"),
        ("return from a lambda", """func<i32> : str f = q => { loop (i32 i = 0..9) { try { if (i == q) return "r" + i; } finally { o.Add("g" + i); } } return "none"; }; $W o.Add(f(1)); o.Add(f(20).Length);""", "g0 g1 r1 g0 g1 g2 g3 g4 g5 g6 g7 g8 4"),
        ("blocks", """{ i32 z = 1; $W o.Add(z); } { str z = "k"; $W o.Add(z); }""", "1 k"),
        ("numbers", """f64 a = n / 2.0; f32 b = (f32)a; $W i64 c = (i64)(a * 3) + n; o.Add("" + a + b + c + (n % 3) + (7 >> 1) + (~n)); o.Add("" + (a > b) + (a == 2.5));""", "2.52.51223-6 falsetrue"),
        ("return", """if (n == 5) { o.Add("early"); $R } o.Add("late");""", "early"),
        ("return through finally", """try { $W if (n == 5) { o.Add("r"); $R } } finally { o.Add("fin"); } o.Add("late");""", "r fin"),
        ("return from a loop", "loop (i32 i = 0..5) { try { $W if (i == 2) { $R } } finally { o.Add(i); } }", "0 1 2"),
        ("pauses in expressions", """o.Add($V(1) + $V(2) * $V(3)); i32[] a = [1, $V(9)]; a[$V(0)] = $V(4); o.Add(a[0] + a[1]); o.Add($V(1) > 0 && $V(0) > 0 ? "y" : "n"); o.Add(Two($V(3)).Item2); Big b = Mk($V(6)); o.Add(b.C + new Pt($V(1), $V(2)).Y);""", "c1 c2 c3 7 c9 c0 c4 13 c1 c0 n c3 t3 c6 c1 c2 b62"),
        ("pauses in a try", "i32 z = 0; try { z = $V(3); Fail($V(1)); } catch (InvalidOperationException e) { z += 10; } finally { z += 100; } o.Add(z);", "c3 c1 113"),
    ];

    /// <summary>
    /// The places: the declarations (<c>$S</c> the statement, <c>$N</c> the case's number), the expression that runs them
    /// and gives the log, a pause there, how to leave, and how a value is read through a pause.
    /// </summary>
    private static readonly (string Name, string Code, string Run, string Pause, string? Leave, string Value)[] Places =
    [
        ("function", "F$N(i32 n) : str { Log o = new Log(); Body$N(o, n); return o.T.ToString(); }\nBody$N(Log o, i32 n) { $S }", "F$N(5)", "", "return;", "Count(o, $)"),
        ("lambda", "F$N(i32 n0) : str { Log o = new Log(); i32 n = n0; func f = () => { $S }; f(); return o.T.ToString(); }", "F$N(5)", "", "return;", "Count(o, $)"),
        ("lambda with a parameter", "F$N() : str { Log o = new Log(); func<i32> f = n => { $S }; f(5); return o.T.ToString(); }", "F$N()", "", "return;", "Count(o, $)"),
        ("iterator", "It$N(Log o, i32 n) : Iterator<i32> { $S yield 1; }\nF$N() : str { Log o = new Log(); loop (i32 q in It$N(o, 5)) { } return o.T.ToString(); }", "F$N()", "yield 0;", "yield break;", "Count(o, $)"),
        ("async function", "async As$N(Log o, i32 n) : Task { $S }\nF$N() : str { Log o = new Log(); As$N(o, 5).Wait(); return o.T.ToString(); }", "F$N()", "await Task.Yield();", "return;", "await Later(Count(o, $))"),
        ("async function with a result", "async As$N(Log o, i32 n) : Task<str> { Log keep = o; $S return \"done\"; }\nF$N() : str { Log o = new Log(); As$N(o, 5).Wait(); return o.T.ToString(); }", "F$N()", "await Task.Yield();", """return "e";""", "await Later(Count(o, $))"),
        ("constructor", "class C$N { public: Log o = new Log(); new(i32 n) { $S } }", "new C$N(5).o.T.ToString()", "", "return;", "Count(o, $)"),
        ("setter", "class C$N { i32 n = 5; public: Log o = new Log(); i32 P { get => n; set { $S } } }\nF$N() : str { C$N c = new C$N(); c.P = 1; return c.o.T.ToString(); }", "F$N()", "", "return;", "Count(o, $)"),
        ("generic method", "class C$N<T> { i32 n = 5; public: Log o = new Log(); Go(T arg) { $S } }\nF$N() : str { C$N<str> c = new C$N<str>(); c.Go(\"q\"); return c.o.T.ToString(); }", "F$N()", "", "return;", "Count(o, $)"),
        ("iterator of a generic class", "class C$N<T> { i32 n = 5; public: Log o = new Log(); Go(T arg) : Iterator<T> { $S yield arg; } }\nF$N() : str { C$N<str> c = new C$N<str>(); loop (str q in c.Go(\"q\")) { } return c.o.T.ToString(); }", "F$N()", "yield arg;", "yield break;", "Count(o, $)"),
        ("async method of a generic class", "class C$N<T> { i32 n = 5; public: Log o = new Log(); async Go(T arg) : Task<T> { T keep = arg; $S return keep; } }\nF$N() : str { C$N<str> c = new C$N<str>(); c.Go(\"q\").Wait(); return c.o.T.ToString(); }", "F$N()", "await Task.Yield();", "return keep;", "await Later(Count(o, $))"),
        ("value's method", "value C$N { public: i32 n; Log o; new(i32 n, Log o); Go() { $S } }\nF$N() : str { Log o = new Log(); C$N c = new C$N(5, o); c.Go(); return o.T.ToString(); }", "F$N()", "", "return;", "Count(o, $)"),
        ("finally", "F$N(i32 n) : str { Log o = new Log(); Body$N(o, n); return o.T.ToString(); }\nBody$N(Log o, i32 n) { try { o.T.Clear(); } finally { $S } }", "F$N(5)", "", null, "Count(o, $)"),
        ("catch", "F$N(i32 n) : str { Log o = new Log(); Body$N(o, n); return o.T.ToString(); }\nBody$N(Log o, i32 n) { try { Fail(1); } catch (Exception err) { $S } }", "F$N(5)", "", "return;", "Count(o, $)"),
        ("static class", "static class Z$N { public: Log o = new Log(); i32 n = 5; Go() { $S } }\nF$N() : str { Z$N.Go(); return Z$N.o.T.ToString(); }", "F$N()", "", "return;", "Count(o, $)"),
        ("thread", "F$N() : str { Log o = new Log(); Thread t = new Thread(() => { i32 n = 5; $S }); t.Start(); t.Join(); return o.T.ToString(); }", "F$N()", "", "return;", "Count(o, $)"),
        ("generic function", "Body$N<T : number>(Log o, i32 n, T arg) { $S }\nF$N() : str { Log o = new Log(); Body$N<u8>(o, 5, 3); return o.T.ToString(); }", "F$N()", "", "return;", "Count(o, $)"),
        ("override", "base class B$N { public: virtual Go(Log o, i32 n) { } }\nclass C$N : B$N { public: override Go(Log o, i32 n) { base.Go(o, n); $S } }\nF$N() : str { Log o = new Log(); B$N b = new C$N(); b.Go(o, 5); return o.T.ToString(); }", "F$N()", "", "return;", "Count(o, $)"),
        ("try of an async function", "async As$N(Log o, i32 n) : Task { try { await Task.Yield(); $S } finally { o.T.Append(\"\"); } }\nF$N() : str { Log o = new Log(); As$N(o, 5).Wait(); return o.T.ToString(); }", "F$N()", "await Task.Yield();", "return;", "await Later(Count(o, $))"),
    ];

    private const string Declarations = """
        import System;
        import System.Collections;
        import System.Text;
        import System.Threading;
        import System.Threading.Tasks;
        class Log { public: StringBuilder T = new StringBuilder(); Add(str s) { T.Append(s + " "); } Add(i32 s) { T.Append(s + " "); } }
        class Node { public: i32 V; Node? Next; new(i32 V); str Name { get => "n" + V; set { V = value.Length; } } At(i32 i) : i32 => V + i; SetAt(i32 i, i32 v) { V = v + i; } }
        value Pt { public: i32 X; i32 Y; new(i32 X, i32 Y); Move(i32 d) { X = X + d; } op +(Pt a, Pt b) : Pt => new Pt(a.X + b.X, a.Y + b.Y); }
        record class Rec { public: i32 N; str S; new(i32 N, str S); }
        value Big { public: i64 A; i64 B; str C; f64 D; new(i64 A, i64 B, str C, f64 D); }
        enum Kind { One, Two, Three }
        Mk(i32 a) : Big => new Big(a, a + 1, "b" + a, a / 2.0);
        Fail(i32 k) : i32 { if (k > 0) throw new InvalidOperationException("f" + k); return k; }
        Count(Log o, i32 k) : i32 { o.Add("c" + k); return k; }
        Two(i32 k) : (i32, str) => (k, "t" + k);
        Seq(i32 k) : Iterator<i32> { loop (i32 i = 0..k) yield i; }
        Later(i32 k) : Task<i32> => Task.Run<i32>(() => k);
        All(variadic i32[] v) : i32 { i32 t = 0; loop (i32 x in v) t += x; return t; }
        """;

    /// <summary>What says clearly that it cannot be written there (checked by the tests of those errors).</summary>
    private static bool Refused(string statement, string place) =>
        // A lambda cannot use a parameter of a function that pauses, nor the fields of a value.
        statement is "lambda" or "return from a lambda" && place is "iterator" or "async function" or "async function with a result" or "try of an async function" or "value's method";

    [Theory]
    [InlineData("function", "lambda", "lambda with a parameter", "iterator", "thread")]
    [InlineData("async function", "async function with a result", "constructor", "setter", "static class")]
    [InlineData("generic method", "iterator of a generic class", "async method of a generic class", "value's method", "generic function")]
    [InlineData("finally", "catch", "override", "try of an async function")]
    public void Every_statement_does_the_same_in_every_place(params string[] places)
    {
        var cases = (from place in Places
                     where places.Contains(place.Name)
                     from statement in Statements
                     where !Refused(statement.Name, place.Name) && (place.Leave is not null || !statement.Code.Contains("$R", StringComparison.Ordinal))
                     select (Place: place, Statement: statement)).ToList();
        Check("every place named is one", places.All(p => Places.Any(x => x.Name == p)));
        Require();
        // WebAssembly has no threads, nor 128-bit floats.
        var (program, expected) = Program(cases);
        var (web, webExpected) = Program([.. cases.Where(c => c.Statement.Name != "wide numbers" && c.Place.Name != "thread"
            && !(c.Statement.Code.Contains("$V", StringComparison.Ordinal) && c.Place.Value.Contains("await", StringComparison.Ordinal)))]);
        foreach (var (name, output) in LarvaPrograms.Run(program, [], web))
        {
            string[] got = output.ReplaceLineEndings("\n").TrimEnd().Split('\n'), want = name == "wasm" ? webExpected : expected;
            var wrong = want.Except(got).Select(w => $"expected `{w}`").Concat(got.Except(want).Select(g => $"got `{g}`")).Take(12);
            Check($"{name}: every case logs what it should", got.SequenceEqual(want), string.Join('\n', wrong));
        }
    }

    private static (string Program, string[] Expected) Program(
        IReadOnlyList<((string Name, string Code, string Run, string Pause, string? Leave, string Value) Place, (string Name, string Code, string Logs) Statement)> cases)
    {
        // One function per case: a single Main with them all would be slow to allocate registers for.
        var declarations = new StringBuilder(Declarations).Append('\n');
        var main = new StringBuilder("Main()\n{\n");
        var expected = new string[cases.Count];
        for (int i = 0; i < cases.Count; i++)
        {
            var (place, statement) = cases[i];
            string number = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string code = statement.Code.Replace("$W", place.Pause, StringComparison.Ordinal).Replace("$R", place.Leave, StringComparison.Ordinal);
            code = Regex.Replace(code, @"\$V\((\d+)\)", m => "(" + place.Value.Replace("$", m.Groups[1].Value, StringComparison.Ordinal) + ")");
            declarations.Append(place.Code.Replace("$S", code, StringComparison.Ordinal).Replace("$N", number, StringComparison.Ordinal)).Append('\n');
            declarations.Append($"Go{number}() {{ Console.WriteLine(\"{statement.Name}, {place.Name}: \" + {place.Run.Replace("$N", number, StringComparison.Ordinal)}.Trim()); }}\n");
            main.Append($"\tGo{number}();\n");
            expected[i] = $"{statement.Name}, {place.Name}: {statement.Logs}";
        }
        return (declarations.Append(main).Append("}\n").ToString(), expected);
    }
}
