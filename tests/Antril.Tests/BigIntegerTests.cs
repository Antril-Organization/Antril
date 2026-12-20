using System.Globalization;
using System.Numerics;
using System.Text;

namespace Antril.Tests;

/// <summary>
/// System.BigInteger against the exact results worked out here: every operation on numbers made at random and on the ones
/// around each boundary (of an i64, of a digit, of the guesses a long division makes), on the VM and every back end. The seed is
/// fixed; LARVA_FUZZ_SEEDS=from-to runs others.
/// </summary>
public sealed class BigIntegerTests : CheckedTest
{
    private readonly string root = TestEnvironment.TempFolder("big-integer");

    public override void Dispose()
    {
        if (Directory.Exists(root))
            Directory.Delete(root, true);
        base.Dispose();
    }

    /// <summary>Reads the cases (`operation a b expected`) and says which came out otherwise.</summary>
    private static string Program(string cases) => $$"""
        import System.IO;
        import System.Collections;
        Main()
        {
            i32 count = 0, wrong = 0;
            loop (str line in {{cases}}.Split('\n'))
            {
                if (line.Length == 0)
                    continue;
                List<str> part = line.Split(' ');
                BigInteger a = BigInteger.Parse(part[1]), b = BigInteger.Parse(part[2]);
                str made = Made(part[0], a, b);
                count++;
                if (made != part[3] && wrong++ < 5)
                    Console.WriteLine(part[0] + " " + a + " " + b + ": " + made + ", not " + part[3]);
            }
            Console.WriteLine(count + " " + wrong);
        }

        Made(str operation, BigInteger a, BigInteger b) : str
        {
            if (operation == "+") return (a + b).ToString();
            if (operation == "-") return (a - b).ToString();
            if (operation == "*") return (a * b).ToString();
            if (operation == "/") return (a / b).ToString();
            if (operation == "%") return (a % b).ToString();
            if (operation == "&") return (a & b).ToString();
            if (operation == "|") return (a | b).ToString();
            if (operation == "^") return (a ^ b).ToString();
            if (operation == "~") return (~a).ToString();
            if (operation == "neg") return (-a).ToString();
            if (operation == "<<") return (a << (i32)b).ToString();
            if (operation == ">>") return (a >> (i32)b).ToString();
            if (operation == "gcd") return BigInteger.GreatestCommonDivisor(a, b).ToString();
            if (operation == "pow") return BigInteger.Pow(a, (i32)b).ToString();
            if (operation == "modpow") return BigInteger.ModPow(a, BigInteger.Abs(b) >> 40, b).ToString();
            if (operation == "bits") return a.BitLength.ToString();
            if (operation == "hex") return a.ToString(16);
            if (operation == "unhex") return BigInteger.Parse(a.ToString(36).ToUpper(), 36).ToString();
            if (operation == "f64") return ((BigInteger)(f64)a).ToString();
            if (operation == "bytes")
            {
                u8[] bytes = a.ToBytes();
                return BigInteger.FromBytes(bytes) == a ? Convert.ToHexString(bytes) : "another number";
            }
            if (operation == "divrem")
            {
                (BigInteger, BigInteger) divided = BigInteger.DivRem(a, b);
                return divided.Item1 + "," + divided.Item2;
            }
            // Comparisons, with an i64 too when it is one; equal numbers hash alike.
            str order = a < b ? "<" : a > b ? ">" : "=";
            bool agree = (a <= b) == (order != ">") && (a >= b) == (order != "<") && (a == b) == (order == "=") && (a != b) == (order != "=")
                && a.CompareTo(b) == -b.CompareTo(a) && (a + b - b).Hash() == a.Hash() && a + b - b == a;
            if (b.BitLength < 64)
            {
                i64 small = (i64)b;
                agree = agree && (a < small) == (a < b) && (a <= small) == (a <= b) && (a > small) == (a > b) && (a >= small) == (a >= b)
                    && (a == small) == (a == b) && (a != small) == (a != b) && a + small == a + b && a - small == a - b && a * small == a * b;
            }
            return agree ? order : "the comparisons disagree";
        }
        """;

