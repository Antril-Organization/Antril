using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Antril.Syntax;

namespace Antril.Pack
{
    /// <summary>
    /// Views (.weave files) written as Antril: larva reads a view's markup and sends its fragments (the code in braces),
    /// numbered; here they become a class's members over <c>System.Web.Components.Component</c> (ViewEval, ViewItems,
    /// ViewHandle...: one branch per fragment). When a class of the view's name is declared in Antril, the members join
    /// it (they are written at the end of its file and both declarations become one); otherwise the view is the class.
    /// What is wrong in a fragment is reported where it is in the view.
    /// </summary>
    internal sealed class AntrilViews
    {
        /// <summary>Where a piece of the view went in the code written for it.</summary>
        private readonly record struct Segment(int Written, int InView, int Length, bool Inference);

        /// <summary>The code written for a view, in its own source or at the end of its class's file.</summary>
        private sealed class Written
        {
            public required string ViewPath { get; init; }
            public required SourceText View { get; init; }
            public required int From { get; init; }
            public required List<Segment> Segments { get; init; }
            public required string Namespace { get; init; }
            public required string Class { get; init; }
            /// <summary>The source the view's code is in (its own, or its class's file with the code at its end).</summary>
            public required SourceText Source { get; set; }
        }

        // ── What views are in Antril ───────────────────

        /// <summary>The word Antril imports with (<c>import</c>): <c>@import</c> in a view, whatever the lexer calls it.</summary>
        internal static string ImportWord { get; } = Lexer.Keywords.First(k => k.Value == TokenKind.Import).Key;

        /// <summary>
        /// The directives Antril gives views, each written as Antril code: <c>@import</c> (the import keyword's word),
        /// <c>@using</c> (the same), <c>@inherits</c>, <c>@implements</c>, <c>@attribute</c> and <c>@typeparam</c>.
        /// </summary>
        internal static (string Name, string Help, string Example)[] Directives { get; } =
        [
            (ImportWord, $"Names from a namespace, as Antril's `{ImportWord}` takes them", $"@{ImportWord} System.Text"),
            ("using", $"The same as @{ImportWord}", "@using App.Model"),
            ("inherits", "The class the component derives from (a Component)", "@inherits Page"),
            ("implements", "Interfaces the component's class implements", "@implements IDisposable"),
            ("attribute", "An attribute on the component's class, as Antril writes attributes", "@attribute [Obsolete(\"Use Counter2\")]"),
            ("typeparam", "A type parameter of the component's class", "@typeparam T"),
        ];

        /// <summary>What larva reads views with (<c>info</c>'s <c>views</c>): Antril's strings, comments and directives.</summary>
        internal static JsonObject Syntax() => new()
        {
            ["quotes"] = new JsonArray("\"", "'"),
            ["escape"] = "\\",
            ["lineComment"] = "//",
            ["blockComment"] = new JsonArray("/*", "*/"),
            ["directives"] = new JsonArray([.. Directives.Select(d => (JsonNode)new JsonObject { ["name"] = d.Name, ["help"] = d.Help, ["example"] = d.Example })]),
        };

        private readonly List<Written> written = [];
        private readonly Dictionary<SourceText, List<Written>> bySource = new(ReferenceEqualityComparer.Instance);

