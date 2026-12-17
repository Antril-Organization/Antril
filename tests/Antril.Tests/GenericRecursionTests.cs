using Larva.Llvm;
using Larva.X64;

namespace Antril.Tests;

/// <summary>
/// A generic that calls itself with a larger type argument each time (<c>Deep&lt;T[]&gt;</c> inside <c>Deep&lt;T&gt;</c>):
/// the VM shares one copy among types and runs it; a native build, one copy per type, says why it cannot instead of
/// making copies until the compiler's stack overflows.
/// </summary>
public sealed class GenericRecursionTests : CheckedTest
{
    private const string Source = "Deep<T>(T x, i32 n) : i32 => n == 0 ? 0 : 1 + Deep<T[]>([x], n - 1);\nMain() { Console.WriteLine(Deep<i32>(1, 3)); }";

    [Fact]
    public void A_generic_that_grows_its_type_argument_runs_on_the_VM_and_is_said_for_native_code()
    {
        Check("the VM runs it", ProgramRun.Prints(Source) == "3\n", ProgramRun.Prints(Source));
        var compiled = ProgramRun.Compile(Source);
        var (lowered, error) = CoreLibrary.LinkAndLower(compiled, "Program");
        Check("it lowers", lowered is { Success: true }, error);
        if (lowered is not { Success: true })
            return;
        foreach (var (name, build) in new (string, Action)[]
        {
            ("x64", () => X64Backend.Compile(lowered.Module!)),
            ("LLVM", () => LlvmBackend.Compile(lowered.Module!, new LlvmOptions { OptimizationLevel = 0 })),
        })
        {
            string? said = null;
            try { build(); }
            catch (InvalidOperationException e) { said = e.Message; }
            Check($"{name}: said, with the function's name", said is not null && said.StartsWith("`Deep` calls itself with a larger type argument each time", StringComparison.Ordinal), said ?? "no error");
        }
    }

    /// <summary>A type that holds itself with a larger argument (<c>Node&lt;T[]&gt;</c> in <c>Node&lt;T&gt;</c>): said on every back end (each lays out each type).</summary>
    [Fact]
    public void A_type_that_holds_itself_with_a_larger_argument_is_said()
    {
        const string growing = "public class Node<T> { public: T v; Node<T[]>? next; }\nMain() { Node<i32> n = new Node<i32>(); n.v = 2; Console.WriteLine(n.v); }";
        var compiled = ProgramRun.Compile(growing);
        var (lowered, error) = CoreLibrary.LinkAndLower(compiled, "Program");
        Check("it compiles and lowers", lowered is { Success: true }, error ?? ProgramRun.Said(compiled));
        if (lowered is not { Success: true })
            return;
        foreach (var (name, build) in new (string, Action)[]
        {
            ("the VM", () => Larva.IR.Compiler.Compile(lowered.Module!)),
            ("x64", () => X64Backend.Compile(lowered.Module!)),
            ("LLVM", () => LlvmBackend.Compile(lowered.Module!, new LlvmOptions { OptimizationLevel = 0 })),
        })
        {
            string? said = null;
            try { build(); }
            catch (InvalidOperationException e) { said = e.Message; }
            Check($"{name}: said, with the type's name", said is not null && said.StartsWith("`Node` holds itself with a larger type argument each time", StringComparison.Ordinal), said ?? "no error");
        }
    }
}