    private static string Read(string file) => $"File.ReadAllText(\"{file.Replace('\\', '/')}\")";

    private static BigInteger Number(Random random, int most)
    {
        switch (random.Next(5))
        {
            case 0:
                return random.Next(-12, 13);
            case 1: // around a power of two
                return (random.Next(2) == 0 ? 1 : -1) * ((BigInteger.One << new[] { 31, 32, 63, 64, 95, 96, 127, 128, random.Next(most) }[random.Next(9)]) + random.Next(-2, 3));
            case 2: // digits all ones or all zeros, what makes a long division guess too high
            {
                BigInteger made = 0;
                for (int i = random.Next(1, most / 32 + 2); i > 0; i--)
                    made = made << 32 | new[] { 0u, 1u, 0x7FFFFFFFu, 0x80000000u, 0xFFFFFFFEu, 0xFFFFFFFFu }[random.Next(6)];
                return random.Next(2) == 0 ? made : -made;
            }
            default:
                var bytes = new byte[random.Next(1, most / 8 + 2)];
                random.NextBytes(bytes);
                return new BigInteger(bytes);
        }
    }

    private static string Hex(BigInteger value, string digits = "0123456789abcdef")
    {
        var magnitude = BigInteger.Abs(value);
        var text = new StringBuilder();
        do
        {
            text.Insert(0, digits[(int)(magnitude % 16)]);
            magnitude /= 16;
        }
        while (!magnitude.IsZero);
        return (value.Sign < 0 ? "-" : "") + text;
    }

    private static string Cases(int seed, int count)
    {
        var random = new Random(seed);
        var text = new StringBuilder();
        void Case(string operation, BigInteger a, BigInteger b, object expected) =>
            text.Append(CultureInfo.InvariantCulture, $"{operation} {a} {b} {expected}\n");
        for (int i = 0; i < count; i++)
        {
            int most = i % 10 == 0 ? 2000 : 320;
            var a = Number(random, most);
            var b = Number(random, i % 3 == 0 ? most / 2 : most);
            var divisor = b.IsZero ? 7 : b;
            int shift = random.Next(i % 4 == 0 ? 400 : 70);
            Case("+", a, b, a + b);
            Case("-", a, b, a - b);
            Case("*", a, b, a * b);
            Case("/", a, divisor, BigInteger.Divide(a, divisor));
            Case("%", a, divisor, BigInteger.Remainder(a, divisor));
            Case("divrem", a, divisor, $"{BigInteger.Divide(a, divisor)},{BigInteger.Remainder(a, divisor)}");
            // Near a multiple: the last guesses of the division.
            var near = a * divisor + random.Next(-1, 2);
            Case("/", near, divisor, BigInteger.Divide(near, divisor));
            Case("%", near, divisor, BigInteger.Remainder(near, divisor));
            Case("&", a, b, a & b);
            Case("|", a, b, a | b);
            Case("^", a, b, a ^ b);
            Case("~", a, 0, -a - 1);
            Case("neg", a, 0, -a);
            Case("<<", a, shift, a << shift);
            Case(">>", a, shift, a >> shift);
            Case("<<", a, -shift, a >> shift);
            Case("compare", a, b, a < b ? "<" : a > b ? ">" : "=");
            Case("compare", a, a, "=");
            Case("bits", a, 0, (a.Sign < 0 ? -a - 1 : a) is { IsZero: false } m ? (int)m.GetBitLength() : 0);
            Case("hex", a, 0, Hex(a));
            Case("unhex", a, 0, a);
            Case("bytes", a, 0, Convert.ToHexString(a.ToByteArray()));
            if (BigInteger.Abs(a).GetBitLength() < 1000)
                Case("f64", a, 0, new BigInteger(double.Parse(a.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)));
            if (i % 5 == 0)
            {
                Case("gcd", a, b, BigInteger.GreatestCommonDivisor(a, b));
                int exponent = random.Next(12);
                Case("pow", a, exponent, BigInteger.Pow(a, exponent));
                Case("modpow", a, divisor, BigInteger.ModPow(a, BigInteger.Abs(divisor) >> 40, divisor));
            }
        }
        return text.ToString();
    }

