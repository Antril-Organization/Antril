using Antril.Services;
using Antril.Syntax;
using Larva.Hir.Services;
using H = Larva.Hir;

namespace Antril.Tests;

/// <summary>
/// The editor's requests at the places the other editor tests do not reach: completion in an import line, after a
/// comment, after `?.` and spaces, after a generic type's name, after brackets, on a chain the binder did not record,
/// after `str.` and `any.`; type parameters in scope; hovers on declarations and type parameters; signature help in a
/// call that does not bind; the outline and the semantic tokens of every kind of declaration and import.
/// </summary>
public sealed class EditorRequestTests : CheckedTest
{
    private static readonly Lazy<AntrilWorkspace> workspace = new(() => new AntrilWorkspace([CoreLibrary.Read()]));

    /// <summary>The document analyzed, and the offset where <c>$$</c> was (taken out of the text).</summary>
    private static (AntrilAnalysis Analysis, int Offset) Open(string text)
    {
        text = text.Replace("\r\n", "\n");
        int at = text.IndexOf("$$", StringComparison.Ordinal);
        text = text.Replace("$$", "");
        return (workspace.Value.Analyze(new SourceText(text, "edited.ant")), at);
    }

    private static string Labels(CompletionList list) => string.Join(", ", list.Items.Take(20).Select(i => i.Label));

    private void Offers(string what, string text, params string[] labels)
    {
        var (analysis, offset) = Open(text);
        var list = workspace.Value.Service.Complete(analysis, offset);
        Check(what, labels.All(l => list.Items.Any(i => i.Label == l)), Labels(list));
    }

    [Fact]
    public void Completion_in_import_lines_and_after_comments()
    {
        Offers("`import System.` offers System's namespaces", "import System.$$\n", "IO", "Collections");
        Offers("`import A from System.` offers the namespaces after `from`", "import File from System.$$\n", "IO");
        Offers("`into namespace` offers namespaces", "into namespace Sys$$\n", "System");
        Offers("after a block comment closed on the line", "import System;\nF() { i32 count = 1; /* note */ co$$ }\n", "count");
        Offers("a name taken from a namespace's functions by `import … from`", """
            import Twice from Lib;
            into namespace Lib { Twice(i32 x) : i32 => x * 2; }
            F() : i32 { return Tw$$ }
            """, "Twice");
    }

    [Fact]
    public void Completion_after_member_access_of_every_shape()
    {
        const string types = """
            import System;
            import System.Collections;
            public class Box<T> { public: static Make() : i32 => 1; T item; }
            public class Node { public: Node? next; i32 value; Node? Next { get => next; } }
            """;
        Offers("`n?.` lists a nullable's members", types + "F(Node? n) { n?.$$ }\n", "next", "value");
        Offers("`n ?.` with a space before", types + "F(Node? n) { n ?.$$ }\n", "next", "value");
        Offers("`n .` with a space before", types + "F(Node n) { n .$$ }\n", "next", "value");
        Offers("`Box<i32>.` lists the static members of a generic type", types + "F() { Box<i32>.$$ }\n", "Make");
        Offers("`(a + b).` lists the members of what is in the brackets", types + "F(i32 a, i32 b) { (a + b).$$ }\n", "ToString");
        Offers("`items.` of an array: Length", types + "F(i32[] items) { items.$$ }\n", "Length");
        Offers("`this.` in a method", types + "public class Shop { public: i32 count; Count() : i32 { return this.$$ } }\n", "count");
        Offers("`str.` lists String's static members", types + "F() { str.$$ }\n", "Join");
        Offers("`any.` lists Any's members", types + "F() { any.$$ }\n", "Undescribed");
        Offers("a namespace then a type then a member: `System.IO.File.`", types + "F() { System.IO.File.$$ }\n", "Exists");
        Offers("a chain of fields and properties", types + "F(Node n) { i32 x = 1 +\n n.next!.Next!.$$ }\n", "value");
        Offers("a type taken by name from an import", "import Array from System;\nF() { Array.$$ }\n", "Sort");
    }

