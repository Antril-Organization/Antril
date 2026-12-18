using System.Text.Json.Nodes;
using Antril.Pack;

namespace Antril.Tests;

/// <summary>
/// The language pack as larva talks to it: one JSON request in (<c>{"method", "params"}</c>), one answer out
/// (<c>{"result"}</c> or <c>{"error"}</c>). Every request of the protocol, with what it answers and what it refuses.
/// </summary>
public sealed class LanguageProtocolTests : CheckedTest
{
    private readonly string root = TestEnvironment.TempFolder("protocol");
    private readonly AntrilLanguage language = new();
    private string? corePath;

    private JsonObject Handle(string method, JsonObject? parameters = null) =>
        language.Handle(new JsonObject { ["method"] = method, ["params"] = parameters ?? [] });

    /// <summary>The request's result; a refusal fails the test with what was said.</summary>
    private JsonNode? Ask(string method, JsonObject? parameters = null)
    {
        var answer = Handle(method, parameters);
        if (answer["error"] is { } error)
            throw new InvalidOperationException($"{method}: {error.GetValue<string>()}");
        return answer["result"];
    }

    private string Refused(string method, JsonObject? parameters = null) => Handle(method, parameters)["error"]?.GetValue<string>() ?? "";

    /// <summary>System.Core as a file, the way a project's libraries are given.</summary>
    private JsonObject Core()
    {
        if (corePath is null)
        {
            corePath = Path.Combine(root, "System.Core.lva");
            File.WriteAllBytes(corePath, CoreLibrary.Lva);
        }
        return new JsonObject { ["path"] = corePath };
    }

    private static JsonObject Text(string path, string text) => new() { ["path"] = path, ["text"] = text };

    private JsonObject Compiled(string name, string text, JsonObject? more = null)
    {
        var parameters = new JsonObject { ["name"] = name, ["sources"] = new JsonArray(Text(Path.Combine(root, name + ".ant"), text)), ["references"] = new JsonArray(Core()) };
        foreach (var (key, value) in more ?? [])
            parameters[key] = value?.DeepClone();
        return (JsonObject)Ask("compile", parameters)!;
    }

    private static string Diagnostics(JsonObject compiled) => string.Join("; ", (compiled["diagnostics"] as JsonArray ?? []).Select(d => d!["text"]!.GetValue<string>()));

    [Fact]
    public void Info_says_what_the_language_is_and_an_unknown_request_is_refused()
    {
        var info = (JsonObject)Ask("info")!;
        Check("info: the name, the requests' version and the files it reads", info["name"]!.GetValue<string>() == "antril" && info["abi"]!.GetValue<int>() == AntrilLanguage.Abi
            && (info["extensions"] as JsonArray)!.Select(e => e!.GetValue<string>()).SequenceEqual([".ant"]), info.ToJsonString());
        var keywords = (info["keywords"] as JsonArray)!.Select(k => k!.GetValue<string>()).ToList();
        Check("info: the keywords, in order", keywords.Contains("class") && keywords.Contains("loop") && keywords.SequenceEqual(keywords.Order(StringComparer.Ordinal)));
        var types = (info["tokenTypes"] as JsonArray)!.Select(k => k!.GetValue<string>()).ToList();
        Check("info: the editor's token legend", types.Contains("class") && types.Contains("enumMember") && types.Contains("bitflags")
            && (info["tokenModifiers"] as JsonArray)!.Count == 4, string.Join(" ", types));

        Check("a request the pack does not know is refused by its name", Refused("lsp.rename") == "antril: no request `lsp.rename`", Refused("lsp.rename"));
        Check("a request with no method is refused the same way", language.Handle([])["error"]?.GetValue<string>() == "antril: no request ``");
        Check("an assembly needs a path or its bytes", Refused("source", new JsonObject { ["assembly"] = new JsonObject() }) == "antril: an assembly needs `path` or `data`",
            Refused("source", new JsonObject { ["assembly"] = new JsonObject() }));
        string missing = Path.Combine(root, "none.lva");
        Check("an assembly that is not there is said so", Refused("source", new JsonObject { ["assembly"] = new JsonObject { ["path"] = missing } }) == $"{missing} not found");
        // What is no mistake of the request (a bug of the pack, bytes that are no assembly) comes back whole, never thrown.
        string broken = Refused("source", new JsonObject { ["assembly"] = new JsonObject { ["data"] = Convert.ToBase64String([1, 2, 3, 4]) } });
        Check("bytes that are no assembly are refused in one line", broken.StartsWith("cannot read an assembly: ", StringComparison.Ordinal) && !broken.Contains('\n'), broken);
        string junk = Path.Combine(root, "Junk.lva");
        File.WriteAllText(junk, "junk");
        string unread = Refused("source", new JsonObject { ["assembly"] = new JsonObject { ["path"] = junk } });
        Check("and so is a file that is no assembly, by its name", unread.StartsWith($"cannot read {junk}: ", StringComparison.Ordinal) && !unread.Contains('\n'), unread);
    }

