using System.Diagnostics;
using System.Numerics;
using System.Text;
using Antril.Binding;
using Antril.Syntax;
using Larva.Driver;
using Larva.Hir.Lowering;
using Larva.IR.Linking;
using Larva.Llvm;
using Larva.Runtime.Vm;
using Larva.X64;

namespace Antril.Tests;

/// <summary>
/// Integer arithmetic made at random (every width from i8 to u256: + - * / % &amp; | ^ &lt;&lt; &gt;&gt;, negation,
/// complement, casts through other widths, comparisons): each function's result is worked out here, exactly, and must be
/// what the VM, x64 and LLVM (unoptimized and optimized) print. The seeds are fixed, so a failure is the same each run;
/// LARVA_FUZZ_SEEDS=from-to runs others.
/// </summary>
public sealed unsafe class DifferentialArithmeticTests : CheckedTest
{
    private sealed record IntType(string Name, int Width, bool Signed)
    {
        public BigInteger Min => Signed ? -(BigInteger.One << (Width - 1)) : BigInteger.Zero;
        public BigInteger Max => Signed ? (BigInteger.One << (Width - 1)) - 1 : (BigInteger.One << Width) - 1;

        /// <summary>The low <see cref="Width"/> bits of the value, read as this type.</summary>
        public BigInteger Wrap(BigInteger value)
        {
            var bits = value & ((BigInteger.One << Width) - 1);
            return Signed && !(bits >> (Width - 1)).IsZero ? bits - (BigInteger.One << Width) : bits;
        }

        /// <summary>A literal of the type (its MinValue by name: the literal's digits would not fit).</summary>
        public string Literal(BigInteger value) =>
            value == Min && Signed ? $"{Name}.MinValue" : value.Sign < 0 ? $"(-{-value}{Name})" : $"{value}{Name}";
    }

    private static readonly IntType[] Types =
    [
        new("i8", 8, true), new("i16", 16, true), new("i32", 32, true), new("i64", 64, true), new("i128", 128, true), new("i256", 256, true),
        new("u8", 8, false), new("u16", 16, false), new("u32", 32, false), new("u64", 64, false), new("u128", 128, false), new("u256", 256, false),
    ];

    private abstract record Node
    {
        public abstract string Code { get; }
        public abstract BigInteger Eval(BigInteger[] args);
    }

    private sealed record Param(int Index) : Node
    {
        public override string Code => ((char)('a' + Index)).ToString();
        public override BigInteger Eval(BigInteger[] args) => args[Index];
    }

    private sealed record Lit(IntType Type, BigInteger Value) : Node
    {
        public override string Code => Type.Literal(Value);
        public override BigInteger Eval(BigInteger[] args) => Value;
    }

    private sealed record Bin(IntType Type, string Op, Node Left, Node Right) : Node
    {
        public override string Code => Op is "/" or "%" ? $"({Left.Code} {Op} Dv_{Type.Name}({Right.Code}))" : $"({Left.Code} {Op} {Right.Code})";

        public override BigInteger Eval(BigInteger[] args)
        {
            var x = Left.Eval(args);
            var y = Right.Eval(args);
            int shift = (int)(y & (Type.Width - 1));
            return Type.Wrap(Op switch
            {
                "+" => x + y,
                "-" => x - y,
                "*" => x * y,
                "/" => BigInteger.Divide(x, Divisor(y)),
                "%" => BigInteger.Remainder(x, Divisor(y)),
                "&" => x & y,
                "|" => x | y,
                "^" => x ^ y,
                "<<" => x << shift,
                ">>" => x >> shift,
                _ => throw new InvalidOperationException(Op),
            });
        }
    }

    /// <summary>What <c>Dv_T</c> makes of a divisor: never zero (MinValue / -1 wraps to MinValue, its remainder is 0).</summary>
    private static BigInteger Divisor(BigInteger d) => d.IsZero ? 7 : d;