    [Fact]
    public void Unbound_constructed_receiver_uses_the_declared_arity_and_type_arguments()
    {
        var (analysis, offset) = Open("""
            class Box { public: static i32 Other; }
            class Box<T> { public: static T Item; }
            class Unfinished { Box<i32>.$$ }
            """);
        var items = workspace.Value.Service.Complete(analysis, offset).Items;
        Check("the constructed Box has an i32 Item", items.Any(i => i.Label == "Item" && i.Detail?.Contains("i32") == true), string.Join(", ", items.Select(i => i.Detail)));
        Check("members of the nongeneric Box are absent", items.All(i => i.Label != "Other"));
    }

    /// <summary>Where the code around does not parse yet, the names before the dot are read as text.</summary>
    [Fact]
    public void Completion_after_a_name_chain_that_did_not_bind()
    {
        const string types = """
            import System;
            public class Box<T> { public: static Make() : i32 => 1; }
            public class Node { public: Node? next; i32 value; Node? Next { get => next; } }
            """;
        Offers("a generic type's name: `Box<i32>.`", types + "public class Shop { Box<i32>.$$ }", "Make");
        Offers("a field chain from a type's static", types + "public class Pair { public: Node first = new Node(); } public class Shop { public: static Pair Root = new Pair(); } public class Other { Shop.Root.first.$$ }", "value");
        Offers("a namespace then a type after a bracket", types + "public class Shop { ( System.IO.File.$$ }", "Exists");
        Offers("`this.`", types + "public class Shop { public: i32 count; this.$$ }", "count");
        Offers("`str.`", types + "public class Shop { str.$$ }", "Join");
        Offers("`any.`", types + "public class Shop { any.$$ }", "Undescribed");
        Offers("a namespace then a type: `System.IO.File.`", types + "public class Shop { System.IO.File.$$ }", "Exists");
        Offers("a type of an imported namespace", types + "public class Shop { Console.$$ }", "WriteLine");
        Offers("a type taken by name", "import Array from System;\npublic class Shop { Array.$$ }", "Sort");
    }

    [Fact]
    public void Type_parameters_are_names_in_scope()
    {
        Offers("a generic class's parameter in its method", "public class Box<TItem> { public: Get() { TI$$ } }\n", "TItem");
        Offers("a generic function's parameter in its body", "F<TValue>(TValue v) { TV$$ }\n", "TValue");
    }

    [Fact]
    public void Hover_on_declarations_and_type_parameters()
    {
        const string text = """
            import System;
            public class Shop
            {
            public:
                i32 count;
                i32 Total { get => count; }
                Get<TItem>(TItem item) : TItem => item;
            }
            public enum Kind { A, B }
            """;
        var (analysis, _) = Open(text);
        string Hover(string marker, int delta = 0)
        {
            int at = text.Replace("\r\n", "\n").IndexOf(marker, StringComparison.Ordinal) + delta;
            return workspace.Value.Service.Hover(analysis, at)?.Signature ?? "none";
        }
        Check("hover on a type's name where it is declared", Hover("Shop") .Contains("Shop", StringComparison.Ordinal), Hover("Shop"));
        Check("hover on a field's name where it is declared", Hover("count;") .Contains("count", StringComparison.Ordinal), Hover("count;"));
        Check("hover on a property's name where it is declared", Hover("Total {").Contains("Total", StringComparison.Ordinal), Hover("Total {"));
        Check("hover on a type parameter where it is used", Hover("TItem item", 1).Contains("TItem", StringComparison.Ordinal), Hover("TItem item", 1));
    }

