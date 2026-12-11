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

    /// <summary>The program compiled with System.Core (its text after <c>import System;</c>).</summary>
    public static AntrilResult Compile(string source, string file = "program.ant") =>
        AntrilCompiler.Compile([.. CoreLibrary.Sources, new SourceText("import System;\n" + source, file)], "Program");

    /// <summary>Every diagnostic, one per line.</summary>
    public static string Said(AntrilResult result) => string.Join("\n", result.Diagnostics.Select(d => d.ToString()));

    /// <summary>
    /// What Main prints on the VM; when the program does not compile, lower or check, the reason in brackets
    /// (<c>[does not compile: …]</c>), so a comparison with the expected output shows it.
    /// </summary>
    public static string Prints(string source) => Prints(Compile(source));

    public static string Prints(AntrilResult compiled)
    {
        if (!compiled.Success)
            return "[does not compile: " + Said(compiled) + "]";
        LoweringResult lowered;
        try
        {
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
