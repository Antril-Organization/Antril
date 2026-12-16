using System.Text.Json.Nodes;
using Antril.Binding;
using Antril.Pack;
using Antril.Syntax;

namespace Antril.Tests;

/// <summary>
/// Views (.weave files) written as Antril: larva sends a view's fragments numbered (<c>compile</c>'s <c>views</c>) and
/// the pack writes them as a class's members over <c>System.Web.Components.Component</c>. A class of the view's name
/// gets them (its private members seen by the view); without one the view is the class. What is wrong is said in the view.
/// </summary>
public sealed class ViewTests : CheckedTest
{
    private readonly string root = TestEnvironment.TempFolder("views");
    private readonly AntrilLanguage language = new();
    private string? corePath;

    private JsonObject Core()
    {
        if (corePath is null)
        {
            corePath = Path.Combine(root, "System.Core.lva");
            File.WriteAllBytes(corePath, CoreLibrary.Lva);
        }
        return new JsonObject { ["path"] = corePath };
    }

    private JsonObject Compile(JsonArray sources, JsonArray views)
    {
        var answer = language.Handle(new JsonObject
        {
            ["method"] = "compile",
            ["params"] = new JsonObject { ["name"] = "Page", ["sources"] = sources, ["references"] = new JsonArray(Core()), ["views"] = views },
        });
        if (answer["error"] is { } error)
            throw new InvalidOperationException(error.GetValue<string>());
        return answer["result"]!.AsObject();
    }

    private static string Diagnostics(JsonObject compiled) => string.Join("; ", (compiled["diagnostics"] as JsonArray ?? []).Select(d => d!["text"]!.GetValue<string>()));

    private JsonObject Source(string name, string text) => new() { ["path"] = Path.Combine(root, name), ["text"] = text };

    /// <summary>
    /// A view as larva sends it: <c>&lt;p&gt;{Label}: {count}&lt;/p&gt;&lt;button on:click={count++}&gt;+&lt;/button&gt;</c>
    /// and a list of names.
    /// </summary>
    private JsonObject View(string className, string text, params JsonObject[] fragments)
    {
        static int At(string text, string piece) => text.IndexOf(piece, StringComparison.Ordinal) is int at and >= 0 ? at : throw new ArgumentException(piece);
        return new JsonObject
        {
            ["path"] = Path.Combine(root, className + ".weave"),
            ["text"] = text,
            ["class"] = className,
            ["namespace"] = "Shop",
            ["template"] = """[{"t":"expr","f":0}]""",
            ["fragments"] = new JsonArray([.. fragments.Select((f, i) =>
            {
                f["id"] = i;
                f["start"] = At(text, f["text"]!.GetValue<string>());
                return (JsonNode)f;
            })]),
        };
    }

    private static JsonObject Fragment(string kind, string text, JsonArray? scopes = null)
    {
        var fragment = new JsonObject { ["kind"] = kind, ["text"] = text };
        if (scopes is not null)
            fragment["scopes"] = scopes;
        return fragment;
    }

    private const string CounterText = "<p>{Label}: {count}</p>\n<button on:click={count++}>+</button>\n@each name, i in {Names} { <i>{i}. {name.Length}</i> }\n";

    private JsonObject[] CounterFragments()
    {
        const string text = CounterText;
        var scope = new JsonArray(new JsonObject
        {
            ["item"] = "name", ["itemStart"] = text.IndexOf("name,", StringComparison.Ordinal),
            ["index"] = "i", ["indexStart"] = text.IndexOf("i in", StringComparison.Ordinal),
            ["collection"] = "Names", ["collectionStart"] = text.IndexOf("Names", StringComparison.Ordinal),
        });
        return [Fragment("expression", "Label"), Fragment("expression", "count"), Fragment("handler", "count++"), Fragment("items", "Names"),
            Fragment("expression", "i", scope.DeepClone().AsArray()), Fragment("expression", "name.Length", scope.DeepClone().AsArray())];
    }

    private static Larva.Hir.HirAssembly Read(JsonObject compiled) => Larva.Hir.Encoding.LvaFormat.Read(Convert.FromBase64String(compiled["assembly"]!.GetValue<string>()));