        /// <summary>
        /// Sources with the views' code: a view whose class is declared in one of <paramref name="sources"/> is written at
        /// the end of that file; the others are sources of their own (named by the view).
        /// </summary>
        public List<SourceText> Sources(List<SourceText> sources, JsonArray views, IReadOnlyList<Larva.Hir.HirAssembly> references)
        {
            var result = new List<SourceText>(sources);
            var originals = sources.ToArray();
            var (units, _) = Parser.ParseAll(originals, new DiagnosticBag[originals.Length], references, new DiagnosticBag(), parallel: false);
            var declarations = units.Select(unit =>
            {
                var classes = new List<(TypeDecl Type, string Namespace)>();
                Collect(unit.Members, "", classes);
                return classes;
            }).ToArray();
            foreach (var view in views)
            {
                if (view is not JsonObject v)
                    continue;
                string path = v["path"]!.GetValue<string>();
                string className = v["class"]!.GetValue<string>();
                string ns = v["namespace"]?.GetValue<string>() ?? "";
                int index = Array.FindIndex(declarations, types => types.Any(t => Matches(t, className, ns)));
                var builder = new Writer(v["text"]?.GetValue<string>() ?? "");
                if (index >= 0)
                {
                    var code = result[index];
                    string prefix = code.Text + (code.Text.EndsWith('\n') ? "" : "\n") + "\n";
                    builder.Start(prefix.Length);
                    Write(builder, v, className, ns, standalone: false);
                    var source = new SourceText(prefix + builder.Text, code.Path) { ViewFrom = Math.Min(code.ViewFrom, code.Text.Length) };
                    if (bySource.Remove(code, out var earlier))
                    {
                        foreach (var entry in earlier)
                            entry.Source = source;
                        bySource.Add(source, earlier);
                    }
                    result[index] = source;
                    Record(source, path, builder, code.Text.Length, ns, className);
                }
                else
                {
                    Write(builder, v, className, ns, standalone: true);
                    var source = new SourceText(builder.Text, path) { ViewFrom = 0 };
                    result.Add(source);
                    Record(source, path, builder, 0, ns, className);
                }
            }
            return result;
        }

        private void Record(SourceText source, string path, Writer builder, int from, string ns, string className)
        {
            var entry = new Written { ViewPath = path, View = new SourceText(builder.View, path), From = from, Segments = builder.Segments, Namespace = ns, Class = className, Source = source };
            written.Add(entry);
            if (!bySource.TryGetValue(source, out var entries))
                bySource.Add(source, entries = []);
            entries.Add(entry);
        }

        private static bool Matches((TypeDecl Type, string Namespace) declaration, string className, string ns) =>
            declaration.Type.Kind is TypeKind.Class or TypeKind.BaseClass or TypeKind.RecordClass
            && declaration.Type.Generics.Length == 0 && declaration.Type.Name == className && declaration.Namespace == ns;

        /// <summary>Joins each view's class with the class of its name in the same file (the view's members added to it).</summary>
        public CompilationUnit[] Join(CompilationUnit[] units, DiagnosticBag diagnostics)
        {
            for (int u = 0; u < units.Length; u++)
            {
                var unit = units[u];
                var entries = Find(unit.Source);
                int from = entries.Count > 0 ? entries[0].From : 0;
                if (from == 0)
                    continue;
                var members = unit.Members;
                for (int i = 0; i < entries.Count; i++)
                {
                    var view = entries[i];
                    int end = i + 1 < entries.Count ? entries[i + 1].From : unit.Source.Text.Length;
                    var found = new List<(TypeDecl Type, string Namespace)>();
                    Collect(members, "", found);
                    var mine = found.Where(f => Matches(f, view.Class, view.Namespace)).ToList();
                    var theirs = mine.FirstOrDefault(f => f.Type.Span.Start < from).Type;
                    var generated = mine.FirstOrDefault(f => f.Type.Span.Start >= view.From && f.Type.Span.Start < end).Type;
                    if (theirs is null || generated is null)
                        continue;
                    var joined = theirs with
                    {
                        Attributes = [.. theirs.Attributes, .. generated.Attributes],
                        Members = [.. theirs.Members, .. generated.Members],
                        ViewSpan = generated.Span,
                        // The class's own bases, then the view's interfaces (`@implements`: after its base).
                        Bases = theirs.Bases.Length == 0 ? generated.Bases : [.. theirs.Bases, .. generated.Bases.Skip(1)],
                        ViewBase = theirs.Bases.Length == 0 ? null : generated.Bases.FirstOrDefault(),
                    };
                    members = Replace(members, theirs, joined, generated);
                }
                // An import the file has already is not repeated.
                var imports = new List<ImportDirective>();
                foreach (var import in unit.Imports)
                {
                    bool repeated = import.Span.Start >= from && import.Alias is null && import.Picked is null
                        && imports.Any(i => i.Name.ToString() == import.Name.ToString() && i.Alias is null && i.Picked is null);
                    if (!repeated)
                        imports.Add(import);
                }
                units[u] = unit with { Members = members, Imports = [.. imports] };
            }
            return units;
        }

