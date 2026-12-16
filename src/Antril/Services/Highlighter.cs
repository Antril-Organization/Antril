using System.Text;
using System.Text.Json.Nodes;
using Antril.Syntax;

namespace Antril.Services
{
    /// <summary>
    /// A text's parts as the lexer reads them, each with what it is to a reader (<c>keyword</c>, <c>type</c>, <c>string</c>…),
    /// comments included. Nothing is bound: a piece of a program that does not compile is colored too.
    /// </summary>
    public static class Highlighter
    {
        /// <summary>Words the lexer reads as names that are keywords where they stand.</summary>
        private static readonly HashSet<string> ContextualKeywords =
        [
            "private", "file", "base", "this", "async", "await", "record", "ext", "exception", "attribute", "reactive", "computed",
            "reacts", "region", "unsafe", "variadic", "out", "extern", "final", "abstract", "const", "func", "op", "when", "delete", "effect",
            "from", "default", "and", "or", "not", "with", "get", "set", "value",
        ];

        private static readonly HashSet<string> ContextualTypes = ["str", "char", "any"];

        /// <summary><c>[{start, length, kind, class}]</c>: places in bytes of the text in UTF-8 (what a <c>str</c> counts in).</summary>
        public static JsonArray Tokens(string text)
        {
            var tokens = Lexer.Tokenize(new SourceText(text, "text.ant"), new DiagnosticBag());
            var answer = new JsonArray();
            int units = 0, bytes = 0;
            int Bytes(int to)
            {
                bytes += Encoding.UTF8.GetByteCount(text.AsSpan(units, to - units));
                units = to;
                return bytes;
            }
            void Add(int from, int to, string kind, string? what)
            {
                int start = Bytes(from);
                answer.Add((JsonNode)new JsonObject { ["start"] = start, ["length"] = Bytes(to) - start, ["kind"] = kind, ["class"] = what });
            }
            int at = 0;
            for (int i = 0; i < tokens.Count; i++)
            {
                var token = tokens[i];
                int start = Math.Clamp(token.Span.Start, at, text.Length);
                Comments(text, at, start, Add);
                if (token.Kind == TokenKind.EndOfFile)
                {
                    at = start;
                    break;
                }
                int end = Math.Clamp(token.Span.Start + token.Span.Length, start, text.Length);
                if (end > start)
                    Add(start, end, char.ToLowerInvariant(token.Kind.ToString()[0]) + token.Kind.ToString()[1..], Class(tokens, i));
                at = end;
            }
            Comments(text, at, text.Length, Add);
            return answer;
        }

        /// <summary>The comments between two tokens: only spaces and comments are there.</summary>
        private static void Comments(string text, int from, int to, Action<int, int, string, string?> add)
        {
            for (int i = from; i + 1 < to;)
            {
                if (text[i] != '/' || text[i + 1] is not ('/' or '*'))
                {
                    i++;
                    continue;
                }
                bool line = text[i + 1] == '/';
                int close = line ? text.IndexOf('\n', i, to - i) : text.IndexOf("*/", i + 2, to - i - 2, StringComparison.Ordinal);
                int end = close < 0 ? to : line ? close : close + 2;
                if (line && end > i && text[end - 1] == '\r')
                    end--;
                bool doc = line && i + 2 < end && text[i + 2] == '/';
                add(i, end, "comment", doc ? "doc" : "comment");
                i = end;
            }
        }

        private static string? Class(List<Token> tokens, int i)
        {
            var token = tokens[i];
            switch (token.Kind)
            {
                case TokenKind.String or TokenKind.Char or TokenKind.InterpolationStart or TokenKind.InterpolationEnd or TokenKind.HoleFormat:
                    return "string";
                case TokenKind.Integer or TokenKind.Float:
                    return "number";
                case TokenKind.True or TokenKind.False or TokenKind.Null:
                    return "literal";
                case TokenKind.Identifier:
                    break;
                default:
                    return Lexer.IsPrimitive(token.Kind) || token.Kind == TokenKind.Void ? "type" : token.Kind >= TokenKind.Import ? "keyword" : null;
            }
            string name = token.Text;
            var next = i + 1 < tokens.Count ? tokens[i + 1].Kind : TokenKind.EndOfFile;
            if (ContextualTypes.Contains(name))
                return "type";
            if (ContextualKeywords.Contains(name))
            {
                // `value`, `get`, `set`, `default`… are also ordinary names: a keyword only where one is expected.
                bool keyword = name switch
                {
                    "get" or "set" => next is TokenKind.Arrow or TokenKind.OpenBrace or TokenKind.Semicolon,
                    "value" => next is TokenKind.Identifier,
                    "default" => next is TokenKind.OpenParen,
                    "this" or "base" => true,
                    _ => next is not (TokenKind.Equal or TokenKind.Dot or TokenKind.Comma or TokenKind.CloseParen),
                };
                if (keyword)
                    return "keyword";
            }
            if (next == TokenKind.OpenParen)
                return "function";
            // A name that starts with a capital letter names a type or a namespace in Antril's style.
            return name.Length > 0 && char.IsUpper(name[0]) ? "type" : null;
        }
    }
}