    [Fact]
    public void A_view_with_a_class_of_its_name_joins_it_and_sees_its_private_members()
    {
        const string code = """
            import System;
            import System.Collections;

            into namespace Shop
            {
            	public class Counter
            	{
            		i32 count = 0;

            		public:
            			str Label = "Total";
            			List<str> Names = new List<str>();
            	}
            }
            """;
        var compiled = Compile(new JsonArray(Source("Counter.ant", code)), new JsonArray(View("Counter", CounterText, CounterFragments())));
        Check("the view and its class compile", compiled["assembly"] is not null, Diagnostics(compiled));
        if (compiled["assembly"] is null)
            return;
        var assembly = Read(compiled);
        var counters = assembly.Types.Where(t => t.FullName == "Shop.Counter").ToList();
        Check("one class: the view's members and the class's", counters.Count == 1, string.Join(", ", assembly.Types.Select(t => t.FullName)));
        var counter = counters[0];
        string[] methods = [.. counter.Methods.Select(m => m.Name)];
        Check("the view's overrides are the class's", new[] { "ViewTemplate", "ViewEval", "ViewItems", "ViewHandle" }.All(methods.Contains), string.Join(", ", methods));
        Check("its own members stay", counter.Fields.Any(f => f.Name == "count") && counter.Fields.Any(f => f.Name == "Label"));
        Check("a class without a base becomes a component", counter.Base is not null);
        Check("its file is the class's", assembly.Files.Count == 1 && assembly.Files[0].EndsWith("Counter.ant", StringComparison.Ordinal), string.Join(", ", assembly.Files));
    }

    [Fact]
    public void A_view_without_a_class_is_the_class_with_its_code()
    {
        var view = View("Counter", "@code { i32 count; public: str Label = \"n\"; List<str> Names = new List<str>(); }\n" + CounterText, CounterFragments());
        string text = view["text"]!.GetValue<string>();
        view["code"] = new JsonArray(new JsonObject { ["text"] = " i32 count; public: str Label = \"n\"; List<str> Names = new List<str>(); ", ["start"] = text.IndexOf(" i32", StringComparison.Ordinal) });
        foreach (var fragment in view["fragments"]!.AsArray())
            fragment!["start"] = text.IndexOf(fragment["text"]!.GetValue<string>(), text.IndexOf("<p>", StringComparison.Ordinal), StringComparison.Ordinal);
        var compiled = Compile([], new JsonArray(view));
        Check("the view alone compiles", compiled["assembly"] is not null, Diagnostics(compiled));
        if (compiled["assembly"] is not null)
            Check("its class is in its namespace", Read(compiled).Types.Any(t => t.FullName == "Shop.Counter"));
    }

    [Fact]
    public void What_is_wrong_in_a_fragment_is_said_where_it_is_in_the_view()
    {
        const string code = "into namespace Shop { public class Counter { i32 count; public: str Label = \"\"; System.Collections.List<str> Names = new System.Collections.List<str>(); } }";
        string text = CounterText.Replace("{name.Length}", "{name.Size}");
        var fragments = CounterFragments();
        fragments[5]["text"] = "name.Size";
        var compiled = Compile(new JsonArray(Source("Counter.ant", code)), new JsonArray(View("Counter", text, fragments)));
        var diagnostic = (compiled["diagnostics"] as JsonArray ?? []).FirstOrDefault(d => d!["error"]!.GetValue<bool>());
        Check("the error is in the view, at the member", diagnostic is not null && diagnostic["file"]!.GetValue<string>().EndsWith("Counter.weave", StringComparison.Ordinal)
            && diagnostic["line"]!.GetValue<int>() == 3 && diagnostic["column"]!.GetValue<int>() == 42
            && diagnostic["text"]!.GetValue<string>().Contains("Counter.weave(3,42): error AN2039"), Diagnostics(compiled));
    }

