namespace Antril.Tests;

/// <summary>
/// `exception X : Base`: Base derives from System.Exception wherever it is declared, before X or after it (D2: the
/// decompiler writes System.Core's InvalidDataException, an IOException, that way).
/// </summary>
public sealed class ExceptionBaseTests : CheckedTest
{
    [Fact]
    public void An_exception_may_derive_from_one_declared_after_it()
    {
        const string source = """
            public exception Corrupt : Storage { public: new(str message) : base(message) { } }
            public class Storage : Exception { public: new(str message) : base(message) { } }

            Main() : i32
            {
                try { throw new CorruptException("bad block"); }
                catch (Storage e) { Console.WriteLine("storage: " + e.Message); }
                return 0;
            }
            """;
        var compiled = ProgramRun.Compile(source);
        Check("it compiles", compiled.Success, ProgramRun.Said(compiled));
        if (compiled.Success)
        {
            string printed = ProgramRun.Prints(source);
            Check("the base catches it", printed == "storage: bad block\n", printed);
        }
    }

    [Fact]
    public void An_exception_whose_base_is_no_exception_is_said()
    {
        var compiled = ProgramRun.Compile("public exception Corrupt : Plain { }\npublic class Plain { }\n");
        Check("AN1096", compiled.Diagnostics.Any(d => d.Code == "AN1096" && d.Message.Contains("not `Plain`")), ProgramRun.Said(compiled));
    }
}