        private static void Collect(MemberDecl[] members, string ns, List<(TypeDecl, string)> found)
        {
            foreach (var member in members)
            {
                if (member is TypeDecl type)
                    found.Add((type, ns));
                else if (member is NamespaceDecl inner)
                    Collect(inner.Members, ns.Length == 0 ? inner.Name.ToString() : ns + "." + inner.Name, found);
            }
        }

        /// <summary>The members with <paramref name="old"/> replaced and <paramref name="removed"/> taken out (empty namespaces kept: they declare nothing).</summary>
        private static MemberDecl[] Replace(MemberDecl[] members, TypeDecl old, TypeDecl replacement, TypeDecl removed)
        {
            var result = new List<MemberDecl>();
            foreach (var member in members)
            {
                if (ReferenceEquals(member, removed))
                    continue;
                if (ReferenceEquals(member, old))
                    result.Add(replacement);
                else if (member is NamespaceDecl inner)
                    result.Add(inner with { Members = Replace(inner.Members, old, replacement, removed) });
                else
                    result.Add(member);
            }
            return [.. result];
        }

        /// <summary>
        /// The view whose code <paramref name="source"/> has: the source written for it, or one parsed from the same text
        /// (an editor's analysis may reuse the text an earlier one parsed).
        /// </summary>
        private IReadOnlyList<Written> Find(SourceText source)
        {
            if (bySource.TryGetValue(source, out var entries))
                return entries;
            var matching = written.FirstOrDefault(w => SamePath(w.Source.Path, source.Path) && w.Source.Text == source.Text);
            return matching is null ? [] : bySource[matching.Source];
        }

        /// <summary>Where a diagnostic is: in the view (its file, line and column) when it is in a view's code.</summary>
        public (string File, int Line, int Column)? InView(Diagnostic diagnostic) =>
            ToView(diagnostic.Source, diagnostic.Span.Start) is { } at ? (at.View.ViewPath, at.Line, at.Column) : null;

        /// <summary>
        /// Where <paramref name="offset"/> of a source with a view's code is in the view (1-based line and column): what was
        /// written from the view, where it is; what was written around it, at the piece before it (the tag or fragment it is
        /// for). Null before the view's code; with <paramref name="exact"/>, null outside the pieces too.
        /// </summary>
        private (Written View, int Offset, int Line, int Column)? ToView(SourceText source, int offset, bool exact = false)
        {
            if (Find(source).LastOrDefault(w => w.From <= offset) is not { } view)
                return null;
            int? inView = exact ? null : 0;
            foreach (var segment in view.Segments)
            {
                if (segment.Written > offset)
                    break;
                if (offset <= segment.Written + segment.Length)
                    inView = segment.InView + (offset - segment.Written);
                else if (!exact)
                    inView = segment.InView;
                else
                    inView = null;
            }
            if (inView is not int at)
                return null;
            at = Math.Min(at, view.View.Text.Length);
            var (line, column) = view.View.LineColumn(at);
            return (view, at, line, column);
        }

        // ── The editor ─────────────────────────────────

        /// <summary>The source with the code of the view at <paramref name="viewPath"/>, or null.</summary>
        public SourceText? SourceOf(string viewPath) =>
            written.FirstOrDefault(w => SamePath(w.ViewPath, viewPath))?.Source;

        /// <summary>Where the view's code starts in <paramref name="source"/> (its length when it has no view's code).</summary>
        public int CodeFrom(SourceText source) => Math.Min(source.ViewFrom, source.Text.Length);

