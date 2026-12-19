using Larva.Testing;

namespace Antril.Tests;

/// <summary>What <c>larva build</c> keeps of the last build: nothing is done again when nothing changed, and everything that counts is when it did.</summary>
public sealed class BuildCacheTests : CheckedTest
{
    private readonly string root = TestEnvironment.TempFolder("build-cache");

    public override void Dispose()
    {
        if (Directory.Exists(root))
            Directory.Delete(root, true);
        base.Dispose();
    }

    private string Exe => Path.Combine(root, "bin", Platform.Exe("Kept"));

    private void Built(string what, bool unchanged, string prints, params string[] options)
    {
        var (code, text) = LarvaCommand.RunAsGiven(null, root, ["build", .. options]);
        Check($"{what}: {(unchanged ? "nothing done" : "built again")}", code == 0 && text.Contains(", unchanged") == unchanged, text);
        Check($"{what}: the warning is told again", text.Contains("warning AN1434"), text);
        string shown = LarvaCommand.Execute(Exe).Trim();
        Check($"{what}: the program", shown == prints, shown);
    }

    [Fact]
    public void A_build_is_done_again_only_when_something_changed()
    {
        Directory.CreateDirectory(root);
        string project = Path.Combine(root, "project.queen"), source = Path.Combine(root, "Program.ant"), data = Path.Combine(root, "note.txt");
        File.WriteAllText(project, "queen 1.0;\n\nchunk PROJ:\n   name: Kept,\n   type: exe,\n   version: v1.0\n\nchunk RESOURCES:\n   embed: note.txt\n");
        File.WriteAllText(data, "one");
        const string Program = "import System;\nstatic class Odd\n{\n    public static One() : i32 => 1;\n}\nMain()\n{\n    Console.WriteLine(\"first\");\n}\n";
        File.WriteAllText(source, Program);

        Built("the first time", false, "first");
        Built("as it was", true, "first");
        File.SetLastWriteTimeUtc(source, DateTime.UtcNow);
        Built("a new date on the same text", true, "first");
        File.WriteAllText(source, Program.Replace("first", "second"));
        Built("another text", false, "second");
        File.WriteAllText(data, "two");
        Built("another resource", false, "second");
        Built("that again", true, "second");
        File.WriteAllText(Path.Combine(root, "More.ant"), "public class More { }\n");
        Built("one more source", false, "second");
        File.Delete(Exe);
        Built("without its program", false, "second");
        Built("asked to", false, "second", "--rebuild");
        Built("another back end", false, "second", "--backend", "llvm", "-O1");
        Built("the same one", true, "second", "--backend", "llvm", "-O1");

        // What fails is not kept, and does not hide behind what was.
        File.WriteAllText(source, Program.Replace("Console", "Nothing"));
        foreach (string time in (string[])["once", "twice"])
        {
            var (code, text) = LarvaCommand.RunAsGiven(null, root, "build");
            Check($"an error told {time}", code == 1 && text.Contains("error AN"), text);
        }
        File.WriteAllText(source, Program);
        Built("mended", false, "first");
    }
}