    [Fact]
    public void Compile_gives_the_assembly_or_the_diagnostics()
    {
        var good = Compiled("Good", "import System;\nMain() : i32 { Console.WriteLine(\"hi\"); return 0; }");
        Check("a program compiles to an assembly, with how long each phase took", good["assembly"] is not null && (good["diagnostics"] as JsonArray)!.Count == 0
            && good["types"]!.GetValue<int>() >= 1 && (good["timings"] as JsonObject)!.Count > 0, Diagnostics(good));

        var bad = Compiled("Bad", "Main() : i32 {\n  return missing;\n}");
        var first = (bad["diagnostics"] as JsonArray)!.FirstOrDefault() as JsonObject;
        Check("a mistake: no assembly, and the diagnostic with its code and place", bad["assembly"] is null && first is not null && first["error"]!.GetValue<bool>()
            && first["code"]!.GetValue<string>().StartsWith("AN", StringComparison.Ordinal) && first["line"]!.GetValue<int>() == 2 && first["column"]!.GetValue<int>() == 10
            && first["file"]!.GetValue<string>().EndsWith("Bad.ant", StringComparison.Ordinal) && first["text"]!.GetValue<string>().Contains("missing"), Diagnostics(bad));

        // The other place a mistake is about: a note under it, and the editor's related information, with that file's URI.
        string one = Path.Combine(root, "One.ant"), two = Path.Combine(root, "Two.ant");
        File.WriteAllText(one, "public interface IArea { Area() : i32; }");
        const string shape = "public class Shape : IArea { }";
        var noted = (JsonObject)Ask("compile", new JsonObject { ["name"] = "Noted", ["sources"] = new JsonArray(new JsonObject { ["path"] = one }, Text(two, shape)), ["references"] = new JsonArray(Core()) })!;
        Check("the command line gets the other place as a note", Diagnostics(noted).EndsWith($"\n  {one}(1,26): note: `IArea` asks for it here", StringComparison.Ordinal), Diagnostics(noted));
        var related = Analyze("file:///two.ant", two, shape, new JsonObject { ["others"] = new JsonArray(one) }).FirstOrDefault()?["relatedInformation"]?[0];
        Check("the editor gets the other file's place", related?["location"]?["uri"]?.GetValue<string>() == new Uri(one).AbsoluteUri
            && related["location"]!["range"]!["start"]!["character"]!.GetValue<int>() == 25, related?.ToJsonString() ?? "none");

        // A source given by its path alone is read from disk.
        string onDisk = Path.Combine(root, "Disk.ant");
        File.WriteAllText(onDisk, "Twice(i32 n) : i32 => n * 2;");
        var disk = (JsonObject)Ask("compile", new JsonObject { ["name"] = "Disk", ["sources"] = new JsonArray(new JsonObject { ["path"] = onDisk }), ["references"] = new JsonArray(Core()) })!;
        Check("a source with no text is read from its file", disk["assembly"] is not null, Diagnostics(disk));

        // A library names its files by folder and file, wherever it was built.
        var library = Compiled("Lib", "public class Thing { }", new JsonObject { ["library"] = true });
        var read = Larva.Hir.Encoding.LvaFormat.Read(Convert.FromBase64String(library["assembly"]!.GetValue<string>()));
        Check("a library's files are named by their folder and file", read.Files.Count == 1 && read.Files[0] == Path.GetFileName(root) + "/Lib.ant", string.Join(" ", read.Files));

        var resources = Compiled("Res", "Main() : i32 => 0;", new JsonObject { ["resources"] = new JsonArray(new JsonObject { ["name"] = "logo.png", ["data"] = Convert.ToBase64String([7, 8, 9]) }) });
        var withResource = Larva.Hir.Encoding.LvaFormat.Read(Convert.FromBase64String(resources["assembly"]!.GetValue<string>()));
        Check("resources go into the assembly", withResource.Resources.Count == 1 && withResource.Resources[0].Name == "logo.png" && withResource.Resources[0].Data.SequenceEqual(new byte[] { 7, 8, 9 }));
    }

    [Fact]
    public void A_compiled_library_s_functions_and_fields_of_a_namespace_are_seen_by_who_imports_it()
    {
        var library = Compiled("Raw", "into namespace Raw { public Peek(i32 v) : i32 => v + 1; public const i32 Limit = 40; Hidden() : i32 => 0; public static class K { public: Two() : i32 => 2; } }",
            new JsonObject { ["library"] = true });
        Check("the library compiles", library["assembly"] is not null, Diagnostics(library));
        JsonObject Using(string name, string text) => Compiled(name, text, new JsonObject { ["references"] = new JsonArray(Core(), new JsonObject { ["data"] = library["assembly"]!.GetValue<string>() }) });

        var imported = Using("Imports", "import Raw;\nMain() : i32 => Peek(4) + K.Two() + Limit;");
        Check("a function and a constant of an imported namespace, by their names", imported["assembly"] is not null, Diagnostics(imported));
        var qualified = Using("Qualifies", "Main() : i32 => Raw.Peek(4) + Raw.Limit;");
        Check("and by the namespace's name", qualified["assembly"] is not null, Diagnostics(qualified));
        // The program adds to the same namespace: its own functions and the library's are both there.
        var extended = Using("Extends", "import Raw;\ninto namespace Raw { public Poke(i32 v) : i32 => Peek(v) * 2; }\nMain() : i32 => Poke(1) + Peek(2) + Raw.Poke(3);");
        Check("a program that declares functions in the library's namespace sees both", extended["assembly"] is not null, Diagnostics(extended));
        var hidden = Using("Hides", "import Raw;\nMain() : i32 => Hidden();");
        Check("what the library keeps to itself stays hidden", hidden["assembly"] is null && Diagnostics(hidden).Contains("AN1401"), Diagnostics(hidden));
        // A library with a Main of its own does not make the program have two.
        var withMain = Compiled("Tool", "public Main() : i32 => 1; public Help() : i32 => 2;", new JsonObject { ["library"] = true });
        var second = Compiled("Second", "Main() : i32 => Help();", new JsonObject { ["references"] = new JsonArray(Core(), new JsonObject { ["data"] = withMain["assembly"]!.GetValue<string>() }) });
        Check("a library's Main is not the program's", second["assembly"] is not null, Diagnostics(second));
    }

