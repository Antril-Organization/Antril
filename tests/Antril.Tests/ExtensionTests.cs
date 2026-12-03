using System.Text.Json;
using System.Text.RegularExpressions;
using Antril.Binding;
using Antril.Services;
using Antril.Syntax;
using Larva.Hir.Services;

namespace Antril.Tests;

/// <summary>
/// The editor extension (vscode-antril) against the compiler it writes for: what a snippet inserts is a program the
/// compiler takes, the grammar knows every word the lexer does, and every kind of semantic token the language server
/// sends has a color to be shown in.
/// </summary>
public sealed partial class ExtensionTests : CheckedTest
{
    private static string Extension => Path.Combine(Repositories.Antril, "vscode-antril");

    [GeneratedRegex(@"\$\{\d+:([^}]*)\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"\$\{\d+\}|\$\d+")]
    private static partial Regex Stop();

    /// <summary>A snippet as it is right after inserting it: each placeholder with its default text, each stop empty.</summary>
    private static string Inserted(JsonElement snippet)
    {
        var body = snippet.GetProperty("body");
        string text = body.ValueKind == JsonValueKind.Array ? string.Join("\n", body.EnumerateArray().Select(l => l.GetString())) : body.GetString()!;
        return Stop().Replace(Placeholder().Replace(text, "$1"), "");
    }

    /// <summary>Where a snippet is written: at the top of a file, among a type's members or among a function's statements.</summary>
    private static string Placed(string name, string text) => name switch
    {
        "Property" => "class Holder { i32 field; public: " + text + " }",
        "If" or "If else" or "Loop while" => "F(bool condition) { " + text + " }",
        "Loop over a range" => "F(i32 n) { " + text + " }",
        "Loop over items" => "F(i32[] items) { " + text + " }",
        // The arm is left to be written: its pattern and what it gives are filled as a person would.
        "Switch" => "F(i32 value) : i32 { i32 pattern = 0; return " + text.Replace("pattern => ,", "1 => 1,").Replace("_ => ,", "_ => 0,").Replace("switch (value)", "value switch") + "; }",
        "Try" or "Print" or "Unsafe" => "F() { " + text + " }",
        // The body is left to be written: what it returns is filled as a person would.
        "Function" => text.Replace("{\n\t\n}", "{\n\treturn 0;\n}"),
        // The layout attributes are in the namespace the snippet's description names.
        "C union" or "C packed struct" => "import System.Runtime.InteropServices;\n" + text,
        _ => text,
    };

    [Fact]
    public void Every_snippet_inserts_code_the_compiler_takes()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(Extension, "snippets", "antril.json")));
        var prefixes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var snippet in document.RootElement.EnumerateObject())
        {
            string prefix = snippet.Value.GetProperty("prefix").GetString()!;
            Check($"snippet `{snippet.Name}`: a prefix of its own and a description", prefixes.Add(prefix) && snippet.Value.GetProperty("description").GetString()!.Length > 0, prefix);
            string inserted = Inserted(snippet.Value);
            string source = (inserted.StartsWith("import System;", StringComparison.Ordinal) ? "" : "import System;\n") + Placed(snippet.Name, inserted);
            var result = AntrilCompiler.Compile([.. CoreLibrary.Sources, new SourceText(source, "snippet.ant")], "Snippet");
            Check($"snippet `{snippet.Name}` ({prefix}) compiles as inserted", result.Success,
                string.Join("; ", result.Diagnostics.Take(3).Select(d => d.ToString())) + "\n" + source);
        }
    }

    /// <summary>The words of every pattern of the grammar that is a list of words: `\b(a|b|c)\b`.</summary>
    private static HashSet<string> GrammarWords()
    {
        var words = new HashSet<string>(StringComparer.Ordinal);
        void Walk(JsonElement node)
        {
            if (node.ValueKind == JsonValueKind.Array) { foreach (var item in node.EnumerateArray()) Walk(item); return; }
            if (node.ValueKind != JsonValueKind.Object) return;
            foreach (var property in node.EnumerateObject())
            {
                if (property.Name is "match" or "begin" && property.Value.ValueKind == JsonValueKind.String)
                    foreach (Match word in Regex.Matches(property.Value.GetString()!, @"[A-Za-z_][A-Za-z0-9_]*"))
                        words.Add(word.Value);
                else Walk(property.Value);
            }
        }
        using var grammar = JsonDocument.Parse(File.ReadAllText(Path.Combine(Extension, "syntaxes", "antril.tmLanguage.json")));
        Walk(grammar.RootElement);
        return words;
    }

    [Fact]
    public void The_grammar_knows_every_word_of_the_language()
    {
        var words = GrammarWords();
        var missing = Lexer.Keywords.Keys.Where(k => !words.Contains(k)).Order(StringComparer.Ordinal).ToList();
        Check("every keyword of the lexer is colored by the grammar", missing.Count == 0, string.Join(" ", missing));
        // The words that are keywords only where they are written (the parser asks for them by their text).
        string[] contextual = ["and", "attribute", "base", "const", "exception", "func", "get", "left", "mut", "not", "or", "region", "right", "set", "unsafe", "variadic", "when", "with",
            "ext", "record", "value", "op", "from", "destroy", "delete", "await", "async", "extern", "out", "final", "file", "private"];
        var absent = contextual.Where(k => !words.Contains(k)).ToList();
        Check("and every word that is a keyword where it is written", absent.Count == 0, string.Join(" ", absent));
    }

    [Fact]
    public void Every_kind_of_semantic_token_has_a_color()
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(Extension, "package.json")));
        var contributes = manifest.RootElement.GetProperty("contributes");
        var scopes = contributes.GetProperty("semanticTokenScopes")[0].GetProperty("scopes").EnumerateObject().Select(p => p.Name.Split('.')[0]).ToHashSet(StringComparer.Ordinal);
        // The token types an editor colors without being told how (the standard ones of the protocol).
        string[] standard = ["namespace", "class", "enum", "interface", "struct", "typeParameter", "type", "parameter", "variable", "property", "enumMember",
            "decorator", "event", "function", "method", "macro", "label", "comment", "string", "keyword", "number", "regexp", "operator"];
        var uncolored = Enum.GetNames<SemanticKind>().Select(n => char.ToLowerInvariant(n[0]) + n[1..]).Where(n => !standard.Contains(n) && !scopes.Contains(n)).ToList();
        Check("every token type the language sends is a standard one or has a scope in the extension", uncolored.Count == 0, string.Join(" ", uncolored));

        // What the manifest names is in the extension's folder.
        var files = new List<string> { manifest.RootElement.GetProperty("main").GetString()!, manifest.RootElement.GetProperty("icon").GetString()! };
        foreach (var language in contributes.GetProperty("languages").EnumerateArray())
        {
            files.Add(language.GetProperty("configuration").GetString()!);
            files.Add(language.GetProperty("icon").GetProperty("light").GetString()!);
            files.Add(language.GetProperty("icon").GetProperty("dark").GetString()!);
        }
        files.AddRange(contributes.GetProperty("grammars").EnumerateArray().Select(g => g.GetProperty("path").GetString()!));
        files.AddRange(contributes.GetProperty("snippets").EnumerateArray().Select(s => s.GetProperty("path").GetString()!));
        var lost = files.Where(f => !File.Exists(Path.Combine(Extension, f))).ToList();
        Check("every file the manifest names exists", lost.Count == 0, string.Join(" ", lost));
    }
}
