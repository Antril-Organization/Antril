using Antril.Binding;
using Larva.Hir.Lowering;
using Larva.Llvm;
using Larva.X64;

namespace Antril.Tests;

/// <summary>
/// What the collection protocols (D5, D7) stand on: an extension of an interface reaches the types that implement it,
/// and a type implements an interface's method with a result that implements the interface's result (`Iterator() :
/// ListIterator&lt;T&gt;` for `Iterator() : IIterator&lt;T&gt;`), boxed on the way through the interface, where the
/// value's own methods change the boxed value (not a copy).
/// </summary>
public sealed unsafe class InterfaceResultTests : CheckedTest
{
    private const string Counting = """
        into namespace Counting
        {
        public interface IStep { Next() : bool; }
        public value Steps : IStep { i32 n; i32 end; public: new(i32 end) { this.end = end; } Next() : bool { n++; return n <= end; } }
        public interface IRun { Steps() : IStep; }
        public class Run : IRun { public: Steps() : Steps => new Steps(3); }
        public class Twice : IRun { public: Steps() : Steps => new Steps(6); }
        ext(IRun run) { public: Count() : i32 { IStep s = run.Steps(); i32 c = 0; loop (s.Next()) c++; return c; } }
        public static class Tally { public: Counted() : i32 { IRun a = new Run(); Twice b = new Twice(); return a.Count() * 10 + b.Count(); } }
        }
        """;

    [Fact]
    public void An_extension_of_an_interface_reaches_what_implements_it()
    {
        string printed = ProgramRun.Prints("""
            public interface IBag<T> { Count() : i32; }
            public class Bag<T> : IBag<T> { public: Count() : i32 => 3; }
            ext<T>(IBag<T> bag) { public: Twice() : i32 => bag.Count() * 2; }
            Main() { IBag<i32> i = new Bag<i32>(); Bag<str> b = new Bag<str>(); Console.WriteLine(i.Twice() + " " + b.Twice()); }
            """);
        Check("on the interface, and on a class implementing it (T inferred through the interface)", printed == "6 6\n", printed);
    }

    [Fact]
    public void A_result_that_implements_the_interfaces_result_is_boxed_and_its_value_advances()
    {
        string printed = ProgramRun.Prints(Counting + "\nMain() { Console.WriteLine(Counting.Tally.Counted()); }");
        Check("on the VM: 3 steps, then 6", printed == "36\n", printed);
        var compiled = AntrilCompiler.Compile(Counting, "counting.ant");
        Check("it compiles alone", compiled.Success, ProgramRun.Said(compiled));
        if (!compiled.Success)
            return;
        var lowered = HirLowerer.Lower(compiled.Assembly!);
        Check("it lowers", lowered.Success, string.Join("; ", lowered.Errors.Take(6)));
        if (!lowered.Success)
            return;
        var x64 = X64Backend.Compile(lowered.Module!);
        var llvm = LlvmBackend.Compile(lowered.Module!, new LlvmOptions { OptimizationLevel = 2 });
        Check("x64 and LLVM compile it", x64.Success && llvm.Success, $"{x64.Error} {llvm}");
        if (!x64.Success || !llvm.Success)
            return;
        Platform.RequireInProcessNative();
        using var image = x64.Program!.Load();
        using var program = llvm.Program!;
        using var jit = program.Jit();
        string function = "Counting.Tally.Counted";
        int onX64 = ((delegate* unmanaged<int>)image.Address(function))();
        int onLlvm = ((delegate* unmanaged<int>)jit.Address(function))();
        Check("natively too", onX64 == 36 && onLlvm == 36, $"x64 {onX64}, LLVM {onLlvm}");
    }

    [Fact]
    public void A_result_the_interface_does_not_take_is_said()
    {
        var compiled = ProgramRun.Compile("""
            public interface IRun { Steps() : i32; }
            public class Run : IRun { public: Steps() : str => "3"; }
            """);
        var said = compiled.Diagnostics.Where(d => d.Code == "AN1045").ToList();
        Check("AN1045 names both results", said.Count == 1 && said[0].Message.Contains("its `Steps` gives `str`, where the interface's gives `i32`"), ProgramRun.Said(compiled));
    }
}