    [Fact]
    public void Views_join_the_parsed_classes_and_keep_their_interfaces_and_explicit_base()
    {
        const string decoy = """
            // into namespace Shop { public class First {} }
            into namespace Shop.Other { public class First {} }
            """;
        const string code = """
            import System.Web.Components;
            into namespace Shop
            {
                public interface IPage {}
                public class First : IPage {}
                public class Second : First {}
            }
            """;
        var compiled = Compile(new JsonArray(Source("Decoy.ant", decoy), Source("Both.ant", code)),
            new JsonArray(View("First", "<p>first</p>"), View("Second", "<p>second</p>")));
        Check("both views join their classes and compile", compiled["assembly"] is not null, Diagnostics(compiled));
        if (compiled["assembly"] is null)
            return;
        var assembly = Read(compiled);
        var first = assembly.Types.Single(t => t.FullName == "Shop.First");
        var second = assembly.Types.Single(t => t.FullName == "Shop.Second");
        Check("both classes receive their views", first.Methods.Any(m => m.Name == "ViewTemplate") && second.Methods.Any(m => m.Name == "ViewTemplate"));
        Check("the first keeps its interface and second keeps its explicit superclass", first.Interfaces.Count == 1
            && second.Base is Larva.Hir.NamedType parent && parent.Type.IsDefinition && assembly.Type(parent.Type) == first);
    }

    /// <summary>A view's directives as larva sends them (<c>{name, text, start}</c>: where its text is in the view).</summary>
    private static JsonArray Directives(string text, params (string Name, string Text)[] directives) =>
        new([.. directives.Select(d => (JsonNode)new JsonObject { ["name"] = d.Name, ["text"] = d.Text, ["start"] = text.IndexOf("@" + d.Name + " " + d.Text, StringComparison.Ordinal) + d.Name.Length + 2 })]);

    [Fact]
    public void Antril_says_which_directives_views_have_from_its_own_words()
    {
        var info = language.Handle(new JsonObject { ["method"] = "info" })["result"]!["views"]!.AsObject();
        string[] names = [.. info["directives"]!.AsArray().Select(d => d!["name"]!.GetValue<string>())];
        Check("the import directive is Antril's import keyword", names[0] == Lexer.Keywords.First(k => k.Value == TokenKind.Import).Key, string.Join(", ", names));
        Check("and the others", new[] { "using", "inherits", "implements", "attribute", "typeparam" }.All(names.Contains), string.Join(", ", names));
        Check("each says what it does and how it is written", info["directives"]!.AsArray().All(d => d!["help"] is not null && d["example"]!.GetValue<string>().StartsWith('@')));
        Check("and the strings and comments", info["lineComment"]!.GetValue<string>() == "//" && info["quotes"]!.AsArray().Count == 2);
    }

    [Fact]
    public void A_views_directives_are_written_as_Antril_imports_attributes_bases_and_type_parameters()
    {
        const string program = """
            import System;
            into namespace Shop
            {
                public attribute Tag { public: str Name; new(str name) { Name = name; } }
                public interface IShown { Shown() : str; }
            }
            """;
        string text = "@import System.Text\n@attribute [Tag(\"caja\")]\n@implements IShown\n@typeparam T\n@code { public: T? Value; Shown() : str { StringBuilder b = new StringBuilder(); b.Append(\"x\"); return b.ToString(); } }\n<p>{Shown()}</p>\n";
        var view = View("Box", text, Fragment("expression", "Shown()"));
        view["fragments"]![0]!["start"] = text.IndexOf("{Shown()}", StringComparison.Ordinal) + 1;
        view["code"] = new JsonArray(new JsonObject { ["text"] = text[(text.IndexOf("@code {", StringComparison.Ordinal) + 7)..text.IndexOf("}\n<p>", StringComparison.Ordinal)], ["start"] = text.IndexOf("@code {", StringComparison.Ordinal) + 7 });
        view["directives"] = Directives(text, ("import", "System.Text"), ("attribute", "[Tag(\"caja\")]"), ("implements", "IShown"), ("typeparam", "T"));
        var compiled = Compile(new JsonArray(Source("Shop.ant", program)), new JsonArray(view));
        Check("the view with its directives compiles", compiled["assembly"] is not null, Diagnostics(compiled));
        if (compiled["assembly"] is null)
            return;
        var box = Read(compiled).Types.Single(t => t.FullName == "Shop.Box");
        Check("its attribute", box.Attributes.Count == 1, box.Attributes.Count.ToString());
        Check("its interface", box.Interfaces.Count == 1);
        Check("its type parameter", box.Generics.Count == 1 && box.Generics[0].Name == "T");
    }

