namespace Antril.Tests;

/// <summary>
/// D9: the core types are written in lower case (`i32`, `bool`); `Int32`, `Boolean`… hold their static members, and used
/// as a type they are warned (AN1435) with the fix that writes the keyword. `bool` is comparable: false before true.
/// </summary>
public sealed class CoreTypeNameTests : CheckedTest
{
    [Fact]
    public void A_wrapper_written_as_a_type_is_warned_with_its_keyword()
    {
        const string source = """
            F(Int32 n) : i32 => n + Int32.MaxValue - 2147483647;
            Main() { Boolean b = true; Console.WriteLine(F(2) + " " + b + " " + Int32.Parse("5")); }
            """;
        var compiled = ProgramRun.Compile(source);
        Check("it compiles", compiled.Success, ProgramRun.Said(compiled));
        var said = compiled.Diagnostics.Where(d => d.Code == "AN1435").ToList();
        Check("Int32 and Boolean as types, warned once each; Int32.MaxValue and Int32.Parse not",
            said.Count == 2 && said.All(d => !d.IsError), ProgramRun.Said(compiled));
        Check("the fixes write i32 and bool", said.SelectMany(d => d.Fixes).Select(f => f.Text).Order().SequenceEqual(["bool", "i32"]), ProgramRun.Said(compiled));
        Check("the message says what the wrapper holds", said.Any(d => d.Message == "`Int32` holds the static members of `i32`: the type is written `i32`"), ProgramRun.Said(compiled));
        string printed = ProgramRun.Prints(source);
        Check("it runs", printed == "2 true 5\n", printed);
    }

    [Fact]
    public void Bools_compare_false_before_true()
    {
        string printed = ProgramRun.Prints("""
            Main()
            {
                bool[] flags = [true, false, true, false];
                Array.Sort(flags);
                str shown = "";
                loop (bool f in flags)
                    shown = shown + (f ? "1" : "0");
                Console.WriteLine(shown + " " + false.CompareTo(true) + " " + true.CompareTo(false) + " " + true.CompareTo(true));
            }
            """);
        Check("a bool array sorts false first, and CompareTo says it", printed == "0011 -1 1 0\n", printed);
    }

    [Fact]
    public void System_Core_writes_its_core_types_in_lower_case()
    {
        var compiled = Antril.Binding.AntrilCompiler.Compile(CoreLibrary.Sources.ToList(), "Core");
        var said = compiled.Diagnostics.Where(d => d.Code == "AN1435").Select(d => d.ToString()).ToList();
        Check("no AN1435 in System.Core", said.Count == 0, $"{said.Count}: " + string.Join("\n", said.Take(10)));
    }

    [Fact]
    public void A_derived_member_is_warned_where_the_type_is_written()
    {
        const string Source = "public interface I<T> { derive Echo(T x) : T { return x; } }\npublic class C : I<Int32> { public: new() { } }\nMain() { Console.WriteLine(new C().Echo(4)); }";
        var compiled = ProgramRun.Compile(Source);
        var said = compiled.Diagnostics.Where(d => d.Code == "AN1435").ToList();
        string text = "import System;\n" + Source;
        Check("it compiles", compiled.Success, ProgramRun.Said(compiled));
        Check("every fix is on a written Int32", said.Count > 0 && said.SelectMany(d => d.Fixes).All(f => text.Substring(f.Span.Start, f.Span.Length) == "Int32"), string.Join("; ", said));
    }
}