    private sealed record Un(IntType Type, string Op, Node Operand) : Node
    {
        public override string Code => $"({Op}{Operand.Code})";
        public override BigInteger Eval(BigInteger[] args) => Type.Wrap(Op == "-" ? -Operand.Eval(args) : -Operand.Eval(args) - 1);
    }

    private sealed record Cast(IntType Type, IntType Through, Node Operand) : Node
    {
        // The operand is computed in its own type, not in the cast's (`(i64)(a + b)` adds two i32 as i32).
        public override string Code => $"(({Type.Name})(({Through.Name}){Operand.Code}))";
        public override BigInteger Eval(BigInteger[] args) => Type.Wrap(Through.Wrap(Operand.Eval(args)));
    }

    private sealed record Cond(string Op, Node Left, Node Right, Node Then, Node Else) : Node
    {
        public override string Code => $"({Left.Code} {Op} {Right.Code} ? {Then.Code} : {Else.Code})";

        public override BigInteger Eval(BigInteger[] args)
        {
            var x = Left.Eval(args);
            var y = Right.Eval(args);
            bool holds = Op switch { "<" => x < y, "<=" => x <= y, ">" => x > y, ">=" => x >= y, "==" => x == y, _ => x != y };
            return holds ? Then.Eval(args) : Else.Eval(args);
        }
    }

    private static readonly string[] BinaryOps = ["+", "-", "*", "/", "%", "&", "|", "^", "<<", ">>"];
    private static readonly string[] Comparisons = ["<", "<=", ">", ">=", "==", "!="];

    private sealed class Generator(int seed, IntType[] types)
    {
        private readonly Random random = new(seed);

        public BigInteger Value(IntType t)
        {
            switch (random.Next(6))
            {
                case 0:
                    return t.Wrap(random.Next(-10, 11));
                case 1:
                    return new[] { t.Min, t.Max, t.Min + 1, t.Max - 1, BigInteger.Zero, BigInteger.One, t.Wrap(-1) }[random.Next(7)];
                case 2:
                    int bit = random.Next(t.Width);
                    return t.Wrap((BigInteger.One << bit) + random.Next(-1, 2));
                default:
                    var bytes = new byte[t.Width / 8 + 1];
                    random.NextBytes(bytes);
                    return t.Wrap(new BigInteger(bytes));
            }
        }

        public Node Expression(IntType t, int depth)
        {
            int pick = depth <= 0 ? random.Next(2) : random.Next(10);
            switch (pick)
            {
                case 0:
                    return new Param(random.Next(3));
                case 1:
                    return new Lit(t, Value(t));
                case 2:
                    if (t.Signed && random.Next(2) == 0)
                        return new Un(t, "-", Expression(t, depth - 1));
                    return new Un(t, "~", Expression(t, depth - 1));
                case 3:
                    var through = types[random.Next(types.Length)];
                    return through == t ? Expression(t, depth - 1) : new Cast(t, through, Expression(t, depth - 1));
                case 4:
                    return new Cond(Comparisons[random.Next(Comparisons.Length)], Expression(t, depth - 1), Expression(t, depth - 1),
                        Expression(t, depth - 1), Expression(t, depth - 1));
                default:
                    return new Bin(t, BinaryOps[random.Next(BinaryOps.Length)], Expression(t, depth - 1), Expression(t, depth - 1));
            }
        }

        public int Next(int max) => random.Next(max);
    }

    private static (string Source, List<(string Call, string Expected, string Function)> Lines) Program(int seed, int functions, IntType[] types)
    {
        var generator = new Generator(seed, types);
        var source = new StringBuilder();
        foreach (var t in types)
            source.Append($"Dv_{t.Name}({t.Name} d) : {t.Name} => d == 0{t.Name} ? 7{t.Name} : d;\n");
        // A void entry keeps the Wasm launcher from printing a return value after the results.
        var main = new StringBuilder("public Main()\n{\n");
        List<(string, string, string)> lines = [];
        for (int k = 0; k < functions; k++)
        {
            var t = types[generator.Next(types.Length)];
            var body = generator.Expression(t, 1 + generator.Next(4));
            string function = $"F{k}({t.Name} a, {t.Name} b, {t.Name} c) : {t.Name} => {body.Code};";
            source.Append(function).Append('\n');
            for (int call = 0; call < 3; call++)
            {
                BigInteger[] args = [generator.Value(t), generator.Value(t), generator.Value(t)];
                string text = $"F{k}({string.Join(", ", args.Select(t.Literal))})";
                main.Append($"\tConsole.WriteLine({text});\n");
                lines.Add((text, body.Eval(args).ToString(), function));
            }
        }
        main.Append("}\n");
        return (source.Append(main).ToString(), lines);
    }