        /// <summary>Where <paramref name="offset"/> of a view is in the code written for it, when it is in a piece of code.</summary>
        public int? ToCode(string viewPath, int offset)
        {
            if (written.FirstOrDefault(w => SamePath(w.ViewPath, viewPath)) is not { } view)
                return null;
            foreach (var segment in view.Segments)
                if (!segment.Inference && segment.InView <= offset && offset <= segment.InView + segment.Length)
                    return segment.Written + (offset - segment.InView);
            return null;
        }

        /// <summary>
        /// A 0-based line and character of the file at <paramref name="path"/> as the analysis saw it, where it is in the
        /// file the editor has: in a view when it is in a view's code (null when it is in code the view does not have), as
        /// it is otherwise.
        /// </summary>
        public (string Path, int Line, int Character)? ToEditor(string path, int line, int character, bool exact = true)
        {
            var view = written.FirstOrDefault(w => SamePath(w.Source.Path, path));
            if (view is null)
                return (path, line, character);
            int offset = Offset(view.Source.Text, line, character);
            if (offset < view.From)
                return (path, line, character);
            if (ToView(view.Source, offset, exact) is not { } at)
                return null;
            return (at.View.ViewPath, at.Line - 1, at.Column - 1);
        }

        /// <summary>Where a view's line and character (0-based) are in the code written for it, when in a piece of code.</summary>
        public (int Line, int Character)? ToCode(string viewPath, int line, int character)
        {
            if (written.FirstOrDefault(w => SamePath(w.ViewPath, viewPath)) is not { } view)
                return null;
            if (ToCode(viewPath, Offset(view.View.Text, line, character)) is not int at)
                return null;
            var (codeLine, codeColumn) = view.Source.LineColumn(at);
            return (codeLine - 1, codeColumn - 1);
        }

        private static bool SamePath(string a, string b) =>
            string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

        private static int Offset(string text, int line, int character)
        {
            int offset = 0;
            for (int l = 0; l < line && offset < text.Length; l++)
            {
                int next = text.IndexOf('\n', offset);
                if (next < 0)
                    return text.Length;
                offset = next + 1;
            }
            return Math.Min(text.Length, offset + character);
        }

        // ── Writing ────────────────────────────────────

        /// <summary>Code with the pieces of the view in it, and where each piece went.</summary>
        private sealed class Writer(string view)
        {
            private readonly StringBuilder text = new();
            private int start;

            public string View { get; } = view;
            public List<Segment> Segments { get; } = [];
            public string Text => text.ToString();

            public void Start(int offset) => start = offset;

            public Writer Put(string code)
            {
                text.Append(code);
                return this;
            }

            /// <summary>A piece of the view (at <paramref name="at"/> in it), as it is.</summary>
            public Writer Piece(string code, int at, bool inference = false)
            {
                Segments.Add(new Segment(start + text.Length, at, code.Length, inference));
                text.Append(code);
                return this;
            }

            public Writer Line(string code = "") => Put(code + "\n");
        }

        private static string Str(JsonNode? node) => node?.GetValue<string>() ?? "";

        private static int Int(JsonNode? node) => node?.GetValue<int>() ?? 0;

