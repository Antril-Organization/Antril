using Antril.Binding;
using Antril.Syntax;
using Larva.Hir.Encoding;
using Larva.Hir.Linking;
using Larva.Hir.Text;

namespace Antril.Tests;

/// <summary>
/// System.Hir, Larva HIR written in Antril (the first step of a compiler that compiles itself), held against Larva.Hir:
/// a program built with each back end reads System.Core, System.Data and System.Hir itself, and prints, writes, wraps
/// and links them; what it prints is the text Larva.Hir prints, and what it writes is the same bytes.
/// </summary>
public sealed class HirLibraryTests : CheckedTest
{
    private const string Program = """
        import System;
        import System.IO;
        import System.Collections;
        import System.Hir;

        // How many statements, expressions and patterns the bodies hold, as a walk finds them.
        class Counter : HirWalker
        {
            public:
                i64 Statements = 0;
                i64 Expressions = 0;
                i64 Patterns = 0;
                override Visit(Stmt? s) { if (s is not null) Statements++; base.Visit(s); }
                override Visit(Expr? e) { if (e is not null) Expressions++; base.Visit(e); }
                override Visit(Pattern? p) { if (p is not null) Patterns++; base.Visit(p); }
        }

        // print <file> <out> [types] | write <file> <out> | dll <file> <out> | walk <file> <out> | link <out> <files...>
        Main(str[] args)
        {
            if (args[0] == "link")
            {
                List<u8[]> inputs = new List<u8[]>();
                loop (i32 i = 2..args.Length)
                    inputs.Add(File.ReadAllBytes(args[i]));
                HirLinkResult result = HirLinker.Link("Linked", inputs);
                if (result.Assembly is HirAssembly linked)
                    File.WriteAllText(args[1], HirPrinter.Print(linked, true));
                else
                    File.WriteAllText(args[1], str.Join("\n", result.Errors) + "\n");
                return;
            }
            HirAssembly assembly = LvaFormat.Load(args[1]);
            if (args[0] == "print")
                File.WriteAllText(args[2], HirPrinter.Print(assembly, args.Length > 3));
            else if (args[0] == "walk")
            {
                Counter counter = new Counter();
                loop (TypeDef type in assembly.Types)
                    loop (MethodDef method in type.Methods)
                        if (method.Body is HirBody body)
                            counter.Visit(body.Block);
                File.WriteAllText(args[2], counter.Statements + " " + counter.Expressions + " " + counter.Patterns);
            }
            else if (args[0] == "dll")
                File.WriteAllBytes(args[2], LvaContainer.ToDll(LvaFormat.Write(assembly)));
            else
                File.WriteAllBytes(args[2], LvaFormat.Write(assembly));
        }
        """;

    private static readonly string[] Backends = OperatingSystem.IsWindows() ? ["llvm", "x64"] : ["llvm"];

    /// <summary>A standard library compiled against System.Core, as its <c>.lva</c>.</summary>
    private byte[]? Library(string name)
    {
        var compiled = AntrilCompiler.Compile(Repositories.LibrarySources(name), [CoreLibrary.Read()], name);
        Check($"{name} compiles", compiled.Success, string.Join("\n    ", compiled.Diagnostics.Take(8)));
        return compiled.Success ? LvaFormat.Write(compiled.Assembly!) : null;
    }