    [Fact]
    public void Compile_follows_what_the_project_sets()
    {
        const string pointers = "unsafe Peek(i32* p) : i32 => *p;";
        Check("unsafe code is allowed unless the project denies it", Compiled("Allowed", pointers)["assembly"] is not null);
        var denied = Compiled("Denied", pointers, new JsonObject { ["options"] = new JsonObject { ["unsafe"] = false } });
        Check("`unsafe: deny`: unsafe code is an error that says the project denies it", denied["assembly"] is null && Diagnostics(denied).Contains("AN1104") && Diagnostics(denied).Contains("this project denies unsafe code"),
            Diagnostics(denied));
        // Denied for the project's own files only: a dependency's source keeps what it allows.
        var elsewhere = Compiled("Elsewhere", pointers, new JsonObject { ["options"] = new JsonObject { ["unsafe"] = false, ["safe"] = new JsonArray(Path.Combine(root, "Other.ant")) } });
        Check("`unsafe: deny` applies to the files it names", elsewhere["assembly"] is not null, Diagnostics(elsewhere));
        var own = Compiled("Own", pointers, new JsonObject { ["options"] = new JsonObject { ["unsafe"] = false, ["safe"] = new JsonArray(Path.Combine(root, "Own.ant")) } });
        Check("and to this file when it is one of them", own["assembly"] is null && Diagnostics(own).Contains("AN1104"), Diagnostics(own));

        const string borrow = "Read(&i32 n) : i32 => n;";
        Check("borrows are allowed while the borrow checker is on", Compiled("Borrows", borrow)["assembly"] is not null);
        var unchecked_ = Compiled("NoBorrows", borrow, new JsonObject { ["options"] = new JsonObject { ["borrows"] = false } });
        Check("with the borrow checker off a borrow is an error", unchecked_["assembly"] is null, Diagnostics(unchecked_));

        // `access.default: public`: what says no access is public, so another assembly sees it.
        const string plain = "class Open { Count() : i32 => 1; }";
        var asWritten = Larva.Hir.Encoding.LvaFormat.Read(Convert.FromBase64String(Compiled("Plain", plain)["assembly"]!.GetValue<string>()));
        var opened = Larva.Hir.Encoding.LvaFormat.Read(Convert.FromBase64String(Compiled("Opened", plain, new JsonObject { ["options"] = new JsonObject { ["access"] = "public" } })["assembly"]!.GetValue<string>()));
        Check("`access.default` is the access of what says none", asWritten.Types.First(t => t.Name == "Open").Access != Larva.Hir.Access.Public
            && opened.Types.First(t => t.Name == "Open").Access == Larva.Hir.Access.Public, $"{asWritten.Types.First(t => t.Name == "Open").Access} / {opened.Types.First(t => t.Name == "Open").Access}");
    }

    [Fact]
    public void Source_writes_an_assembly_as_files_and_catalog_answers_larva_types()
    {
        var compiled = Compiled("Shapes", "into namespace Shapes { public class Circle { public: f64 Radius; Area() : f64 => Radius * Radius * 3.0; } public enum Side { Left, Right } class Hidden { } }\npublic Twice(i32 n) : i32 => n * 2;");
        var assembly = new JsonObject { ["data"] = compiled["assembly"]!.GetValue<string>() };

        var one = (JsonObject)Ask("source", new JsonObject { ["assembly"] = assembly.DeepClone(), ["references"] = new JsonArray(Core()), ["defaultFile"] = "All.ant" })!["files"]!;
        string all = one["All.ant"]?.GetValue<string>() ?? "";
        Check("an assembly as one file: its public types, with their members", one.Count == 1 && all.Contains("class Circle") && all.Contains("Area() : f64") && all.Contains("enum Side")
            && all.Contains("Twice(i32 n) : i32") && !all.Contains("Hidden"), all);
        Check("what is in no namespace is written in none", all.Contains("\nTwice(i32 n) : i32") && !all.Contains("Global"), all);
        Check("the file compiles to the same declarations", Compiled("Whole", all)["types"]!.GetValue<int>() == compiled["types"]!.GetValue<int>() - 1, Diagnostics(Compiled("Whole", all)));
        Check("and it says where it came from", all.Contains("(decompiled from Larva HIR)"), all);

        var split = (JsonObject)Ask("source", new JsonObject
        {
            ["assembly"] = assembly.DeepClone(), ["references"] = new JsonArray(Core()), ["defaultFile"] = "Rest.ant", ["nonPublic"] = true, ["header"] = false,
            ["files"] = new JsonObject { ["Shapes.Circle"] = "Circle.ant" },
        })!["files"]!;
        string circle = split["Circle.ant"]?.GetValue<string>() ?? "", rest = split["Rest.ant"]?.GetValue<string>() ?? "";
        Check("each type goes to the file it is given, the rest to the default one", split.Count == 2 && circle.Contains("class Circle") && !circle.Contains("enum Side") && rest.Contains("enum Side"), circle + "\n--\n" + rest);
        Check("non-public types are written when asked, and source to work on does not say it was decompiled", rest.Contains("Hidden") && !circle.Contains("decompiled") && !rest.Contains("decompiled"), rest);
        Check("the result compiles again", Compiled("Again", circle)["assembly"] is not null, Diagnostics(Compiled("Again", circle)));

        JsonObject Catalog(string command, params string[] words) => (JsonObject)Ask("catalog", new JsonObject
        {
            ["command"] = command, ["words"] = new JsonArray([.. words.Select(w => (JsonNode)w)]), ["assemblies"] = new JsonArray(Core(), assembly.DeepClone()),
        })!;
        var types = Catalog("types", "Shapes");
        Check("catalog types: the types of a namespace", types["exit"]!.GetValue<int>() == 0 && types["output"]!.GetValue<string>().Contains("Circle") && types["output"]!.GetValue<string>().Contains("Side"),
            types.ToJsonString());
        var show = Catalog("show", "Shapes.Circle");
        Check("catalog show: a type as source", show["exit"]!.GetValue<int>() == 0 && show["output"]!.GetValue<string>().Contains("Area() : f64"), show.ToJsonString());
        var search = Catalog("search", "Twice");
        Check("catalog search: what has that name", search["exit"]!.GetValue<int>() == 0 && search["output"]!.GetValue<string>().Contains("Twice"), search.ToJsonString());
        var none = Catalog("show", "Shapes.Square");
        Check("catalog show of a type that is not there: an error and an exit code", none["exit"]!.GetValue<int>() != 0 && none["error"]!.GetValue<string>().Contains("Shapes.Square"), none.ToJsonString());
    }