    private void Same(string what, string printed, string cases) =>
        Check(what, printed == $"{cases.Count(c => c == '\n')} 0\n", printed.Length > 1500 ? printed[..1500] : printed);

    [Fact]
    public void Every_operation_is_exact_on_every_back_end()
    {
        Directory.CreateDirectory(root);
        string file = Path.Combine(root, "cases.txt"), source = Path.Combine(root, "big.ant");
        File.WriteAllText(source, "import System;\n" + Program(Read(file)));
        int from = 1, to = 1;
        if (Environment.GetEnvironmentVariable("LARVA_FUZZ_SEEDS") is { Length: > 0 } asked)
        {
            (from, to) = (int.Parse(asked.Split('-')[0], CultureInfo.InvariantCulture), int.Parse(asked.Split('-')[1], CultureInfo.InvariantCulture));
            Assert.True(from <= to, $"LARVA_FUZZ_SEEDS={asked}: the first seed is after the last");
        }
        string few = Cases(0, 12);
        File.WriteAllText(file, few);
        Same("the VM", ProgramRun.Prints(Program(Read(file))), few);
        File.WriteAllText(file, few);
        string counted = Path.Combine(root, Platform.Exe("counted"));
        string project = Path.Combine(root, "project.queen");
        File.WriteAllText(project, "queen 1.0;\n\nchunk PROJ:\n   name: Counted,\n   type: exe\n\nchunk BUILD:\n   gc: refcount,\n   borrowcheck: off\n");
        var (built, why) = LarvaCommand.RunAsGiven(null, root, "build", project, "-o", counted, "--backend", "llvm");
        Same("LLVM with reference counting", built == 0 ? LarvaCommand.Execute(counted).Replace("\r\n", "\n") : why, few);
        foreach (string backend in OperatingSystem.IsWindows() ? (string[])["x64", "llvm"] : ["llvm"])
        {
            string exe = Path.Combine(root, Platform.Exe(backend));
            var (code, said) = LarvaCommand.RunAsGiven(null, root, "build", source, "-o", exe, "--backend", backend, backend == "llvm" ? "-O3" : "-O0");
            Check($"{backend}: builds", code == 0, said);
            for (long seed = from; code == 0 && seed <= to; seed++)
            {
                string cases = Cases((int)seed, 400);
                File.WriteAllText(file, cases);
                Same($"{backend}, seed {seed}", LarvaCommand.Execute(exe).Replace("\r\n", "\n"), cases);
            }
        }
    }

    [Fact]
    public void Every_operation_is_exact_in_WebAssembly()
    {
        // No files there: the cases are in the program (built for every target, WebAssembly among them when there is Node).
        string cases = Cases(0, 25);
        string source = "import System;\n" + Program("\"" + cases.Replace("\n", "\\n") + "\"").Replace("import System.IO;\n", "");
        foreach (var (backend, printed) in LarvaPrograms.Run(source, []))
            Same(backend, printed.Replace("\r\n", "\n"), cases);
    }

    /// <summary>
    /// Building a value with a reference on the stack of a program with one thread asks the write barrier about that address:
    /// it must see at once that it is the stack's, not look for it among the large objects (an index made again after each
    /// large array, so thousands of them took seconds).
    /// </summary>
    [Fact]
    public void A_value_built_on_the_stack_is_not_looked_for_in_the_heap()
    {
        Directory.CreateDirectory(root);
        string source = Path.Combine(root, "stack.ant"), exe = Path.Combine(root, Platform.Exe("stack"));
        File.WriteAllText(source, """
            import System;
            import System.Collections;
            import System.Diagnostics;
            value Slice { public: u32[] Of; i32 From; new(u32[] of, i32 from) { this.Of = of; this.From = from; } }
            static class Slices { public: [NoInline] Make(u32[] of, i32 from) : Slice => new Slice(of, from); }
            Main()
            {
                List<u32[]> kept = new List<u32[]>();
                i64 sum = 0;
                Stopwatch watch = Stopwatch.StartNew();
                loop (i32 i = 0..20000)
                {
                    u32[] made = new u32[1250];
                    kept.Add(made);
                    sum += Slices.Make(made, i).From;
                }
                Console.WriteLine(watch.ElapsedMilliseconds + " " + sum);
            }
            """);
        var (code, said) = LarvaCommand.RunAsGiven(null, root, "build", source, "-o", exe, "--backend", "llvm", "-O3");
        Check("it builds", code == 0, said);
        if (code != 0)
            return;
        string[] printed = LarvaCommand.Execute(exe).Trim().Split(' ');
        // Some tenths of a second; a minute when each value searched.
        Check("in seconds, not in a minute", printed is [var time, "199990000"] && int.Parse(time, CultureInfo.InvariantCulture) < 8000, string.Join(' ', printed));
    }

