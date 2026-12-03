using System.Text.Json.Nodes;
using Antril.Pack;

namespace Antril.Tests;

/// <summary>
/// The language pack's answers in the editor's numbers: the completion item kind of a local, a parameter, a type
/// parameter and a constant; the symbol kind of a value, an interface, a property and a constructor; the
/// documentation of a signature; a position past the last line.
/// </summary>
public sealed class LanguageKindTests : CheckedTest
{
    private readonly string root = TestEnvironment.TempFolder("kinds");
    private readonly AntrilLanguage language = new();

    private JsonNode? Ask(string method, JsonObject parameters)
    {
        var answer = language.Handle(new JsonObject { ["method"] = method, ["params"] = parameters });
        if (answer["error"] is { } error)
            throw new InvalidOperationException($"{method}: {error.GetValue<string>()}");
        return answer["result"];
    }

    private const string Uri = "file:///kinds.ant";

    private void Open(string text)
    {
        string path = Path.Combine(root, "kinds.ant");
        File.WriteAllText(path, text);
        string core = Path.Combine(root, "System.Core.lva");
        if (!File.Exists(core))
            File.WriteAllBytes(core, CoreLibrary.Lva);
        Ask("lsp.analyze", new JsonObject { ["uri"] = Uri, ["path"] = path, ["text"] = text, ["workspace"] = new JsonObject { ["key"] = "kinds", ["references"] = new JsonArray(new JsonObject { ["path"] = core }) } });
    }

    private JsonNode? At(string method, string text, string before)
    {
        string upTo = text[..(text.IndexOf(before, StringComparison.Ordinal) + before.Length)];
        int line = upTo.Count(c => c == '\n');
        return Ask(method, new JsonObject { ["uri"] = Uri, ["line"] = line, ["character"] = upTo.Length - (upTo.LastIndexOf('\n') + 1) });
    }

    private const string Declarations = """
        import System;
        public interface IShape { Area() : f64; }
        public value Point { public: i32 x; i32 Size { get => x; } }
        public class Shop { public: const i32 Limit = 3; new(i32 seed) { } }
        /// Doubles it.
        Twice(i32 v) : i32 => v * 2;

        """;

    [Fact]
    public void Completion_items_and_symbols_have_the_editor_s_kinds()
    {
        string text = (Declarations + """
            Use<TItem>(TItem item, i32 count) : i32
            {
                i32 total = count;
                return Twice(
            }
            """).Replace("\r", "");
        Open(text);
        var items = ((JsonObject)At("lsp.completion", text, "i32 total = count;\n    ")!)["items"] as JsonArray ?? [];
        int? Kind(JsonArray list, string label) => list.FirstOrDefault(i => i!["label"]!.GetValue<string>() == label)?["kind"]?.GetValue<int>();
        Check("a local and a parameter are variables (6), a type parameter is 25", Kind(items, "total") == 6 && Kind(items, "count") == 6 && Kind(items, "TItem") == 25,
            $"total {Kind(items, "total")}, count {Kind(items, "count")}, TItem {Kind(items, "TItem")}");
        var symbols = (JsonArray)Ask("lsp.symbols", new JsonObject { ["uri"] = Uri })!;
        static IEnumerable<JsonNode> All(JsonArray list) => list.SelectMany(s => All(s!["children"] as JsonArray ?? []).Prepend(s!));
        int? Symbol(string name) => All(symbols).FirstOrDefault(s => s["name"]!.GetValue<string>() == name)?["kind"]?.GetValue<int>();
        Check("symbols: a value is a struct (23), an interface 11, a property 7, a constructor 9",
            Symbol("Point") == 23 && Symbol("IShape") == 11 && Symbol("Size") == 7 && Symbol("new") == 9,
            string.Join(", ", All(symbols).Select(s => $"{s["name"]}:{s["kind"]}")));
        var signatures = At("lsp.signatures", text, "return Twice(");
        var first = (signatures?["signatures"] as JsonArray)?.FirstOrDefault();
        Check("a signature comes with its documentation", first?["documentation"]?["value"]?.GetValue<string>().Contains("Doubles it.") == true, signatures?.ToJsonString() ?? "none");
        var past = Ask("lsp.hover", new JsonObject { ["uri"] = Uri, ["line"] = 400, ["character"] = 0 });
        Check("a position past the last line answers nothing", past is null, past?.ToJsonString());

        text = (Declarations + "F() : i32 => Shop.\n").Replace("\r", "");
        Open(text);
        var members = ((JsonObject)At("lsp.completion", text, "Shop.")!)["items"] as JsonArray ?? [];
        Check("a constant is 21", Kind(members, "Limit") == 21, string.Join(", ", members.Select(i => $"{i!["label"]}:{i["kind"]}")));
    }
}