    [Fact]
    public void A_directive_written_wrong_is_said_where_it_is_in_the_view()
    {
        string text = "@import System.Nothing.Here\n@attribute [Missing]\n<p>x</p>\n";
        var view = View("Box", text);
        view["directives"] = Directives(text, ("import", "System.Nothing.Here"), ("attribute", "[Missing]"));
        var compiled = Compile([], new JsonArray(view));
        string said = Diagnostics(compiled);
        Check("the import that names nothing, where its name is", said.Contains("Box.weave(1,9): error AN1084"), said);
        Check("the attribute that is not there, where its name is", said.Contains("Box.weave(2,13): error AN1058"), said);
    }

    [Fact]
    public void A_class_of_the_views_name_gets_its_attributes_and_interfaces_too()
    {
        const string code = """
            import System;
            import System.Web.Components;
            into namespace Shop
            {
                public attribute Tag { public: str Name; new(str name) { Name = name; } }
                public interface IShown { Shown() : str; }
                public class Card : Component { public: Shown() : str => "card"; }
            }
            """;
        string text = "@attribute [Tag(\"t\")]\n@implements IShown\n<p>{Shown()}</p>\n";
        var view = View("Card", text, Fragment("expression", "Shown()"));
        view["fragments"]![0]!["start"] = text.IndexOf("{Shown()}", StringComparison.Ordinal) + 1;
        view["directives"] = Directives(text, ("attribute", "[Tag(\"t\")]"), ("implements", "IShown"));
        var compiled = Compile(new JsonArray(Source("Card.ant", code)), new JsonArray(view));
        Check("the view joins its class", compiled["assembly"] is not null, Diagnostics(compiled));
        if (compiled["assembly"] is null)
            return;
        var card = Read(compiled).Types.Single(t => t.FullName == "Shop.Card");
        Check("with the view's attribute and interface", card.Attributes.Count == 1 && card.Interfaces.Count == 1, $"{card.Attributes.Count} {card.Interfaces.Count}");
    }

