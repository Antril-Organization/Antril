namespace Antril.Tests;

/// <summary>
/// `==` and `!=` on values, tuples and `T?` of them (D3): field by field, a field's own `op ==` or `==` where it has one,
/// null equal to null. It was AN2077 ("comes in a later phase") and, for a nullable record, AN2134.
/// </summary>
public sealed class StructuralEqualityTests : CheckedTest
{
    private const string Source = """
        public value P { public: i32 x; i32 y; new(i32 x, i32 y) { this.x = x; this.y = y; } }
        public value Line { public: P a; P b; str name; new(P a, P b, str name) { this.a = a; this.b = b; this.name = name; } }
        public value Cents { public: i64 v; new(i64 v) { this.v = v; } op ==(Cents l, Cents r) : bool => l.v / 100 == r.v / 100; }
        public value Price { public: Cents c; new(Cents c) { this.c = c; } }
        public record class R { public: i32 n; new(i32 n) { this.n = n; } }
        Bit(bool b) : i32 => b ? 1 : 0;
        Main() : i32
        {
            P p = new P(1, 2), q = new P(1, 2), r = new P(2, 1);
            Console.WriteLine($"{Bit(p == q)}{Bit(p != r)}{Bit(p == r)}");
            Line l = new Line(p, r, "l"), m = new Line(q, r, "l"), k = new Line(q, r, "k");
            Console.WriteLine($"{Bit(l == m)}{Bit(l == k)}");
            Console.WriteLine($"{Bit((1, "a") == (1, "a"))}{Bit((1, "a") != (1, "b"))}");
            Console.WriteLine(Bit(new Price(new Cents(150)) == new Price(new Cents(199))));
            P? none = null, also = null, some = p;
            Console.WriteLine($"{Bit(none == also)}{Bit(none == some)}{Bit(some == q)}");
            i32? x = null, y = 3;
            Console.WriteLine($"{Bit(x == null)}{Bit(x != y)}{Bit(y == 3)}");
            R? a = new R(4), b = new R(4), c = null;
            Console.WriteLine($"{Bit(a == b)}{Bit(a == c)}");
            return 0;
        }
        """;

    private const string Expected = "110\n10\n11\n1\n101\n111\n10\n";

    [Fact]
    public void Values_tuples_and_nullables_compare_field_by_field()
    {
        string printed = ProgramRun.Prints(Source);
        Check("the VM", printed == Expected, printed);
        var (lowered, error) = CoreLibrary.LinkAndLower(ProgramRun.Compile(Source), "Program");
        Check("it lowers", lowered is { Success: true }, error);
        if (lowered is not { Success: true })
            return;
        var x64 = Larva.X64.X64Backend.Compile(lowered.Module!);
        Check("x64 compiles it", x64.Success, x64.Error);
        var llvm = Larva.Llvm.LlvmBackend.Compile(lowered.Module!, new Larva.Llvm.LlvmOptions { OptimizationLevel = 0 });
        Check("LLVM compiles it", llvm.Success, $"{llvm}");
    }

    [Fact]
    public void What_cannot_be_compared_is_said()
    {
        var result = ProgramRun.Compile("F(func : i32 f, func : i32 g) : bool => f == g;");
        Check("functions: AN2077, said for good", result.Diagnostics.Any(d => d.Code == "AN2077" && !d.Message.Contains("later", StringComparison.Ordinal)), ProgramRun.Said(result));
    }
}