        private static void Write(Writer w, JsonObject view, string className, string ns, bool standalone)
        {
            // Generated references are qualified so the defaults need not alter a joined file's name resolution.
            if (standalone)
                foreach (string import in new[] { "System", "System.Collections", "System.Web", "System.Web.Components" })
                    w.Line($"{ImportWord} {import};");
            // The view's directives (larva before them: its `imports` and `base`), each as Antril writes it.
            var directives = view["directives"] is JsonArray list
                ? [.. list.OfType<JsonObject>().Select(d => (Name: Str(d["name"]), Text: Str(d["text"]), Start: Int(d["start"])))]
                : (view["imports"] as JsonArray ?? []).OfType<JsonObject>().Select(i => (Name: "using", Text: Str(i["name"]), Start: Int(i["start"])))
                    .Concat(view["base"] is JsonObject b ? [(Name: "inherits", Text: Str(b["name"]), Start: Int(b["start"]))] : [])
                    .ToList();
            List<(string Name, string Text, int Start)> Of(params string[] names) => [.. directives.Where(d => names.Contains(d.Name))];
            foreach (var import in Of(ImportWord, "using"))
                w.Put(ImportWord + " ").Piece(import.Text, import.Start).Line(";");
            bool scoped = ns.Length > 0;
            if (scoped)
                w.Line($"into namespace {ns}").Line("{");
            foreach (var prelude in view["prelude"] as JsonArray ?? [])
                w.Piece(Str(prelude!["text"]), Int(prelude["start"])).Line();
            foreach (var attribute in Of("attribute"))
                w.Piece(attribute.Text, attribute.Start).Line();
            w.Put($"public class {className}");
            var generics = Of("typeparam");
            for (int i = 0; i < generics.Count; i++)
                w.Put(i == 0 ? "<" : ", ").Piece(generics[i].Text, generics[i].Start).Put(i == generics.Count - 1 ? ">" : "");
            w.Put(" : ");
            if (Of("inherits").LastOrDefault() is { Name: not null } inherits)
                w.Piece(inherits.Text, inherits.Start);
            else
                w.Put("System.Web.Components.Component");
            foreach (var implements in Of("implements"))
                w.Put(", ").Piece(implements.Text, implements.Start);
            w.Line().Line("{");
            foreach (var code in view["code"] as JsonArray ?? [])
                w.Piece(Str(code!["text"]), Int(code["start"])).Line();
            w.Line("public:");
            w.Line($"override ViewTemplate() : str => {Quote(Str(view["template"]))};");
            var fragments = (view["fragments"] as JsonArray ?? []).OfType<JsonObject>().ToList();
            Method(w, "ViewEval(i32 viewId, System.Collections.List<any> viewLocals) : any?", "return null;", fragments, "expression", (f, at) =>
            {
                w.Put("return (").Piece(Str(f["text"]), at).Put(");");
            });
            Method(w, "ViewItems(i32 viewId, System.Collections.List<any> viewLocals) : System.Collections.List<any>", "return new System.Collections.List<any>();", fragments, "items", (f, at) =>
            {
                w.Put("System.Collections.List<any> viewItems = new System.Collections.List<any>(); loop (any viewItem in (").Piece(Str(f["text"]), at)
                    .Put(")) viewItems.Add(viewItem); return viewItems;");
            });
            Method(w, "ViewHandle(i32 viewId, System.Collections.List<any> viewLocals, any? viewEvent)", "", fragments, "handler", (f, at) =>
            {
                string body = Str(f["text"]);
                if (Mentions(body, "e"))
                    w.Put(Str(f["event"]) == "component" ? "any? e = viewEvent; " : "System.Web.Event e = (System.Web.Event)viewEvent; ");
                string trimmed = body.TrimEnd();
                w.Put("{ ").Piece(body, at).Put(trimmed.EndsWith(';') || trimmed.EndsWith('}') || trimmed.Length == 0 ? " }" : "; }").Put(" return;");
            });
            Method(w, "ViewAssign(i32 viewId, System.Collections.List<any> viewLocals, any? viewValue)", "", fragments, "assign", (f, at) =>
            {
                string target = Str(f["text"]);
                if (Str(f["coerce"]) == "no")
                {
                    w.Put("$type(").Piece(target, at, inference: true).Put(") viewNew = viewValue; ");
                }
                else
                {
                    w.Put("$type(").Piece(target, at, inference: true).Put(") viewNew = System.Web.Components.Component.ViewCoerce(viewValue, ").Piece(target, at).Put("); ");
                }
                w.Piece(target, at).Put(" = viewNew; return;");
            });
            Method(w, "ViewCreate(i32 viewId) : System.Web.Components.Component", "return new System.Web.Components.Component();", fragments, "create", (f, at) =>
            {
                w.Put("return new ").Piece(Str(f["tag"]), at).Put("();");
            });
            Method(w, "ViewSet(i32 viewId, System.Web.Components.Component viewChild, any? viewValue)", "", fragments, "set", (f, at) =>
            {
                string tag = Str(f["tag"]), member = Str(f["member"]);
                w.Put("$type(((").Piece(tag, Int(f["tagStart"]), inference: true).Put(")viewChild).").Piece(member, at, inference: true).Put(") viewNew = viewValue; ((")
                    .Piece(tag, Int(f["tagStart"])).Put(")viewChild).").Piece(member, at).Put(" = viewNew; return;");
            });
            Method(w, "ViewEmitter(i32 viewId, System.Web.Components.Component viewChild) : System.Web.Components.Emitter", "return new System.Web.Components.Emitter();", fragments, "emitter", (f, at) =>
            {
                // `on:reset` hears the component's `Reset` (an Emitter: Antril's members start with a capital).
                string member = Str(f["member"]);
                member = member.Length > 0 ? char.ToUpperInvariant(member[0]) + member[1..] : member;
                w.Put("return ((").Piece(Str(f["tag"]), Int(f["tagStart"])).Put(")viewChild).").Piece(member, at).Put(";");
            });
            w.Line("}");
            if (scoped)
                w.Line("}");
        }