    private static IEnumerable<int> Seeds()
    {
        const string variable = "LARVA_FUZZ_SEEDS";
        if (Environment.GetEnvironmentVariable(variable) is not { Length: > 0 } range)
            return [1, 2, 3];
        if (range.Split('-') is not [var first, var last] ||
            !int.TryParse(first, out int from) || !int.TryParse(last, out int to) || from > to)
            throw new InvalidOperationException($"{variable} must be an inclusive integer range (from-to), with from <= to.");

        return InclusiveRange(from, to);

        static IEnumerable<int> InclusiveRange(int from, int to)
        {
            for (long seed = from; seed <= to; seed++)
                yield return (int)seed;
        }
    }

    [Fact]
    public void Random_integer_arithmetic_prints_the_exact_result_on_every_back_end()
    {
        foreach (int seed in Seeds())
        {
            var (source, lines) = Program(seed, 60, Types);
            Run($"seed {seed}", source, lines, (expected, printed) => expected == printed, native: true, wasm: []);
        }
    }

    /// <summary>
    /// The same in WebAssembly: up to 128 bits with LLVM's back end, up to 64 with Larva's own (which does not lower every
    /// operation on i128 and wider yet: it says so when it builds).
    /// </summary>
    [Fact]
    public void Random_integer_arithmetic_prints_the_exact_result_in_webassembly()
    {
        Assert.SkipWhen(FindNode() is null, "no node on the PATH");
        foreach (int seed in Seeds())
        {
            var (source, lines) = Program(seed, 60, [.. Types.Where(t => t.Width <= 128)]);
            Run($"seed {seed} (to 128 bits)", source, lines, (expected, printed) => expected == printed, native: false, wasm: [true]);
            (source, lines) = Program(seed, 60, [.. Types.Where(t => t.Width <= 64)]);
            Run($"seed {seed} (to 64 bits)", source, lines, (expected, printed) => expected == printed, native: false, wasm: [false]);
        }
    }

    /// <summary>
    /// The program's Main on the VM, x64 and LLVM (-O0 and -O2) when <paramref name="native"/>, in WebAssembly (Larva's
    /// back end and LLVM's, run in node) when <paramref name="wasm"/>: line by line, what each prints must be what
    /// <paramref name="same"/> takes for the line expected.
    /// </summary>
    private void Run(string label, string source, List<(string Call, string Expected, string Function)> lines, Func<string, string, bool> same,
        bool native, bool[] wasm)
    {
        var compiled = AntrilCompiler.Compile([.. CoreLibrary.Sources, new SourceText("import System;\n" + source, "fuzz.ant")], "Fuzz");
        Check($"{label} compiles", compiled.Success, string.Join("; ", compiled.Diagnostics.Where(d => d.ToString().Contains("error")).Take(6)));
        if (!compiled.Success)
            return;
        if (native)
            RunNative(label, compiled, lines, same);
        if (wasm.Length > 0)
            RunWasm(label, compiled, lines, same, wasm);
    }

