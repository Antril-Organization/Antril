using System.Text.RegularExpressions;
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

    /// <summary>
    /// With LLVM, what changed is made again and nothing else: after each change of a program, the objects are the very ones
    /// a build from nothing makes, and only some of them are new.
    /// </summary>
    [Fact]
    public void Only_the_code_that_changed_is_made_again()
    {
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "project.queen"), "queen 1.0;\n\nchunk PROJ:\n   name: Kept,\n   type: exe,\n   version: v1.0\n");
        string source = Path.Combine(root, "Program.ant");
        const string Program = """
            import System;
            import System.Collections;
            import System.Net;
            import System.Text;

            class Shape { public: virtual Area() : f64 => 0.0; }
            class Square : Shape { f64 side; public: new(f64 side) { this.side = side; } override Area() : f64 => side * side; }
            class Note : IJson<Note> { public: str Title; i32 Stars; new() { Title = ""; } }

            static class Kept { public: static i32 α = 1; static i32 β = 2; }

            Twice(i32 n) : i32 => n * 2;
            Alpha(i32 n) { Kept.α += n; }
            Beta(i32 n) { Kept.β += n; }

            Main(str[] args)
            {
                if (args.Length > 0) // never: so that there is code of some size
                    Console.WriteLine(HttpClient.Get(args[0]).Body);
                Dictionary<str, i32> seen = new Dictionary<str, i32>();
                loop (str word in "one two one three".Split(' '))
                    seen[word] = seen.ContainsKey(word) ? seen[word] + 1 : 1;
                Note note = Json.Deserialize<Note>("{\"Title\":\"hi\",\"Stars\":4}");
                Shape shape = new Square(3.0);
                try { Int32.Parse("x"); }
                catch (FormatException e) { Console.WriteLine("caught"); }
                any kept = note;
                Alpha(note.Stars);
                Beta(note.Stars * 10);
                if (Kept.α != 5 || Kept.β != 42)
                    Console.WriteLine("mixed up");
                Console.WriteLine(seen["one"] + " " + note.Title + " " + Twice(note.Stars) + " " + shape.Area() + " " + (kept is Note) + " " + (kept is Shape));
            }

            """;
        (string What, string Source, string Prints)[] changes =
        [
            ("a number", Program.Replace("n * 2", "n * 3"), "2 hi 12 9 true false"),
            ("a text", Program.Replace("\"caught\"", "\"it was caught\""), "2 hi 8 9 true false"),
            ("a function", Program.Replace("Twice(note.Stars)", "Twice(More(note.Stars))") + "More(i32 n) : i32 => n + 1;\n", "2 hi 10 9 true false"),
            ("a class in the middle of the others", Program.Replace("class Square : Shape", "class Circle : Shape { public: override Area() : f64 => 5.0; }\nclass Square : Shape")
                .Replace("new Square(3.0)", "new Circle()"), "2 hi 8 5 true false"),
            ("another instance of a generic type", Program.Replace("any kept = note;", "any kept = note; List<i16> few = new List<i16>(); few.Add(7); Console.WriteLine(few[0]);"), "2 hi 8 9 true false"),
            ("what it was", Program, "2 hi 8 9 true false"),
        ];
        foreach (string level in (string[])["-O2", "-O0"])
        {
            string data = Path.Combine(root, "data" + level), clean = Path.Combine(root, "clean" + level);
            int made = -1;
            Dictionary<string, byte[]> Build(string what, string folder, string text, string prints)
            {
                File.WriteAllText(source, text);
                var (code, said) = LarvaCommand.RunAsGiven(new Dictionary<string, string> { ["LARVA_DATA"] = folder }, root, "build", "--backend", "llvm", level, "--timings");
                Check($"{level}, {what}: builds", code == 0, said);
                made = Regex.Match(said, @"(\d+) of \d+ objects made") is { Success: true } count ? int.Parse(count.Groups[1].Value) : -1;
                if (code != 0)
                    return [];
                string shown = LarvaCommand.Execute(Exe).Trim();
                Check($"{level}, {what}: the program", shown.EndsWith(prints, StringComparison.Ordinal) && !shown.Contains("mixed up"), shown);
                return Directory.EnumerateFiles(Path.Combine(folder, "cache", "builds"), "*", SearchOption.AllDirectories)
                    .Where(f => Path.GetFileName(Path.GetDirectoryName(f)) == "objects").ToDictionary(f => Path.GetFileName(f), File.ReadAllBytes);
            }
            var before = Build("the first time", data, Program, "2 hi 8 9 true false");
            Check($"{level}: several objects", before.Count > 8, $"{before.Count}");
            foreach (var (what, text, prints) in level == "-O2" ? changes : changes[..4])
            {
                var after = Build(what, data, text, prints);
                int madeAgain = made;
                // Only what is kept of builds goes: the compiled System.Core and runtime are not made here.
                string builds = Path.Combine(clean, "cache", "builds");
                if (!Directory.Exists(clean))
                {
                    foreach (string file in Directory.EnumerateFiles(data, "*", SearchOption.AllDirectories))
                    {
                        string copy = Path.Combine(clean, Path.GetRelativePath(data, file));
                        Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                        File.Copy(file, copy);
                    }
                }
                Directory.Delete(builds, true);
                var whole = Build(what + ", from nothing", clean, text, prints);
                Check($"{level}, {what}: the objects of a build from nothing", whole.All(o => after.TryGetValue(o.Key, out var same) && same.AsSpan().SequenceEqual(o.Value)),
                    $"{whole.Count(o => !after.ContainsKey(o.Key))} of {whole.Count} are not there");
                int changed = whole.Count(o => !before.ContainsKey(o.Key));
                Check($"{level}, {what}: only what changed is made", madeAgain == changed && (what == "what it was" ? changed == 0 : changed > 0 && changed < whole.Count),
                    $"{madeAgain} made, {changed} changed of {whole.Count}");
                before = after;
            }
            string[] runtimes = Directory.GetFiles(Path.Combine(data, "toolchain"), "larva_rt-*");
            Check($"{level}: the runtime is compiled once", runtimes.Length == 1, string.Join(", ", runtimes.Select(Path.GetFileName)));

            // An object that is not what was written (a full disk, another program) is not linked: it is made again.
            int damaged = 0;
            foreach (string kept in Directory.EnumerateFiles(Path.Combine(data, "cache", "builds"), "*", SearchOption.AllDirectories)
                .Where(f => Path.GetFileName(Path.GetDirectoryName(f)) == "objects").ToList())
            {
                byte[] bytes = File.ReadAllBytes(kept);
                if (damaged++ % 2 == 0)
                    bytes[bytes.Length / 2] ^= 0xFF;
                else
                    (bytes[0], bytes[1], bytes[2], bytes[3]) = (0xFF, 0xFF, 0xFF, 0x7F); // its length
                File.WriteAllBytes(kept, bytes);
            }
            string other = Program.Replace("n * 2", "n * 4");
            var mended = Build("with damaged objects", data, other, "2 hi 16 9 true false");
            int madeOfDamaged = made;
            Directory.Delete(Path.Combine(clean, "cache", "builds"), true);
            var sound = Build("the same from nothing", clean, other, "2 hi 16 9 true false");
            Check($"{level}: every damaged object is made again", madeOfDamaged == sound.Count && sound.All(o => mended.TryGetValue(o.Key, out var same) && same.AsSpan().SequenceEqual(o.Value)),
                $"{madeOfDamaged} made of {sound.Count}");
        }
    }
}