    private const string Document = """
        import System;

        /// A point of the plane.
        class Point
        {
        public:
            i32 X;
            i32 Y;
            new(i32 x, i32 y) { X = x; Y = y; }
            /// How far along both axes.
            Sum() : i32 => X + Y;
            Scaled(i32 by, i32 over) : Point => new Point(X * by / over, Y * by / over);
        }

        enum Color { Red, Green }

        Main() : i32
        {
            Point p = new Point(1, 2);
            Console.WriteLine(p.Sum());
            Point q = p.Scaled(2, 1);
            Color c = Color.Green;
            return q.
        }
        """;

    private JsonObject Workspace(string key = "main", JsonObject? more = null)
    {
        var workspace = new JsonObject { ["key"] = key, ["references"] = new JsonArray(Core()) };
        foreach (var (name, value) in more ?? [])
            workspace[name] = value?.DeepClone();
        return workspace;
    }

    private JsonArray Analyze(string uri, string path, string text, JsonObject? more = null, JsonObject? workspace = null)
    {
        var parameters = new JsonObject { ["uri"] = uri, ["path"] = path, ["text"] = text, ["workspace"] = workspace ?? Workspace() };
        foreach (var (name, value) in more ?? [])
            parameters[name] = value?.DeepClone();
        return (JsonArray)Ask("lsp.analyze", parameters)!;
    }

    /// <summary>The request at where <paramref name="before"/> ends in the text (its <paramref name="occurrence"/>-th place).</summary>
    private JsonNode? At(string method, string uri, string text, string before, int occurrence = 1)
    {
        int at = -1;
        for (int i = 0; i < occurrence; i++)
            at = text.IndexOf(before, at + 1, StringComparison.Ordinal);
        string upTo = text[..(at + before.Length)];
        int line = upTo.Count(c => c == '\n');
        return Ask(method, new JsonObject { ["uri"] = uri, ["line"] = line, ["character"] = upTo.Length - (upTo.LastIndexOf('\n') + 1) });
    }