    private void RunNative(string label, AntrilResult compiled, List<(string Call, string Expected, string Function)> lines, Func<string, string, bool> same)
    {
        var lowered = HirLowerer.Lower(compiled.Assembly!);
        Check($"{label} lowers", lowered.Success, string.Join("; ", lowered.Errors.Take(6)));
        if (!lowered.Success)
            return;
        string main = lowered.Module!.Functions.First(f => f.Name.EndsWith("$Module.Main") && !f.Name.StartsWith("System.")).Name;

        var vm = Larva.IR.Compiler.Compile(lowered.Module!);
        Check($"{label}: its IR passes the checks", vm.Success, string.Join("; ", vm.TypeErrors.Concat<object>(vm.Diagnostics).Take(6)));
        if (vm.Success)
        {
            Compare(label, same, "the VM", lines, Capture(() =>
            {
                var interpreter = new Interpreter(vm.Il!);
                interpreter.Run(HirLowerer.StaticInitName);
                interpreter.Run(main);
            }));
        }
        var x64 = X64Backend.Compile(lowered.Module!);
        Check($"{label}: x64 compiles it", x64.Success, x64.Error);
        if (x64.Success)
        {
            Platform.RequireInProcessNative();
            using var image = x64.Program!.Load();
            Compare(label, same, "x64", lines, Capture(() =>
            {
                ((delegate* unmanaged<void>)image.Address(HirLowerer.StaticInitName))();
                ((delegate* unmanaged<void>)image.Address(main))();
            }));
        }
        foreach (int level in new[] { 0, 2 })
        {
            var llvm = LlvmBackend.Compile(lowered.Module!, new LlvmOptions { OptimizationLevel = level });
            Check($"{label}: LLVM -O{level} compiles it", llvm.Success, llvm.ToString());
            if (!llvm.Success)
                continue;
            using var program = llvm.Program!;
            using var jit = program.Jit();
            Compare(label, same, $"LLVM -O{level}", lines, Capture(() =>
            {
                ((delegate* unmanaged<void>)jit.Address(HirLowerer.StaticInitName))();
                ((delegate* unmanaged<void>)jit.Address(main))();
            }));
        }
    }

