namespace Antril.Tests;

/// <summary>
/// Null narrowing (D4): a local or a parameter of type <c>T?</c> checked not null is a <c>T</c> where the check holds,
/// through <c>if</c>/<c>else</c>, an early <c>return</c>, <c>&amp;&amp;</c>, <c>||</c>, <c>!</c>, <c>?:</c>, <c>loop (condition)</c>
/// and the arms of a <c>switch</c> after <c>null</c>. Fields are not narrowed, nor a variable assigned since the check, in a
/// loop that assigns it, or in a lambda that assigns it.
/// </summary>
public sealed class NullNarrowingTests : CheckedTest
{
    private const string Node = "public class N { public: N? next; i32 v = 1; }\n";

    private void Prints(string what, string source, string expected)
    {
        string printed = ProgramRun.Prints(source);
        Check(what, printed == expected.Replace("\r\n", "\n"), printed);
    }

    [Fact]
    public void A_checked_variable_is_not_null_where_the_check_holds()
    {
        Prints("narrowed", Narrowed, "1\n2\ntrue\n4\n2\n1\n12\n1\n");
        var (lowered, error) = CoreLibrary.LinkAndLower(ProgramRun.Compile(Narrowed), "Program");
        Check("it lowers", lowered is { Success: true }, error);
        if (lowered is not { Success: true })
            return;
        var x64 = Larva.X64.X64Backend.Compile(lowered.Module!);
        Check("x64 compiles it", x64.Success, x64.Error);
        var llvm = Larva.Llvm.LlvmBackend.Compile(lowered.Module!, new Larva.Llvm.LlvmOptions { OptimizationLevel = 0 });
        Check("LLVM compiles it", llvm.Success, $"{llvm}");
    }

    private const string Narrowed = Node + """
        Early(N? n) : i32 { if (n == null) return 0; return n.v; }
        Branches(N? n) : i32 { if (n != null) return n.v; else return -1; }
        Negated(N? n) : i32 { if (!(n == null)) return n.v; return -1; }
        Both(N? n) : bool => n != null && n.v == 1;
        Either(N? n) : bool => n == null || n.v == 1;
        Choice(N? n) : i32 => n != null ? n.v : 0;
        Tested(N? n) : i32 => n is N ? n.v : 0;
        NotNull(N? n) : i32 => n is not null ? n.v : 0;
        Arms(N? n) : i32 => n switch { null => 0, _ => n.v };
        Count(N? first) : i32 { i32 s = 0; N? n = first; loop (n != null) { s += n.v; n = n.next; } return s; }
        Thrown(N? n) : i32 { if (n == null) throw new InvalidOperationException("none"); return n.v; }
        Number(i32? x) : i32 { if (x != null) return x + 1; return 0; }
        Has(i32? x) : i32 => x.HasValue ? x + 1 : 0;
        Kept(i32? x) : i32 { if (x != null) return x.Value; return 0; }
        Asked(N? n) : i32 { if (n == null) return 0; N d = n ?? new N(); return n == null ? -1 : d.v; }
        Main() : i32
        {
            N chain = new N();
            chain.next = new N();
            Console.WriteLine(Early(null) + Early(chain));
            Console.WriteLine(Branches(chain) + Negated(chain));
            Console.WriteLine(Both(chain) && Either(null));
            Console.WriteLine(Choice(chain) + Tested(chain) + NotNull(chain) + Arms(chain) + Arms(null));
            Console.WriteLine(Count(chain));
            Console.WriteLine(Thrown(chain));
            Console.WriteLine(Number(4) + Has(4) + Has(null) + Kept(2));
            Console.WriteLine(Asked(chain));
            return 0;
        }
        """;

    [Fact]
    public void A_variable_that_may_have_changed_is_not_narrowed()
    {
        (string Name, string Source)[] cases =
        [
            ("a field", "public class H { public: N? n; }\nF(H h) : i32 { if (h.n != null) return h.n.v; return 0; }"),
            ("assigned since", "F(N? n) : i32 { if (n != null) { n = null; return n.v; } return 0; }"),
            ("assigned later in a loop", "F(N? n) : i32 { i32 s = 0; if (n != null) { loop (i32 i = 0; i < 2; i++) { s += n.v; n = null; } } return s; }"),
            ("assigned in a lambda", "F(N? n) : i32 { func : void clear = () => { n = null; }; if (n != null) { clear(); return n.v; } return 0; }"),
            ("read in a lambda", "F(N? n) : func : i32 { if (n != null) return () => n.v; return () => 0; }"),
            ("after the if", "F(N? n) : i32 { if (n != null) { Console.WriteLine(1); } return n.v; }"),
            ("the other branch", "F(N? n) : i32 { if (n != null) return 1; else return n.v; }"),
            ("either side", "F(N? n) : bool => n != null || n.v == 1;"),
            ("in a catch", "F(N? n) : i32 { try { if (n == null) return 0; Console.WriteLine(n.v); } catch (Error e) { return n.v; } return 0; }"),
        ];
        foreach (var (name, source) in cases)
        {
            var result = ProgramRun.Compile(Node + source);
            Check($"{name}: AN2040", result.Diagnostics.Any(d => d.Code == "AN2040"), ProgramRun.Said(result));
        }
    }
}
