using System.Text.Json.Nodes;
using Antril.Pack;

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
        var view = View("Counter", "@code { i32 count; public: str Label = \"n\"; System.Collections.List<str> Names = new System.Collections.List<str>(); }\n" + CounterText, CounterFragments());
        string text = view["text"]!.GetValue<string>();
        view["code"] = new JsonArray(new JsonObject { ["text"] = " i32 count; public: str Label = \"n\"; System.Collections.List<str> Names = new System.Collections.List<str>(); ", ["start"] = text.IndexOf(" i32", StringComparison.Ordinal) });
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