    [Fact]
    public void Signature_help_in_calls_that_do_not_bind()
    {
        const string text = """
            import System;
            public class Calc { public: new(i32 seed) { } Add(i32 a, i32 b) : i32 => a + b; }
            G(i32 x) : i32 => x;
            """;
        SignatureHelp? At(string body)
        {
            var (analysis, offset) = Open(text + body);
            return workspace.Value.Service.Signatures(analysis, offset);
        }
        var nested = At("F() : i32 => G(G(1)$$\n");
        Check("after a nested call's brackets: the outer call", nested is { Signatures.Count: > 0 }, nested is null ? "none" : string.Join(" | ", nested.Signatures.Select(s => s.Label)));
        var member = At("F(Calc c) { c.Add(1, $$ }\n");
        Check("an unfinished method call: its signatures, the second parameter", member is { ActiveParameter: 1 } && member.Signatures.Any(s => s.Label.Contains("Add", StringComparison.Ordinal)),
            member is null ? "none" : string.Join(" | ", member.Signatures.Select(s => s.Label)));
        var made = At("F() { Calc c = new Calc($$ }\n");
        Check("an unfinished `new`: the constructors", made is { Signatures.Count: > 0 }, made is null ? "none" : string.Join(" | ", made.Signatures.Select(s => s.Label)));
    }

    [Fact]
    public void Outline_and_tokens_of_every_kind_of_declaration()
    {
        const string text = """
            import System;
            import System.Collections as Coll;
            import List, Map from System.Collections as L, M;
            public interface IShape { Area() : f64; }
            public enum Kind { A, B }
            public bitflag enum Bits { A = 1, B = 2, All = allbits }
            public value Point { public: i32 x; i32 Size { get => x; } }
            public class Box<T : value> { }
            F<T : unmanaged>(T x) : T => x;
            """;
        var (analysis, _) = Open(text);
        static IEnumerable<DocumentSymbol> All(IEnumerable<DocumentSymbol> symbols) => symbols.SelectMany(s => All(s.Children).Prepend(s));
        var outline = All(analysis.Outline).ToList();
        Check("outline: an interface, enums, a value and a property", outline.Any(s => s.Name == "IShape" && s.Kind == CompletionKind.Interface)
            && outline.Any(s => s.Name == "Kind" && s.Kind == CompletionKind.Enum) && outline.Any(s => s.Name == "Point" && s.Kind == CompletionKind.Struct)
            && outline.Any(s => s.Name == "Size" && s.Kind == CompletionKind.Property), string.Join(", ", outline.Select(s => $"{s.Name}:{s.Kind}")));
        string norm = text.Replace("\r\n", "\n");
        SemanticToken? TokenAt(string marker, int delta = 0)
        {
            int at = norm.IndexOf(marker, StringComparison.Ordinal) + delta;
            return analysis.Tokens.Where(t => t.Offset <= at && at < t.Offset + t.Length).Cast<SemanticToken?>().FirstOrDefault();
        }
        string Describe(SemanticToken? t) => t is { } x ? $"{norm.Substring(x.Offset, x.Length)}:{x.Kind}" : "none";
        Check("tokens: `from` in an import is a keyword", TokenAt(" from System.Collections as L", 1) is { Kind: SemanticKind.Keyword }, Describe(TokenAt(" from System.Collections as L", 1)));
        Check("tokens: a namespace's alias", TokenAt("Coll;") is { Kind: SemanticKind.Namespace }, Describe(TokenAt("Coll;")));
        Check("tokens: a type taken by name, and its alias", TokenAt("List, Map") is { Kind: SemanticKind.Class } && TokenAt("L, M;") is { Kind: SemanticKind.Class },
            Describe(TokenAt("List, Map")) + " " + Describe(TokenAt("L, M;")));
        Check("tokens: a constraint word is a keyword", TokenAt("value> { }") is { Kind: SemanticKind.Keyword } && TokenAt("unmanaged>") is { Kind: SemanticKind.Keyword },
            Describe(TokenAt("value> { }")) + " " + Describe(TokenAt("unmanaged>")));
        Check("tokens: `allbits` is a keyword", TokenAt("allbits") is { Kind: SemanticKind.Keyword }, Describe(TokenAt("allbits")));
    }
}