        /// <summary>An override with a branch for each fragment of <paramref name="kind"/>, its loops' values declared first.</summary>
        private static void Method(Writer w, string signature, string fallback, List<JsonObject> fragments, string kind, Action<JsonObject, int> branch)
        {
            var mine = fragments.Where(f => Str(f["kind"]) == kind).ToList();
            if (mine.Count == 0)
                return;
            w.Line($"override {signature}").Line("{");
            foreach (var fragment in mine)
            {
                w.Put($"if (viewId == {Int(fragment["id"])}) {{ ");
                Locals(w, fragment);
                branch(fragment, Int(fragment["start"]));
                w.Line(" }");
            }
            if (fallback.Length > 0)
                w.Line(fallback);
            w.Line("}");
        }

        /// <summary>
        /// The values of the <c>@each</c> loops around a fragment (outermost first: item and index at 2d and 2d + 1), those it
        /// names or the loops inside name.
        /// </summary>
        private static void Locals(Writer w, JsonObject fragment)
        {
            var scopes = (fragment["scopes"] as JsonArray ?? []).OfType<JsonObject>().ToList();
            if (scopes.Count == 0)
                return;
            var uses = new StringBuilder(Str(fragment["text"])).Append(' ').Append(Str(fragment["member"]));
            var wanted = new bool[scopes.Count, 2];
            for (int d = scopes.Count - 1; d >= 0; d--)
            {
                string used = uses.ToString();
                wanted[d, 0] = Mentions(used, Str(scopes[d]["item"]));
                wanted[d, 1] = scopes[d]["index"] is not null && Mentions(used, Str(scopes[d]["index"]));
                if (wanted[d, 0])
                    uses.Append(' ').Append(Str(scopes[d]["collection"]));
            }
            for (int d = 0; d < scopes.Count; d++)
            {
                var scope = scopes[d];
                if (wanted[d, 0])
                {
                    w.Put("$element(").Piece(Str(scope["collection"]), Int(scope["collectionStart"])).Put(") ")
                        .Piece(Str(scope["item"]), Int(scope["itemStart"])).Put($" = viewLocals[{2 * d}]; ");
                }
                if (wanted[d, 1])
                    w.Put("i32 ").Piece(Str(scope["index"]), Int(scope["indexStart"])).Put($" = (i32)viewLocals[{2 * d + 1}]; ");
            }
        }

        private static bool Mentions(string code, string name) =>
            name.Length > 0 && Regex.IsMatch(code, @"(?<![\w.$])" + Regex.Escape(name) + @"(?!\w)");

        /// <summary>An Antril string literal.</summary>
        private static string Quote(string text)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in text)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < ' ')
                            sb.Append($"\\u{(int)c:x4}");
                        else
                            sb.Append(c);
                        break;
                }
            }
            return sb.Append('"').ToString();
        }
    }
}
