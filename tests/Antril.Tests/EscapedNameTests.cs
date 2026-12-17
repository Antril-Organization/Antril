namespace Antril.Tests;

/// <summary>
/// Names written escaped (`@match`, `@class`: D1) and the words kept for after 0.9.5 (`lock`, `using`, `defer`, `match`:
/// D1, D10). Unescaped, such a word as a name is warned (AN0045, with `@word` as its fix) and still compiles; as the
/// statement it will start, it is said (AN0046).
/// </summary>
public sealed class EscapedNameTests : CheckedTest
{
    [Fact]
    public void An_escaped_word_is_a_name()
    {
        const string source = """
            F(i32 @match, i32 @class) : i32 => @match * 10 + @class;
            Main() : i32
            {
                i32 @lock = 4, @if = 2;
                Console.WriteLine(F(@lock, @if));
                return 0;
            }
            """;
        var compiled = ProgramRun.Compile(source);
        Check("no diagnostic", compiled.Success && compiled.Diagnostics.Count == 0, ProgramRun.Said(compiled));
        string printed = ProgramRun.Prints(source);
        Check("it runs", printed == "42\n", printed);
    }

    [Fact]
    public void A_kept_word_as_a_name_is_warned_with_its_fix()
    {
        var compiled = ProgramRun.Compile("F(i32 match) : i32 => match + 1;");
        Check("it compiles", compiled.Success, ProgramRun.Said(compiled));
        var warned = compiled.Diagnostics.Where(d => d.Code == "AN0045").ToList();
        Check("both uses warned", warned.Count == 2 && warned.All(d => !d.IsError), ProgramRun.Said(compiled));
        Check("the fix writes @match", warned.All(d => d.Fixes.Any(f => f.Text == "@match")), ProgramRun.Said(compiled));
    }

    [Fact]
    public void A_statement_kept_for_later_is_said()
    {
        foreach (var (statement, word) in new[]
        {
            ("lock (this) { Console.WriteLine(1); }", "lock"),
            ("using (any r = 1) { Console.WriteLine(1); }", "using"),
            ("defer { Console.WriteLine(1); }", "defer"),
        })
        {
            var compiled = ProgramRun.Compile($"public class C {{ public: M() {{ {statement} }} }}");
            var said = compiled.Diagnostics.Where(d => d.Code == "AN0046").ToList();
            Check($"{word}: AN0046", said.Count == 1 && said[0].Message.StartsWith($"`{word}` comes in a later version", StringComparison.Ordinal), ProgramRun.Said(compiled));
            Check($"{word}: not warned as a name too", compiled.Diagnostics.All(d => d.Code != "AN0045"), ProgramRun.Said(compiled));
        }
    }
}