    [Fact]
    public void The_largest_shifts_lose_no_bit()
    {
        // 2^31 bits (256 MB): native code only.
        Directory.CreateDirectory(root);
        string source = Path.Combine(root, "shift.ant"), exe = Path.Combine(root, Platform.Exe("shift"));
        File.WriteAllText(source, """
            import System;
            Main()
            {
                Console.WriteLine((BigInteger.One >> -2147483648 >> 2147483647) + " " + (BigInteger.Zero >> -2147483648) + " " + (BigInteger.MinusOne << -2147483648));
            }
            """);
        var (code, said) = LarvaCommand.RunAsGiven(null, root, "build", source, "-o", exe, "--backend", "llvm", "-O3");
        string printed = code == 0 ? LarvaCommand.Execute(exe).Trim() : said;
        Check("2 0 -1", printed == "2 0 -1", printed);
    }

    [Fact]
    public void What_does_not_fit_or_is_no_number_is_said()
    {
        string printed = ProgramRun.Prints("""
            Thrown(func<> act) : str
            {
                try { act(); }
                catch (OverflowException e) { return "overflow"; }
                catch (FormatException e) { return "format"; }
                catch (ArgumentOutOfRangeException e) { return "range"; }
                return "nothing";
            }
            Main()
            {
                BigInteger nothing = BigInteger.Zero, large = BigInteger.Pow(new BigInteger(2), 64);
                Console.WriteLine(nothing + " " + nothing.IsZero + " " + (nothing == BigInteger.Zero) + " " + (nothing + 1).IsOne);
                Console.WriteLine((u64)(large - 1) + " " + (i64)-(large >> 1) + " " + (i128)large + " " + (u128)(large * large - 1) + " " + (f64)large);
                Console.WriteLine(Thrown(() => { i32 a = (i32)new BigInteger(2147483648); }) + " " + Thrown(() => { i64 a = (i64)(large >> 1); }) + " " + Thrown(() => { u64 a = (u64)large; })
                    + " " + Thrown(() => { u64 a = (u64)BigInteger.MinusOne; }) + " " + Thrown(() => { i128 a = (i128)(large * large >> 1); }) + " " + Thrown(() => { u128 a = (u128)(large * large); }));
                Console.WriteLine(Thrown(() => { BigInteger a = (BigInteger)(1.0 / 0.0); }) + " " + Thrown(() => { BigInteger a = BigInteger.Pow(large, -1); }) + " " + Thrown(() => { str a = large.ToString(1); }));
                str[] wrong = ["", "-", "12a", "+1", " 1", "1 "];
                loop (str text in wrong)
                    Console.Write(BigInteger.TryParse(text) == null ? "no " : "yes ");
                Console.WriteLine(Thrown(() => { BigInteger a = BigInteger.Parse("x"); }) + " " + BigInteger.Parse("-00ff", 16));
                Console.WriteLine((BigInteger)(f64)1e23 + " " + (BigInteger)(-2.9) + " " + BigInteger.Max(large, nothing).IsPowerOfTwo + " " + BigInteger.Min(large, nothing).IsPowerOfTwo + " " + (f64)BigInteger.Pow(large, 16));
            }
            """);
        Check("conversions, and what is no number", printed ==
            "0 true true true\n18446744073709551615 -9223372036854775808 18446744073709551616 340282366920938463463374607431768211455 1.8446744073709552e+19\n"
            + "overflow overflow overflow overflow overflow overflow\noverflow range range\nno no no no no no format -255\n99999999999999991611392 -2 true false inf\n", printed);
    }
}
