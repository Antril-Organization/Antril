namespace Antril.Tests;

/// <summary>
/// A member of a static class is static without saying it (D6): `static` written there is warned (AN1434) with the fix
/// that takes it out, and the class compiles either way.
/// </summary>
public sealed class StaticMemberTests : CheckedTest
{
    private const string Tools = """
        public static class Tools
        {
            public:
                Twice(i32 n) : i32 => n * 2;
                static Thrice(i32 n) : i32 => n * 3;
                static i32 Count;
                static i32 Size { get => 3; }
                const i32 Limit = 9;
        }
        Main() { Console.WriteLine(Tools.Twice(2) + Tools.Thrice(2) + Tools.Size + Tools.Limit); }
        """;

    [Fact]
    public void Static_written_in_a_static_class_is_warned_with_its_fix()
    {
        var compiled = ProgramRun.Compile(Tools);
        Check("it compiles", compiled.Success, ProgramRun.Said(compiled));
        var said = compiled.Diagnostics.Where(d => d.Code == "AN1434").ToList();
        Check("the three members that write static, and only them, as warnings", said.Count == 3 && said.All(d => !d.IsError), ProgramRun.Said(compiled));
        Check("the message names the member and the class", said.Any(d => d.Message.StartsWith("`Thrice` is a member of the static class `Tools`", StringComparison.Ordinal)), ProgramRun.Said(compiled));
        // Each fix takes out `static ` (the word and the space after it).
        string fixedText = said.SelectMany(d => d.Fixes).OrderByDescending(f => f.Span.Start)
            .Aggregate("import System;\n" + Tools, (text, fix) => text.Remove(fix.Span.Start, fix.Span.Length).Insert(fix.Span.Start, fix.Text));
        Check("the fixes leave no static in Tools", !fixedText.Contains("static Thrice") && !fixedText.Contains("static i32"), fixedText);
        var again = ProgramRun.Compile(fixedText["import System;\n".Length..]);
        Check("and the fixed class compiles without the warning", again.Success && again.Diagnostics.All(d => d.Code != "AN1434"), ProgramRun.Said(again));
        string printed = ProgramRun.Prints(Tools);
        Check("its members are static either way", printed == "22\n", printed);
    }

    [Fact]
    public void System_Core_does_not_write_static_in_its_static_classes()
    {
        var compiled = Antril.Binding.AntrilCompiler.Compile(CoreLibrary.Sources.ToList(), "Core");
        var said = compiled.Diagnostics.Where(d => d.Code == "AN1434").Select(d => d.ToString()).ToList();
        Check("no AN1434 in System.Core", said.Count == 0, $"{said.Count}: " + string.Join("\n", said.Take(10)));
    }
}