    [Fact]
    public void The_editor_s_requests_over_a_document()
    {
        string text = Document.Replace("\r", "");
        string path = Path.Combine(root, "doc.ant");
        const string uri = "file:///doc.ant";
        File.WriteAllText(path, text);
        // A library that came compiled, its source nowhere on this machine.
        var ghost = Compiled("Ghost", "into namespace Ghosts { public class Phantom { } class PhantomSecret { } }", new JsonObject { ["library"] = true });
        var withGhost = Workspace("ghost", new JsonObject { ["references"] = new JsonArray(Core(), new JsonObject { ["data"] = ghost["assembly"]!.GetValue<string>() }) });
        var problems = Analyze(uri, path, text, workspace: withGhost);
        var problem = problems.FirstOrDefault() as JsonObject;
        Check("analyze: the diagnostics as the editor shows them (range, severity, code, source)", problem is not null && problem["severity"]!.GetValue<int>() == 1
            && problem["source"]!.GetValue<string>() == "antril" && problem["code"]!.GetValue<string>().StartsWith("AN", StringComparison.Ordinal)
            && problem["range"]!["start"]!["line"]!.GetValue<int>() >= 23, problems.ToJsonString());

        var completion = (JsonObject)At("lsp.completion", uri, text, "return q.")!;
        var labels = (completion["items"] as JsonArray)!.Select(i => i!["label"]!.GetValue<string>()).ToList();
        var sum = (completion["items"] as JsonArray)!.FirstOrDefault(i => i!["label"]!.GetValue<string>() == "Sum");
        Check("completion after a dot: the members of the value's type", labels.Contains("X") && labels.Contains("Sum") && labels.Contains("Scaled") && !labels.Contains("Main"), string.Join(" ", labels));
        Check("a member comes with its kind, signature, documentation and the text it replaces", sum is not null && sum["kind"]!.GetValue<int>() == 2
            && sum["detail"]!.GetValue<string>().Contains("i32") && sum["documentation"]!["value"]!.GetValue<string>().Contains("How far")
            && sum["textEdit"]!["newText"]!.GetValue<string>() == "Sum" && sum["sortText"]!.GetValue<string>().Length == 6, sum?.ToJsonString() ?? "no Sum");

        var hover = At("lsp.hover", uri, text, "p.Su");
        Check("hover: the signature, as Antril, and the documentation", hover?["contents"]?["value"]?.GetValue<string>() is { } shown && shown.StartsWith("```antril\n", StringComparison.Ordinal)
            && shown.Contains("Sum() : i32") && shown.Contains("How far along both axes."), hover?.ToJsonString() ?? "none");
        Check("hover over nothing: none", At("lsp.hover", uri, text, "\n\n") is null);

        var definition = At("lsp.definition", uri, text, "p.Su");
        Check("definition of the program's own member: its file and place", definition?["file"]?.GetValue<string>() == path && definition["line"]!.GetValue<int>() == 10
            && definition["character"]!.GetValue<int>() == 4, definition?.ToJsonString() ?? "none");
        var library = At("lsp.definition", uri, text, "Console.Write");
        string decompiled = library?["decompiled"]?["text"]?.GetValue<string>() ?? "";
        Check("definition of a library's member: its type decompiled, opened at the member", library?["name"]?.GetValue<string>() == "WriteLine"
            && library["decompiled"]!["type"]!.GetValue<string>() == "System.Console" && library["decompiled"]!["assembly"]!.GetValue<string>() == "System.Core"
            && library["decompiled"]!["extension"]!.GetValue<string>() == ".ant" && decompiled.Contains("class Console")
            && decompiled[library["decompiled"]!["at"]!.GetValue<int>()..].StartsWith("WriteLine", StringComparison.Ordinal), (library?.ToJsonString() ?? "none")[..Math.Min(300, (library?.ToJsonString() ?? "none").Length)]);
        var marks = library?["decompiled"]?["tokens"] as JsonArray;
        var links = library?["decompiled"]?["links"] as JsonArray;
        Check("the decompiled text comes with its colors and its links to other types", marks is { Count: > 0 } && marks.Count % 4 == 0 && links is { Count: > 0 }
            && links.All(l => l!["type"] is not null && l["assembly"] is not null && l["offset"]!.GetValue<int>() + l["length"]!.GetValue<int>() <= decompiled.Length));
        Check("definition of nothing: none", At("lsp.definition", uri, text, "\n\n") is null);

        // References: every place a name means the symbol, its declaration too; the program's own symbols are renamable.
        string Places(JsonNode? found) => found?["places"] is JsonArray places
            ? string.Join(" ", places.Select(p => $"{p!["line"]}:{p["character"]}+{p["length"]}")) : "none";
        var field = At("lsp.references", uri, text, "Sum() : i32 => ");
        Check("references of a field: declared, and each use (in the constructor and both methods)",
            Places(field) == "6:8+1 8:24+1 10:19+1 11:50+1" && field!["renamable"]!.GetValue<bool>() && field["name"]!.GetValue<string>() == "X", field?.ToJsonString() ?? "none");
        var local = At("lsp.references", uri, text, "Console.WriteLine(");
        Check("references of a local: its declaration and its uses", Places(local) == "18:10+1 19:22+1 20:14+1", local?.ToJsonString() ?? "none");
        var outside = At("lsp.references", uri, text, "Console.Write");
        Check("a library's member: its uses here, and not renamable", outside?["renamable"]?.GetValue<bool>() == false && Places(outside) == "19:12+9", outside?.ToJsonString() ?? "none");
        var parameter = At("lsp.references", uri, text, "Scaled(i32 by, i32 over) : Point => new Point(X * ");
        Check("references of a parameter: its declaration and uses, not its function's name nor the other parameters", Places(parameter) == "11:15+2 11:54+2 11:69+2", parameter?.ToJsonString() ?? "none");
        Check("references of nothing: none", At("lsp.references", uri, text, "\n\n") is null);

        var signatures = At("lsp.signatures", uri, text, "p.Scaled(2, ");
        var signature = (signatures?["signatures"] as JsonArray)?.FirstOrDefault();
        Check("signatures inside a call: the function, its parameters and the one being written", signature?["label"]?.GetValue<string>().Contains("Scaled(i32 by, i32 over)") == true
            && (signature["parameters"] as JsonArray)!.Count == 2 && signatures!["activeParameter"]!.GetValue<int>() == 1 && signatures["activeSignature"]!.GetValue<int>() == 0,
            signatures?.ToJsonString() ?? "none");
        Check("signatures outside a call: none", At("lsp.signatures", uri, text, "Color c") is null);

        var symbols = (JsonArray)Ask("lsp.symbols", new JsonObject { ["uri"] = uri })!;
        var point = symbols.FirstOrDefault(s => s!["name"]!.GetValue<string>() == "Point");
        var names = symbols.Select(s => s!["name"]!.GetValue<string>()).ToList();
        Check("symbols: the document's outline, members under their type", names.Contains("Point") && names.Contains("Color") && names.Contains("Main") && point!["kind"]!.GetValue<int>() == 5
            && (point["children"] as JsonArray)!.Select(c => c!["name"]!.GetValue<string>()).Contains("Sum") && point["range"]!["start"]!["line"]!.GetValue<int>() == 3, symbols.ToJsonString());
        var folds = string.Join(" ", ((JsonArray)Ask("lsp.folding", new JsonObject { ["uri"] = uri })!).Select(f => $"{f!["startLine"]}-{f["endLine"]}{(f["kind"] is { } k ? ":" + k : "")}"));
        Check("folding: each pair of braces on different lines, to the line before its `}`", folds == "4-11 17-22", folds);
        var hints = string.Join(" ", ((JsonArray)Ask("lsp.hints", new JsonObject { ["uri"] = uri })!).Select(h => $"{h!["line"]}:{h["character"]}{h["label"]}"));
        Check("hints: the parameters' names before literal arguments", hints == "18:24x: 18:27y: 20:23by: 20:26over:", hints);
        // A lambda's parameters without a type: the type each was given, before its name (typed ones, a function's
        // parameters, a match's arms: none).
        const string lambdas = "import System;\n\nF() : i32\n{\n\tfunc<i32, i32> : i32 add = (a, b) => a + b;\n\tfunc<str> : i32 length = s => s.Length;\n\tfunc<i32> : i32 typed = (i32 n) => n;\n\treturn add(1, 2) + length(\"x\") + typed(3);\n}\n";
        Analyze("file:///lambdas.ant", Path.Combine(Path.GetTempPath(), "lambdas.ant"), lambdas);
        var lambdaHints = string.Join(" ", ((JsonArray)Ask("lsp.hints", new JsonObject { ["uri"] = "file:///lambdas.ant" })!).Select(h => $"{h!["line"]}:{h["character"]}{h["label"]}"));
        Check("hints: a lambda's parameters' types", lambdaHints == "4:29i32 4:32i32 5:26str", lambdaHints);
        Check("symbols of a document never analyzed: none", ((JsonArray)Ask("lsp.symbols", new JsonObject { ["uri"] = "file:///other.ant" })!).Count == 0);

        var data = (Ask("lsp.tokens", new JsonObject { ["uri"] = uri })!["data"] as JsonArray)!.Select(n => n!.GetValue<int>()).ToList();
        Check("tokens: five numbers each, each place counted from the one before", data.Count > 0 && data.Count % 5 == 0 && data.Where((_, i) => i % 5 == 0).All(delta => delta >= 0)
            && data.Where((_, i) => i % 5 == 2).All(length => length > 0));
        // The first token: `System` of the import, on the first line.
        Check("the first token is where the text has it", data[0] == 0 && data[1] == "import ".Length && data[2] == "System".Length, string.Join(" ", data.Take(5)));
        Check("tokens of a document never analyzed: none", (Ask("lsp.tokens", new JsonObject { ["uri"] = "file:///other.ant" })!["data"] as JsonArray)!.Count == 0);

        var found = (JsonArray)Ask("lsp.workspaceSymbols", new JsonObject { ["query"] = "Scaled" })!;
        var hit = found.FirstOrDefault(f => f!["name"]!.GetValue<string>() == "Scaled");
        Check("workspace symbols: the program's by its file and place", hit?["container"]?.GetValue<string>() == "Point" && hit["kind"] is not null, found.ToJsonString()[..Math.Min(300, found.ToJsonString().Length)]);
        Check("with where it is", hit?["file"]?.GetValue<string>() == path && hit["line"]!.GetValue<int>() == 11 && hit["character"]!.GetValue<int>() == 4, hit?.ToJsonString() ?? "none");
        var inLibrary = (JsonArray)Ask("lsp.workspaceSymbols", new JsonObject { ["query"] = "StringBuilder" })!;
        Check("a library's whose source is on disk: its file", inLibrary.Any(f => f!["name"]!.GetValue<string>() == "StringBuilder" && f["container"]!.GetValue<string>() == "System.Text"
            && f["file"]!.GetValue<string>().EndsWith("StringBuilder.ant", StringComparison.Ordinal)), inLibrary.ToJsonString()[..Math.Min(300, inLibrary.ToJsonString().Length)]);
        var compiledOnly = (JsonArray)Ask("lsp.workspaceSymbols", new JsonObject { ["query"] = "Phantom" })!;
        Check("a library's that came compiled: its type decompiled, the public ones only", compiledOnly.Count == 1 && compiledOnly[0]!["decompiled"]?["text"]?.GetValue<string>().Contains("class Phantom") == true,
            compiledOnly.ToJsonString()[..Math.Min(300, compiledOnly.ToJsonString().Length)]);
        Check("no query: nothing", ((JsonArray)Ask("lsp.workspaceSymbols", new JsonObject { ["query"] = "" })!).Count == 0);

        var list = Ask("lsp.decompile", new JsonObject { ["type"] = "System.Collections.List", ["assembly"] = "System.Core", ["arity"] = 1, ["member"] = "Add", ["bodies"] = false });
        string listText = list?["text"]?.GetValue<string>() ?? "";
        Check("decompile: a library's type, opened at the member asked for", list?["type"]?.GetValue<string>() == "System.Collections.List" && listText.Contains("class List<T>")
            && listText[list["at"]!.GetValue<int>()..].StartsWith("Add", StringComparison.Ordinal), listText[..Math.Min(200, listText.Length)]);
        var raw = Ask("lsp.decompile", new JsonObject { ["type"] = "System.Console", ["view"] = "hir" });
        Check("decompile through another view: its text and extension, no colors", raw?["text"]?.GetValue<string>().Length > 0 && raw["extension"]!.GetValue<string>() != ".ant" && raw["tokens"] is null,
            raw?["extension"]?.ToJsonString() ?? "none");
        Check("decompile of a type that is not there: none", Ask("lsp.decompile", new JsonObject { ["type"] = "System.Nothing" }) is null);

        Ask("lsp.close", new JsonObject { ["uri"] = uri });
        Check("a closed document answers nothing", At("lsp.hover", uri, text, "p.Su") is null && ((JsonArray)Ask("lsp.symbols", new JsonObject { ["uri"] = uri })!).Count == 0);
        Check("the workspace is still there for the catalog", ((JsonArray)Ask("lsp.workspaceSymbols", new JsonObject { ["query"] = "StringBuilder" })!).Count > 0);
        var afterClose = (JsonArray)Ask("lsp.workspaceSymbols", new JsonObject { ["query"] = "Grow" })!;
        Check("the first reference is still public-only after closing the last document",
            !afterClose.Any(hit => hit!["name"]!.GetValue<string>() == "Grow" && hit["container"]!.GetValue<string>() == "System.Text.StringBuilder"),
            afterClose.ToJsonString());
        Ask("lsp.reset");
        Check("after a reset there is no catalog to search or decompile from", ((JsonArray)Ask("lsp.workspaceSymbols", new JsonObject { ["query"] = "StringBuilder" })!).Count == 0
            && Ask("lsp.decompile", new JsonObject { ["type"] = "System.Console" }) is null);
    }