    [Fact]
    public void System_Hir_reads_writes_prints_and_links_as_Larva_Hir_does()
    {
        Check("System.Core compiles", CoreLibrary.Compiled.Success, string.Join("; ", CoreLibrary.Compiled.Diagnostics.Take(4)));
        if (!CoreLibrary.Compiled.Success || Library("System.Hir") is not { } hir || Library("System.Data") is not { } data)
            return;
        string folder = TestEnvironment.TempFolder("system-hir");
        Directory.CreateDirectory(folder);
        string In(string file) => Path.Combine(folder, file);
        File.WriteAllBytes(In("System.Core.lva"), CoreLibrary.Lva);
        File.WriteAllBytes(In("System.Hir.dll"), LvaContainer.ToDll(hir));
        File.WriteAllBytes(In("System.Data.lva"), data);
        string source = In("HirTool.ant");
        File.WriteAllText(source, Program);

        foreach (string backend in Backends)
        {
            string exe = In($"HirTool-{backend}" + (OperatingSystem.IsWindows() ? ".exe" : ""));
            var (code, text) = LarvaCommand.Run((IReadOnlyDictionary<string, string>?)null, folder, "build", "--backend", backend, "-o", exe, source);
            Check($"{backend}: a program that imports System.Hir builds", code == 0 && File.Exists(exe), text.Trim());
            if (code != 0)
                continue;
            string Run(params string[] arguments) => LarvaCommand.Execute(exe, null, arguments).Trim();

            // The text, with and without the types of expressions; a library DLL read through its .lva section.
            foreach (var (file, types) in new[] { ("System.Core.lva", true), ("System.Hir.dll", true), ("System.Data.lva", false) })
            {
                string output = In($"{backend}-{file}.txt");
                string ran = types ? Run("print", In(file), output, "types") : Run("print", In(file), output);
                string expected = HirPrinter.Print(LvaFormat.Load(In(file)), types);
                string printed = File.Exists(output) ? File.ReadAllText(output) : ran;
                Check($"{backend}: {file} prints as Larva.Hir prints it{(types ? ", with types" : "")}", printed == expected, FirstDifference(expected, printed));
            }

            // Written again: the same bytes, the file's own and Larva.Hir's.
            Run("write", In("System.Core.lva"), In($"{backend}-core.lva"));
            byte[] written = File.Exists(In($"{backend}-core.lva")) ? File.ReadAllBytes(In($"{backend}-core.lva")) : [];
            Check($"{backend}: System.Core written again is the same bytes", written.AsSpan().SequenceEqual(CoreLibrary.Lva),
                $"{written.Length} bytes, not {CoreLibrary.Lva.Length}");
            Run("dll", In("System.Hir.dll"), In($"{backend}-hir.dll"));
            byte[] wrapped = File.Exists(In($"{backend}-hir.dll")) ? File.ReadAllBytes(In($"{backend}-hir.dll")) : [];
            Check($"{backend}: System.Hir wrapped again is the same DLL", wrapped.AsSpan().SequenceEqual(File.ReadAllBytes(In("System.Hir.dll"))),
                $"{wrapped.Length} bytes");

            // Walked: every statement, expression and pattern of System.Core's bodies.
            Run("walk", In("System.Core.lva"), In($"{backend}-walk.txt"));
            var counter = new Counter();
            foreach (var type in LvaFormat.Read(CoreLibrary.Lva).Types)
                foreach (var method in type.Methods)
                    counter.Visit(method.Body?.Block);
            string walked = File.Exists(In($"{backend}-walk.txt")) ? File.ReadAllText(In($"{backend}-walk.txt")) : "";
            Check($"{backend}: a walk over System.Core meets what Larva.Hir's walk meets", walked == $"{counter.Statements} {counter.Expressions} {counter.Patterns}",
                $"{walked}, not {counter.Statements} {counter.Expressions} {counter.Patterns}");

            // Linked: the libraries in any order, each after what it references; and one whose reference is missing.
            Run("link", In($"{backend}-linked.txt"), In("System.Data.lva"), In("System.Hir.dll"), In("System.Core.lva"));
            var linked = HirLinker.Link("Linked", [data, hir, CoreLibrary.Lva]);
            string expectedLink = linked.Assembly is { } assembly ? HirPrinter.Print(assembly, true) : string.Join("\n", linked.Errors) + "\n";
            string printedLink = File.Exists(In($"{backend}-linked.txt")) ? File.ReadAllText(In($"{backend}-linked.txt")) : "";
            Check($"{backend}: the three libraries link as Larva.Hir links them", linked.Success && printedLink == expectedLink, FirstDifference(expectedLink, printedLink));
            Run("link", In($"{backend}-alone.txt"), In("System.Data.lva"));
            string alone = File.Exists(In($"{backend}-alone.txt")) ? File.ReadAllText(In($"{backend}-alone.txt")) : "";
            Check($"{backend}: System.Data alone names what it misses", alone == "`System.Data` references `System.Core`, which is not linked\n", alone);
        }
    }

    /// <summary>How many statements, expressions and patterns a walk meets.</summary>
    private sealed class Counter : Larva.Hir.HirWalker
    {
        public long Statements, Expressions, Patterns;

        public override void Visit(Larva.Hir.Stmt? s)
        {
            if (s is not null)
                Statements++;
            base.Visit(s);
        }

        public override void Visit(Larva.Hir.Expr? e)
        {
            if (e is not null)
                Expressions++;
            base.Visit(e);
        }

        public override void Visit(Larva.Hir.Pattern? p)
        {
            if (p is not null)
                Patterns++;
            base.Visit(p);
        }
    }

    /// <summary>Where two texts part (the line, both ways), for a failed check.</summary>
    private static string FirstDifference(string expected, string printed)
    {
        string[] a = expected.Split('\n'), b = printed.Split('\n');
        for (int i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            string x = i < a.Length ? a[i] : "(end)", y = i < b.Length ? b[i] : "(end)";
            if (x != y)
                return $"line {i + 1}:\n    Larva.Hir: {x}\n    System.Hir: {y}";
        }
        return "";
    }
}
