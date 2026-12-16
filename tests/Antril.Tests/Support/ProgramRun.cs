using Antril.Binding;
using Antril.Syntax;
using Larva.Hir.Lowering;
using Larva.Runtime.Vm;

namespace Antril.Tests;

/// <summary>
/// One program with System.Core: what the compiler says of it, and what its Main prints on the VM (static initializers
/// first). Shared by the tests that reach the binder's and the services' less used paths.
/// </summary>
internal static class ProgramRun
{
    private static readonly object console = new();

    /// <summary>
    /// The program compiled against System.Core (its text after <c>import System;</c>), as larva builds one: the library
    /// read from its <c>.lva</c>, compiled once for the run, instead of its 16,000 lines compiled again with each program.
    /// </summary>
    public static AntrilResult Compile(string source, string file = "program.ant") =>
        CoreLibrary.CompileAgainst([new SourceText("import System;\n" + source, file)], "Program");

    /// <summary>Every diagnostic, one per line.</summary>
    public static string Said(AntrilResult result) => string.Join("\n", result.Diagnostics.Select(d => d.ToString()));

    /// <summary>
    /// What Main prints on the VM; when the program does not compile, lower or check, the reason in brackets
    /// (<c>[does not compile: …]</c>), so a comparison with the expected output shows it.
    /// </summary>
    public static string Prints(string source) => Run(Compile(source), againstCore: true);

    /// <summary>What Main prints of a program compiled whole (with System.Core's sources among its own).</summary>
    public static string Prints(AntrilResult compiled) => Run(compiled, againstCore: false);

    private static string Run(AntrilResult compiled, bool againstCore)
    {
        if (!compiled.Success)
            return "[does not compile: " + Said(compiled) + "]";
        LoweringResult lowered;
        try
        {
            if (againstCore)
            {
                var (linked, error) = CoreLibrary.LinkAndLower(compiled, "Program");
                if (linked is null)
                    return $"[{error}]";
                lowered = linked;
            }
            else
                lowered = HirLowerer.Lower(compiled.Assembly!);
        }
        catch (Exception e)
        {
            return $"[the lowerer threw {e.GetBaseException().GetType().Name}: {e.GetBaseException().Message}]";
        }
        if (!lowered.Success)
            return "[does not lower: " + string.Join("; ", lowered.Errors.Take(6)) + "]";
        var vm = Larva.IR.Compiler.Compile(lowered.Module!);
        if (!vm.Success)
            return "[does not pass the IR checks: " + string.Join("; ", vm.TypeErrors.Concat<object>(vm.Diagnostics).Take(6)) + "]";
        string main = lowered.Module!.Functions.First(f => f.Name.EndsWith("$Module.Main", StringComparison.Ordinal) && !f.Name.StartsWith("System.", StringComparison.Ordinal)).Name;
        lock (console)
        {
            var old = Console.Out;
            var writer = new StringWriter();
            Console.SetOut(writer);
            try
            {
                var interpreter = new Interpreter(vm.Il!);
                interpreter.Run(HirLowerer.StaticInitName);
                interpreter.Run(main);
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
}
