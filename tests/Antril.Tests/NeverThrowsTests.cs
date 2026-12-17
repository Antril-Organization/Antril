using System.Diagnostics;
using Antril.Binding;
using Antril.Syntax;
using Larva.Hir.Lowering;

namespace Antril.Tests;

/// <summary>
/// Whatever is written, the toolchain answers with diagnostics, never with an exception: programs that use generics,
/// `is` on `any?`, interfaces, lambdas and switches, and every program made from them by one slip (a token left out,
/// written twice or replaced by `;`), are compiled; those that compile are linked with System.Core, lowered and checked
/// as larva builds them. An exception out of any of these steps, an internal error said as a diagnostic, or a message that
/// shows a type that could not be worked out (`?`), fails.
/// </summary>
public sealed class NeverThrowsTests : CheckedTest
{
    private static readonly string[] Seeds =
    [
        """
        into namespace App
        {
            Kind(any? v) : i32
            {
                if (v is str) return 1;
                if (v is i32 n && n > 2) return n;
                return v is null ? 0 : -1;
            }
            Main() { Console.WriteLine(Kind("x") + Kind(5) + Kind(null)); }
        }
        """,
        """
        into namespace App
        {
            public interface IShape { Area() : f64; }
            public class Square : IShape { f64 side; public: new(f64 side) { this.side = side; } Area() : f64 => side * side; }
            public value Pair<T> { public: T first; T second; new(T first, T second) { this.first = first; this.second = second; } Swap() : Pair<T> => new Pair<T>(second, first); }
            Largest<T : IShape>(T[] shapes) : f64
            {
                f64 best = 0;
                loop (T s in shapes) { if (s.Area() > best) best = s.Area(); }
                return best;
            }
            Main()
            {
                Square[] squares = [new Square(2), new Square(3)];
                Pair<i32> p = new Pair<i32>(1, 2).Swap();
                Console.WriteLine(Largest(squares) + p.first);
            }
        }
        """,
        """
        import System.Collections;

        into namespace App
        {
            public enum Level { Low, Mid, High }
            Name(Level l) : str => l switch { Level.Low => "low", Level.Mid => "mid", _ => "high" };
            Main()
            {
                List<i32> items = new List<i32>();
                loop (i32 i = 0..5) items.Add(i * i);
                func<i32> : i32 twice = x => x * 2;
                i32 total = 0;
                loop (i32 x in items) total += twice(x);
                switch (total) { 0 => Console.WriteLine("none"); _ => Console.WriteLine(Name(Level.Mid) + total); }
            }
        }
        """,
        """
        into namespace App
        {
            public base class Animal { public: virtual Sound() : str => "..."; }
            public class Dog : Animal { public: override Sound() : str => "woof"; }
            public exception Lost { public: new(str m) : base(m) { } }
            Find(Animal? a) : Animal
            {
                if (a is Dog d) return d;
                throw new LostException("no dog");
            }
            Main()
            {
                try { Console.WriteLine(Find(new Dog()).Sound()); Find(null); }
                catch (LostException e) { Console.WriteLine(e.Message); }
            }
        }
        """,
    ];

    /// <summary>The seed's tokens, each one left out, written twice, or replaced by `;` (every third token, to keep it quick).</summary>
    private static IEnumerable<(string What, string Source)> Slips(string seed)
    {
        var tokens = Lexer.Tokenize(new SourceText(seed, "seed.ant"), []).Where(t => t.Kind != TokenKind.EndOfFile).ToList();
        for (int i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            string before = seed[..t.Span.Start], after = seed[t.Span.End..];
            yield return ($"`{t.Text}` (token {i}) left out", before + after);
            if (i % 3 == 0)
                yield return ($"`{t.Text}` (token {i}) twice", before + t.Text + " " + t.Text + after);
            if (i % 3 == 1)
                yield return ($"`{t.Text}` (token {i}) as `;`", before + ";" + after);
        }
    }

    /// <summary>What went wrong on the way from the source to checked IR, or null when every step answered as it should.</summary>
    private static string? Failure(string source)
    {
        AntrilResult compiled;
        try
        {
            compiled = CoreLibrary.CompileAgainst([new SourceText("import System;\n" + source, "program.ant")], "Program");
        }
        catch (Exception e)
        {
            return $"the compiler threw {e.GetBaseException().GetType().Name}: {e.GetBaseException().Message}";
        }
        if (compiled.Diagnostics.FirstOrDefault(d => d.Message.Contains("internal error", StringComparison.Ordinal)) is { } said)
            return $"the compiler said an internal error: {said}";
        // A type is shown as `?` only by the binder (AN1…, AN2…): the parser's `?` is the token it found.
        if (compiled.Diagnostics.FirstOrDefault(d => d.Message.Contains('\u0001')
            || d.Code.StartsWith("AN0", StringComparison.Ordinal) is false && d.Message.Contains("`?`", StringComparison.Ordinal)) is { } unknown)
            return $"a message shows a type that could not be worked out: {unknown}";
        if (!compiled.Success)
            return null;
        LoweringResult? lowered;
        try
        {
            (lowered, string? error) = CoreLibrary.LinkAndLower(compiled, "Program");
            if (lowered is null)
                return $"linking failed: {error}";
        }
        catch (Exception e)
        {
            return $"linking or lowering threw {e.GetBaseException().GetType().Name}: {e.GetBaseException().Message}";
        }
        if (!lowered.Success)
            return $"a program that compiles does not lower: {string.Join("; ", lowered.Errors.Take(3))}";
        try
        {
            var checkedIr = Larva.IR.Compiler.Compile(lowered.Module!);
            if (!checkedIr.Success)
                return $"a program that compiles fails the IR checks: {string.Join("; ", checkedIr.TypeErrors.Concat<object>(checkedIr.Diagnostics).Take(3))}";
        }
        catch (Exception e)
        {
            return $"the IR compiler threw {e.GetBaseException().GetType().Name}: {e.GetBaseException().Message}";
        }
        return null;
    }

    [Fact]
    public void The_seeds_build()
    {
        for (int s = 0; s < Seeds.Length; s++)
            Check($"seed {s} compiles, lowers and passes the IR checks", Failure(Seeds[s]) is null && ProgramRun.Compile(Seeds[s]).Success, Failure(Seeds[s]) ?? ProgramRun.Said(ProgramRun.Compile(Seeds[s])));
    }

    [Fact]
    public void One_slip_anywhere_gets_diagnostics_not_an_exception()
    {
        var watch = Stopwatch.StartNew();
        int tried = 0;
        var failures = new List<string>();
        for (int s = 0; s < Seeds.Length; s++)
        {
            foreach (var (what, source) in Slips(Seeds[s]))
            {
                tried++;
                if (Failure(source) is { } failure)
                    failures.Add($"seed {s}, {what}: {failure}");
            }
        }
        TestContext.Current.TestOutputHelper?.WriteLine($"{tried} programs in {watch.ElapsedMilliseconds} ms");
        Check($"{tried} programs with one slip: each one diagnostics or a program that builds", failures.Count == 0,
            $"{failures.Count} failed:\n" + string.Join("\n", failures.Take(40)));
    }
}