    private void RunWasm(string label, AntrilResult compiled, List<(string Call, string Expected, string Function)> lines, Func<string, string, bool> same,
        bool[] backends)
    {
        var lowered = HirLowerer.Lower(compiled.Assembly!, new LoweringOptions { StaticConstructorsFromEntry = true });
        Check($"{label} lowers for WebAssembly", lowered.Success, string.Join("; ", lowered.Errors.Take(6)));
        if (!lowered.Success)
            return;
        var objectFile = Larva.IR.Compiler.CompileObject(lowered.Module!);
        Check($"{label}: its IR passes the checks", objectFile.Success, string.Join("; ", objectFile.TypeErrors.Concat<object>(objectFile.Diagnostics).Take(6)));
        if (!objectFile.Success)
            return;
        var ir = Linker.Link([objectFile.Object!], new LinkOptions { Entry = lowered.FunctionName(compiled.Assembly!.EntryPoint!.Value), LowerToIl = false });
        Check($"{label} links", ir.Success, string.Join("; ", ir.Errors.Take(6)));
        if (!ir.Success)
            return;
        string folder = TestEnvironment.TempFolder("fuzz-wasm");
        try
        {
            foreach (bool llvm in backends)
            {
                string backend = llvm ? "WebAssembly (LLVM)" : "WebAssembly (Larva)";
                if (llvm && WasmBuilder.FindLinker() is null)
                    continue;
                string output = Path.Combine(folder, llvm ? "llvm.js" : "own.js");
                var (files, message) = WasmBuilder.Build(ir, output, new ExecutableOptions { OptimizationLevel = 2 }, llvm);
                Check($"{label}: {backend} builds it", files is not null, message);
                if (files is null)
                    continue;
                var start = new ProcessStartInfo(FindNode()!) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, WorkingDirectory = folder };
                start.ArgumentList.Add(output);
                using var process = Process.Start(start)!;
                var errors = process.StandardError.ReadToEndAsync();
                string text = process.StandardOutput.ReadToEnd();
                process.WaitForExit();
                Check($"{label}: {backend} exits with 0", process.ExitCode == 0, $"exit {process.ExitCode}: {errors.Result}");
                Compare(label, same, backend, lines, text.Replace("\r\n", "\n"));
            }
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        }
    }

    private static string? FindNode()
    {
        string exe = OperatingSystem.IsWindows() ? "node.exe" : "node";
        foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (dir.Length > 0 && File.Exists(Path.Combine(dir, exe)))
                return Path.Combine(dir, exe);
        }
        return null;
    }

    private void Compare(string label, Func<string, string, bool> same, string backend, List<(string Call, string Expected, string Function)> lines, string output)
    {
        if (output.EndsWith('\n'))
            output = output[..^1];
        var printed = output.Length == 0 ? [] : output.Split('\n');
        Check($"{label}, {backend}: the output has exactly {lines.Count} results", printed.Length == lines.Count,
            $"printed {printed.Length} lines");
        int wrong = 0;
        for (int i = 0; i < lines.Count; i++)
        {
            string got = i < printed.Length ? printed[i] : "(nothing)";
            if (i < printed.Length && same(lines[i].Expected, got))
                continue;
            if (wrong++ < 4)
                Check($"{label}, {backend}: {lines[i].Call} is {lines[i].Expected}", false, $"printed {got}\n      {lines[i].Function}");
        }
        Check($"{label}, {backend}: every result is exact", wrong == 0, $"{wrong} of {lines.Count} wrong");
    }

    // ── Floats ─────────────────────────────────────────────────────

    private sealed record FloatType(string Name, bool Single)
    {
        /// <summary>The value rounded to the type (an f32 is held as the double it is exactly).</summary>
        public double Round(double value) => Single ? (float)value : value;

        /// <summary>The bits Bits(x) prints: Float64.Bits is an i64, Float32.Bits a u32.</summary>
        public string Bits(double value) => Single
            ? BitConverter.SingleToUInt32Bits((float)value).ToString()
            : BitConverter.DoubleToInt64Bits(value).ToString();

        public bool IsNaNBits(string bits) => Single
            ? uint.TryParse(bits, out uint u) && float.IsNaN(BitConverter.UInt32BitsToSingle(u))
            : long.TryParse(bits, out long l) && double.IsNaN(BitConverter.Int64BitsToDouble(l));

        public string Literal(double value)
        {
            if (double.IsNaN(value))
                return $"{Name}.NaN";
            if (double.IsInfinity(value))
                return value > 0 ? $"{Name}.PositiveInfinity" : $"{Name}.NegativeInfinity";
            double magnitude = Math.Abs(value);
            string text = Single ? ((float)magnitude).ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                : magnitude.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            string mantissa = text, exponent = "";
            int e = text.IndexOf('E');
            if (e >= 0)
            {
                mantissa = text[..e];
                exponent = "e" + text[(e + 1)..].TrimStart('+');
            }
            if (!mantissa.Contains('.'))
                mantissa += ".0";
            string literal = mantissa + exponent + Name;
            return double.IsNegative(value) ? $"(-{literal})" : literal;
        }
    }

    private static readonly FloatType F32 = new("f32", true), F64 = new("f64", false);

    private abstract record FloatNode
    {
        public abstract string Code { get; }
        public abstract double Eval(double[] args);
    }

    private sealed record FloatParam(int Index) : FloatNode
    {
        public override string Code => ((char)('a' + Index)).ToString();
        public override double Eval(double[] args) => args[Index];
    }

    private sealed record FloatLit(FloatType Type, double Value) : FloatNode
    {
        public override string Code => Type.Literal(Value);
        public override double Eval(double[] args) => Value;
    }

    private sealed record FloatBin(FloatType Type, string Op, FloatNode Left, FloatNode Right) : FloatNode
    {
        public override string Code => $"({Left.Code} {Op} {Right.Code})";

        public override double Eval(double[] args)
        {
            double x = Left.Eval(args), y = Right.Eval(args);
            if (Type.Single)
            {
                float a = (float)x, b = (float)y;
                return Op switch { "+" => a + b, "-" => a - b, "*" => a * b, "/" => a / b, _ => a % b };
            }
            return Op switch { "+" => x + y, "-" => x - y, "*" => x * y, "/" => x / y, _ => x % y };
        }
    }

    private sealed record FloatNeg(FloatNode Operand) : FloatNode
    {
        public override string Code => $"(-{Operand.Code})";
        public override double Eval(double[] args) => -Operand.Eval(args);
    }

    /// <summary>To the other float type and back.</summary>
    private sealed record FloatThrough(FloatType Type, FloatType Other, FloatNode Operand) : FloatNode
    {
        public override string Code => $"(({Type.Name})(({Other.Name}){Operand.Code}))";
        public override double Eval(double[] args) => Type.Round(Other.Round(Operand.Eval(args)));
    }

    /// <summary>To an integer type (the fraction dropped; NaN is 0, beyond the range the nearest end) and back.</summary>
    private sealed record FloatThroughInteger(FloatType Type, IntType Integer, FloatNode Operand) : FloatNode
    {
        public override string Code => $"(({Type.Name})(({Integer.Name}){Operand.Code}))";

        public override double Eval(double[] args)
        {
            double value = Operand.Eval(args);
            var whole = double.IsNaN(value) ? BigInteger.Zero
                : double.IsPositiveInfinity(value) ? Integer.Max
                : double.IsNegativeInfinity(value) ? Integer.Min
                : BigInteger.Clamp(new BigInteger(Math.Truncate(value)), Integer.Min, Integer.Max);
            return ToFloat(whole, Type);
        }
    }

    /// <summary>An integer rounded to the nearest of the type (ties to even), worked out on its bits.</summary>
    private static double ToFloat(BigInteger value, FloatType type)
    {
        int precision = type.Single ? 24 : 53;
        var magnitude = BigInteger.Abs(value);
        int length = (int)magnitude.GetBitLength();
        double result;
        if (length <= precision)
        {
            result = (double)magnitude;
        }
        else
        {
            int shift = length - precision;
            var kept = magnitude >> shift;
            var rest = magnitude - (kept << shift);
            var half = BigInteger.One << (shift - 1);
            if (rest > half || rest == half && !kept.IsEven)
                kept += 1;
            result = Math.ScaleB((double)kept, shift);
        }
        result = type.Round(result);
        return value.Sign < 0 ? -result : result;
    }

    private sealed record FloatCond(string Op, FloatNode Left, FloatNode Right, FloatNode Then, FloatNode Else) : FloatNode
    {
        public override string Code => $"({Left.Code} {Op} {Right.Code} ? {Then.Code} : {Else.Code})";

        public override double Eval(double[] args)
        {
            double x = Left.Eval(args), y = Right.Eval(args);
            bool holds = Op switch { "<" => x < y, "<=" => x <= y, ">" => x > y, ">=" => x >= y, "==" => x == y, _ => x != y };
            return holds ? Then.Eval(args) : Else.Eval(args);
        }
    }

    private static readonly string[] FloatOps = ["+", "-", "*", "/", "%"];
    private sealed class FloatGenerator(int seed, IntType[] through)
    {
        private readonly Random random = new(seed);

        public double Value(FloatType t)
        {
            double value = random.Next(7) switch
            {
                0 => random.Next(-20, 21) / 4.0,
                1 => new[] { 0.0, -0.0, double.NaN, double.PositiveInfinity, double.NegativeInfinity, 1.0, -1.0 }[random.Next(7)],
                2 => new[] { double.MaxValue, double.Epsilon, 2.2250738585072014e-308, float.MaxValue, float.Epsilon, 1.17549435e-38f, 0.1 }[random.Next(7)]
                    * (random.Next(2) == 0 ? 1 : -1),
                3 => Math.ScaleB(random.NextDouble() + 1, random.Next(-70, 140)) * (random.Next(2) == 0 ? 1 : -1),
                4 => Math.Truncate(Math.ScaleB(random.NextDouble(), random.Next(0, 130))) + new[] { 0, 0.5, -0.5, 0.25 }[random.Next(4)],
                _ => t.Single ? BitConverter.UInt32BitsToSingle((uint)random.NextInt64()) : BitConverter.Int64BitsToDouble(random.NextInt64(long.MinValue, long.MaxValue)),
            };
            return t.Round(value);
        }

        public FloatNode Expression(FloatType t, int depth)
        {
            switch (depth <= 0 ? random.Next(2) : random.Next(10))
            {
                case 0:
                    return new FloatParam(random.Next(3));
                case 1:
                    return new FloatLit(t, Value(t));
                case 2:
                    return new FloatNeg(Expression(t, depth - 1));
                case 3:
                    return new FloatThrough(t, t.Single ? F64 : F32, Expression(t, depth - 1));
                case 4:
                    return new FloatThroughInteger(t, through[random.Next(through.Length)], Expression(t, depth - 1));
                case 5:
                    return new FloatCond(Comparisons[random.Next(Comparisons.Length)], Expression(t, depth - 1), Expression(t, depth - 1),
                        Expression(t, depth - 1), Expression(t, depth - 1));
                default:
                    return new FloatBin(t, FloatOps[random.Next(FloatOps.Length)], Expression(t, depth - 1), Expression(t, depth - 1));
            }
        }

        public int Next(int max) => random.Next(max);
    }

    private static (string Source, List<(string Call, string Expected, string Function)> Lines) FloatProgram(int seed, int functions, int widest)
    {
        var generator = new FloatGenerator(seed, [.. Types.Where(t => t.Width <= widest)]);
        var source = new StringBuilder();
        // The launcher prints non-void entry results. Only the arithmetic results belong on stdout.
        var main = new StringBuilder("public Main()\n{\n");
        List<(string, string, string)> lines = [];
        for (int k = 0; k < functions; k++)
        {
            var t = generator.Next(2) == 0 ? F32 : F64;
            var body = generator.Expression(t, 1 + generator.Next(4));
            string function = $"G{k}({t.Name} a, {t.Name} b, {t.Name} c) : {t.Name} => {body.Code};";
            source.Append(function).Append('\n');
            string bits = t.Single ? "Float32" : "Float64";
            for (int call = 0; call < 3; call++)
            {
                double[] args = [generator.Value(t), generator.Value(t), generator.Value(t)];
                string text = $"G{k}({string.Join(", ", args.Select(t.Literal))})";
                main.Append($"\tConsole.WriteLine({bits}.Bits({text}));\n");
                lines.Add((text, (t.Single ? "f32 " : "f64 ") + t.Bits(t.Round(body.Eval(args))), function));
            }
        }
        main.Append("}\n");
        return (source.Append(main).ToString(), lines);
    }

    /// <summary>The same bits, or both a NaN (which NaN comes out is not fixed).</summary>
    private static bool SameFloat(string expected, string printed)
    {
        var type = expected.StartsWith("f32 ") ? F32 : F64;
        string bits = expected[4..];
        return bits == printed || type.IsNaNBits(bits) && type.IsNaNBits(printed);
    }

    [Fact]
    public void Random_float_arithmetic_and_conversions_print_the_exact_result_on_native_back_ends()
    {
        foreach (int seed in Seeds())
        {
            var (source, lines) = FloatProgram(seed, 60, 128);
            Run($"float seed {seed}", source, lines, SameFloat, native: true, wasm: []);
        }
    }

    [Fact]
    public void Random_float_arithmetic_and_conversions_print_the_exact_result_in_webassembly()
    {
        Assert.SkipWhen(FindNode() is null, "no node on the PATH");
        foreach (int seed in Seeds())
        {
            var (source, lines) = FloatProgram(seed, 60, 128);
            Run($"float seed {seed}", source, lines, SameFloat, native: false, wasm: [true]);
            (source, lines) = FloatProgram(seed, 60, 64);
            Run($"float seed {seed} (to 64 bits)", source, lines, SameFloat, native: false, wasm: [false]);
        }
    }

    private static string Capture(Action run)
    {
        var old = Console.Out;
        var writer = new StringWriter();
        Console.SetOut(writer);
        try
        {
            run();
        }
        catch (Exception e)
        {
            writer.Write($"[{e.GetType().Name}: {e.Message}]");
        }
        finally
        {
            Console.SetOut(old);
        }
        return writer.ToString().Replace("\r\n", "\n");
    }
}