    /// <summary>The labels completion offers where <paramref name="before"/> ends.</summary>
    private List<string> Offered(string text, string before, int occurrence = 1)
    {
        Analyze("file:///where.ant", Path.Combine(root, "where.ant"), text);
        return [.. ((At("lsp.completion", "file:///where.ant", text, before, occurrence) as JsonObject)!["items"] as JsonArray)!.Select(i => i!["label"]!.GetValue<string>())];
    }

    [Fact]
    public void Completion_offers_what_can_be_written_where_the_cursor_is()
    {
        const string text = "import System;\nimport System.Text as T;\nimport StringBuilder from System.Text as SB;\nimport Collections from System;\n\n"
            + "// a note about Cons\n/* a block Cons */\n"
            + "enum Color { Red, Green }\n"
            + "class Box<T : copy> { public: T Item; static i32 Made; static Empty() : i32 => 0; Open() : T => Item; }\n"
            + "Main() : i32\n{\n    str said = \"say Cons\";\n    char c = 'C';\n    i32 local = 1;\n    Box<i32> box = new Box<i32>();\n"
            + "    SB made = new SB();\n    T.;\n    Collections.;\n    Color.;\n    Box<i32>.;\n    Console.;\n    made.;\n    box.;\n    loc;\n    \t\n    System.;\n    return 0;\n}\n";
        Check("in a line comment: nothing", Offered(text, "about Cons").Count == 0, string.Join(" ", Offered(text, "about Cons").Take(8)));
        Check("in a block comment: nothing", Offered(text, "block Cons").Count == 0);
        Check("in a string: nothing", Offered(text, "say Cons").Count == 0);
        Check("in a character: nothing", Offered(text, "'C").Count == 0);
        var alias = Offered(text, "    T.");
        Check("after a namespace's alias: the namespace's types", alias.Contains("StringBuilder") && !alias.Contains("Console"), string.Join(" ", alias.Take(12)));
        var taken = Offered(text, "    Collections.");
        Check("after a namespace taken from another: its types", taken.Contains("List") && taken.Contains("Dictionary"), string.Join(" ", taken.Take(12)));
        var members = Offered(text, "    Color.");
        Check("after an enum: its members", members.Contains("Red") && members.Contains("Green"), string.Join(" ", members));
        var statics = Offered(text, "    Box<i32>.");
        Check("after a type: what is static, not what an object has", statics.Contains("Made") && statics.Contains("Empty") && !statics.Contains("Item") && !statics.Contains("Open"), string.Join(" ", statics));
        var instance = Offered(text, "    box.");
        Check("after a value: what an object has, not what is static", instance.Contains("Item") && instance.Contains("Open") && !instance.Contains("Made") && !instance.Contains("Empty"), string.Join(" ", instance));
        var typed = Offered(text, "    loc");
        Check("a name being written: what has it, the nearest first", typed.Count > 0 && typed[0] == "local" && !typed.Contains("Main") && !typed.Contains("made"), string.Join(" ", typed));
        var builder = Offered(text, "    made.");
        Check("after a value of a type named by its other name: the type's members", builder.Contains("Append") && builder.Contains("ToString"), string.Join(" ", builder.Take(12)));
        var console = Offered(text, "    Console.");
        Check("after a static class: its functions", console.Contains("WriteLine") && console.Contains("ReadLine"), string.Join(" ", console.Take(12)));
        var names = Offered(text, "    \t");
        Check("where a statement starts: locals, functions, types, keywords and the names the imports give", names.Contains("local") && names.Contains("Main") && names.Contains("Box") && names.Contains("Console")
            && names.Contains("loop") && names.Contains("T") && names.Contains("SB") && names.Contains("Collections"), string.Join(" ", names.Take(40)));
        var inside = Offered(text, "    System.");
        Check("after a namespace: its types and the namespaces in it", inside.Contains("Console") && inside.Contains("Text") && inside.Contains("Collections") && !inside.Contains("local"), string.Join(" ", inside.Take(12)));

        // The names the imports give are what they stand for.
        Analyze("file:///where.ant", Path.Combine(root, "where.ant"), text);
        string hover = At("lsp.hover", "file:///where.ant", text, "= new S", 1)?["contents"]?["value"]?.GetValue<string>() ?? "";
        Check("hover over a type's other name: the type", hover.Contains("StringBuilder"), hover);
    }