    [Fact]
    public void A_non_generic_view_joins_the_non_generic_class()
    {
        const string code = """
            into namespace Shop
            {
                public class Page<T> {}
                public class Page { i32 Count; }
            }
            """;
        var compiled = Compile(new JsonArray(Source("Both.ant", code)),
            new JsonArray(View("Page", "<p>{Count}</p>", Fragment("expression", "Count"))));
        Check("the view binds to the class that declares Count", compiled["assembly"] is not null, Diagnostics(compiled));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Editor_requests_find_declarations_in_view_code(bool joined)
    {
        const string text = "@code { i32 Count; }";
        const string declaration = "i32 Count;";
        var view = View("Page", text);
        view["code"] = new JsonArray(new JsonObject { ["text"] = declaration, ["start"] = text.IndexOf(declaration, StringComparison.Ordinal) });
        string path = view["path"]!.GetValue<string>();
        string source = Path.Combine(root, "Page.ant");
        const string uri = "file:///Page.weave";
        var problems = Ask("lsp.analyze", new JsonObject
        {
            ["path"] = path, ["uri"] = uri, ["text"] = text,
            ["workspace"] = new JsonObject { ["references"] = new JsonArray(Core()) },
            ["others"] = joined ? new JsonArray(source) : new JsonArray(),
            ["open"] = new JsonObject { [source] = "into namespace Shop { public class Page {} }" },
            ["views"] = new JsonArray(view),
        });
        Check("view analysis succeeds", problems?.AsArray().Count == 0, problems?.ToJsonString());
        int count = text.IndexOf("Count", StringComparison.Ordinal);
        var position = new JsonObject { ["uri"] = uri, ["line"] = 0, ["character"] = count + 1 };
        var hover = Ask("lsp.hover", position);
        var definition = Ask("lsp.definition", position);
        Check("hover describes the field", hover?["contents"]?["value"]?.GetValue<string>().Contains("i32 Count") == true, hover?.ToJsonString());
        Check("definition points to the field in the view", definition?["file"]?.GetValue<string>() == path
            && definition["line"]?.GetValue<int>() == 0 && definition["character"]?.GetValue<int>() == count, definition?.ToJsonString());
    }

    [Fact]
    public void Joining_a_view_preserves_the_original_imports()
    {
        const string code = """
            import Models;
            into namespace Models
            {
                public class Component {}
                public class Random {}
                public class List<T> {}
                public class Event {}
            }
            into namespace Shop
            {
                public class Page
                {
                    Component Item = new Component();
                    Random Generator = new Random();
                    List<i32> Items = new List<i32>();
                    Event LastEvent = new Event();
                }
                public class Child : System.Web.Components.Component {}
            }
            """;
        const string text = "<Child />";
        var create = Fragment("create", "Child");
        create["tag"] = "Child";
        var compiled = Compile(new JsonArray(Source("Page.ant", code)), new JsonArray(View("Page", text, create)));
        Check("the original types stay unambiguous and the generated factory compiles",
            compiled["assembly"] is not null, Diagnostics(compiled));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void View_completion_includes_nested_class_type_parameters(bool joined)
    {
        const string declaration = "public class Rows<TItem> { public: Pick(TItem item) : TItem => item; }";
        const string text = "@code { " + declaration + " }";
        var view = View("Page", text);
        view["code"] = new JsonArray(new JsonObject { ["text"] = declaration, ["start"] = text.IndexOf(declaration, StringComparison.Ordinal) });
        string source = Path.Combine(root, "Page.ant");
        const string uri = "file:///Page.weave";
        var problems = Ask("lsp.analyze", new JsonObject
        {
            ["path"] = view["path"]!.GetValue<string>(), ["uri"] = uri, ["text"] = text,
            ["workspace"] = new JsonObject { ["references"] = new JsonArray(Core()) },
            ["others"] = joined ? new JsonArray(source) : new JsonArray(),
            ["open"] = new JsonObject { [source] = "into namespace Shop { public class Page {} }" },
            ["views"] = new JsonArray(view),
        });
        Check("view analysis succeeds", problems?.AsArray().Count == 0, problems?.ToJsonString());
        var completion = Ask("lsp.completion", new JsonObject
        {
            ["uri"] = uri, ["line"] = 0, ["character"] = text.IndexOf("Pick(TI", StringComparison.Ordinal) + "Pick(TI".Length,
        });
        Check("the nested class's TItem is in completion scope",
            completion?["items"]?.AsArray().Any(i => i?["label"]?.GetValue<string>() == "TItem") == true, completion?.ToJsonString());
    }

    private JsonNode? Ask(string method, JsonObject parameters)
    {
        var response = language.Handle(new JsonObject { ["method"] = method, ["params"] = parameters.DeepClone() });
        if (response["error"] is { } error)
            throw new InvalidOperationException(error.GetValue<string>());
        return response["result"];
    }

    [Fact]
    public void Antril_editor_results_stay_inside_the_original_document()
    {
        const string code = """
            import System;
            into namespace Shop
            {
                public class Page { public: i32 Count; }
            }
            Main() { StringBuil; }
            """;
        var source = Source("Page.ant", code);
        source["uri"] = "file:///Page.ant";
        source["workspace"] = new JsonObject { ["references"] = new JsonArray(Core()) };
        JsonObject Document() => new() { ["uri"] = "file:///Page.ant" };
        Ask("lsp.analyze", source);
        var outline = Ask("lsp.symbols", Document());
        var tokens = Ask("lsp.tokens", Document());
        source["views"] = new JsonArray(View("Page", "<p>{Count}</p>", Fragment("expression", "Count")));
        Ask("lsp.analyze", source);
        Check("only original symbols and tokens are returned", JsonNode.DeepEquals(outline, Ask("lsp.symbols", Document()))
            && JsonNode.DeepEquals(tokens, Ask("lsp.tokens", Document())));
        var position = Document();
        position["line"] = 5;
        position["character"] = "Main() { StringBuil".Length;
        var completion = Ask("lsp.completion", position);
        var edit = completion?["items"]?.AsArray().FirstOrDefault(i => i?["label"]?.GetValue<string>() == "StringBuilder")?["additionalTextEdits"]?[0];
        Check("StringBuilder's import goes after the original import", edit?["range"]?["start"]?["line"]?.GetValue<int>() == 1
            && edit["newText"]?.GetValue<string>() == "import System.Text;\n", completion?.ToJsonString());
    }

    [Fact]
    public void Editor_requests_on_view_assignments_use_the_bound_copies()
    {
        const string code = "into namespace Shop { public class Page { public: i32 Count; } public class Child : System.Web.Components.Component { public: i32? Value; } }";
        const string text = "<input bind:value={Count}><Child Value={Count}/>";
        var assign = Fragment("assign", "Count");
        assign["coerce"] = "no";
        var set = Fragment("set", "Value");
        set["member"] = "Value";
        set["tag"] = "Child";
        set["tagStart"] = text.IndexOf("Child", StringComparison.Ordinal);
        var view = View("Page", text, assign, set);
        string path = view["path"]!.GetValue<string>();
        string source = Path.Combine(root, "Page.ant");
        var problems = Ask("lsp.analyze", new JsonObject
        {
            ["path"] = path, ["uri"] = "file:///Page.weave", ["text"] = text,
            ["workspace"] = new JsonObject { ["references"] = new JsonArray(Core()) },
            ["others"] = new JsonArray(source), ["open"] = new JsonObject { [source] = code },
            ["views"] = new JsonArray(view),
        });
        Check("view analysis succeeds", problems?.AsArray().Count == 0, problems?.ToJsonString());
        foreach (string name in new[] { "Count", "Value" })
        {
            var definition = Ask("lsp.definition", new JsonObject
            {
                ["uri"] = "file:///Page.weave", ["line"] = 0, ["character"] = text.IndexOf(name, StringComparison.Ordinal) + 1,
            });
            Check($"definition of {name} goes to the source declaration", definition?["file"]?.GetValue<string>() == source, definition?.ToJsonString());
        }
    }

    [Fact]
    public void A_view_can_set_a_nullable_value_member_to_null_and_to_a_number()
    {
        const string code = """
            import System;
            import Shop;
            into namespace Shop
            {
                public class Page {}
                public class Child : System.Web.Components.Component { public: i32? Value = 7; }
            }
            Main()
            {
                Page page = new Page();
                Child child = new Child();
                page.ViewSet(0, child, null);
                Console.WriteLine(child.Value is null);
                page.ViewSet(0, child, 42);
                Console.WriteLine(child.Value ?? -1);
            }
            """;
        const string text = "<Child Value={number}/>";
        var set = Fragment("set", "Value");
        set["member"] = "Value";
        set["tag"] = "Child";
        set["tagStart"] = 1;
        var views = new AntrilViews();
        var sources = views.Sources([.. CoreLibrary.Sources, new SourceText(code, "Page.ant")], new JsonArray(View("Page", text, set)), []);
        var compiled = AntrilCompiler.Compile(sources, [], "Page", views: views.Join);
        string output = ProgramRun.Prints(compiled);
        Check("the member receives both values", output == "true\n42\n", output);
    }

    [Fact]
    public void Types_named_by_an_expression_are_only_for_the_code_written_for_views()
    {
        var answer = language.Handle(new JsonObject
        {
            ["method"] = "compile",
            ["params"] = new JsonObject
            {
                ["name"] = "Plain",
                ["sources"] = new JsonArray(Source("Plain.ant", "Main() { i32 a = 1; $type(a) b = a; }")),
                ["references"] = new JsonArray(Core()),
            },
        });
        var compiled = answer["result"]!.AsObject();
        Check("`$type` in a program's own code is not Antril", compiled["assembly"] is null, Diagnostics(compiled));
    }
}