    [Fact]
    public void A_document_is_analyzed_with_the_rest_of_its_program()
    {
        string main = Path.Combine(root, "main.ant"), saved = Path.Combine(root, "saved.ant"), edited = Path.Combine(root, "edited.ant"), gone = Path.Combine(root, "gone.ant");
        File.WriteAllText(saved, "Saved() : i32 => 1;");
        File.WriteAllText(edited, "Old() : i32 => 2;");
        const string text = "Main() : i32 => Saved() + Fresh();";
        var others = new JsonObject
        {
            // The document itself is among the project's files, and one of them was deleted since.
            ["others"] = new JsonArray(main, saved, edited, gone),
            ["open"] = new JsonObject { [edited] = "Fresh() : i32 => 3;" },
        };
        var problems = Analyze("file:///main.ant", main, text, others);
        Check("the other files as they are on disk, the open ones as the editor has them, a deleted one left out", problems.Count == 0, problems.ToJsonString());
        Check("without them the names are unknown", Analyze("file:///alone.ant", main, text).Count == 2);

        // A type of a namespace not imported: choosing it adds the import, before the first declaration.
        const string typing = "Main() : i32\n{\n    StringBuil\n}";
        Analyze("file:///typing.ant", Path.Combine(root, "typing.ant"), typing);
        var builder = ((At("lsp.completion", "file:///typing.ant", typing, "StringBuil") as JsonObject)!["items"] as JsonArray)!.FirstOrDefault(i => i!["label"]!.GetValue<string>() == "StringBuilder");
        var edit = (builder?["additionalTextEdits"] as JsonArray)?.FirstOrDefault();
        Check("completion of a type of another namespace adds its import", edit?["newText"]?.GetValue<string>() == "import System.Text;\n\n" && edit["range"]!["start"]!["line"]!.GetValue<int>() == 0
            && builder!["filterText"]!.GetValue<string>() == "StringBuilder", builder?.ToJsonString() ?? "no StringBuilder");
        const string imported = "import System;\n\nMain() : i32\n{\n    StringBuil\n}";
        Analyze("file:///typing.ant", Path.Combine(root, "typing.ant"), imported);
        var after = ((At("lsp.completion", "file:///typing.ant", imported, "StringBuil") as JsonObject)!["items"] as JsonArray)!.FirstOrDefault(i => i!["label"]!.GetValue<string>() == "StringBuilder");
        Check("after the imports the file has, with no blank line more", (after?["additionalTextEdits"] as JsonArray)?.FirstOrDefault()?["newText"]?.GetValue<string>() == "import System.Text;\n",
            after?.ToJsonString() ?? "no StringBuilder");

        // What the project sets reaches the editor: with `unsafe: deny`, a pointer is an error as it is typed.
        var denied = Analyze("file:///deny.ant", Path.Combine(root, "deny.ant"), "unsafe Peek(i32* p) : i32 => *p;", workspace: Workspace("deny", new JsonObject { ["options"] = new JsonObject { ["unsafe"] = false } }));
        Check("the workspace's options are the project's", denied.Any(p => p!["code"]!.GetValue<string>() == "AN1104"), denied.ToJsonString());
        Check("a workspace is made once per key: the same key keeps its options", Analyze("file:///deny2.ant", Path.Combine(root, "deny2.ant"), "unsafe Peek(i32* p) : i32 => *p;",
            workspace: Workspace("deny")).Any(p => p!["code"]!.GetValue<string>() == "AN1104"));

        // A dependency built for another collector: compiled here as a library of its own, seen through its declarations.
        string foreign = Path.Combine(root, "Engine.ant");
        File.WriteAllText(foreign, "into namespace Engine { public static class Motor { public: Power() : i32 => 90; Tune(i32 by) : i32 => by; } }");
        var withForeign = Workspace("foreign", new JsonObject
        {
            ["external"] = new JsonArray("Native"),
            ["foreign"] = new JsonArray(new JsonObject { ["name"] = "Engine", ["sources"] = new JsonArray(foreign) }),
        });
        var uses = Analyze("file:///uses.ant", Path.Combine(root, "uses.ant"), "import Engine;\nMain() : i32 => Motor.Power() + Motor.Tune(2);", workspace: withForeign);
        Check("a dependency of another memory domain is known by its declarations", uses.Count == 0, uses.ToJsonString());
    }
}
