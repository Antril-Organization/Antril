using System.Diagnostics;
using Antril.Binding;
using Antril.Syntax;
using Larva.Hir.Services;
using H = Larva.Hir;

namespace Antril.Services
{
    /// <summary>
    /// The libraries a set of Antril documents is analyzed against (System.Core and others, as HIR), and the editor
    /// features over them: analyze a document, then ask <see cref="Service"/> for completions, hovers, definitions.
    /// </summary>
    public sealed class AntrilWorkspace(IReadOnlyList<H.HirAssembly> references)
    {
        public IReadOnlyList<H.HirAssembly> References { get; } = references;

        /// <summary>The references built for another GC (their own domain): using their objects is reported (AN1079).</summary>
        public HashSet<string> ExternalAssemblies { get; } = new(StringComparer.Ordinal);

        public LanguageService Service { get; } = new(AntrilView.Instance);

        /// <summary>What the project sets (its default access, whether borrows are on).</summary>
        public AntrilOptions Options { get; init; } = AntrilOptions.Default;

        /// <summary>
        /// The files parsed for earlier analyses (by path and text): only the files that changed are parsed again.
        /// </summary>
        public ParseCache Parsed { get; } = new();

        /// <summary>Binds the other files' bodies too, as compiling does (for tests: what an analysis without them must equal).</summary>
        internal bool EveryBody { get; init; }

        /// <summary>
        /// Parses and binds <paramref name="document"/> (with <paramref name="others"/>, the rest of its program) as it is,
        /// errors and all, recording what each part of it is. A file whose text is the one an earlier analysis parsed is not
        /// parsed again (<see cref="Parsed"/>); of the other files only the declarations are bound (and generic code), since
        /// the analysis keeps only what is in <paramref name="document"/>.
        /// </summary>
        /// <param name="views">What views' code needs after parsing (their classes joined with the classes of their names), as compiling does.</param>
        public AntrilAnalysis Analyze(SourceText document, IReadOnlyList<SourceText>? others = null, string assemblyName = "Program",
            Func<CompilationUnit[], DiagnosticBag, CompilationUnit[]>? views = null)
        {
            var watch = Stopwatch.StartNew();
            var sources = (others ?? []).Where(o => o.Path != document.Path).Prepend(document).ToArray();
            var diagnostics = new DiagnosticBag();
            var bags = new DiagnosticBag[sources.Length];
            var (units, table) = Parser.ParseAll(sources, bags, References, diagnostics, parallel: false, Parsed);
            if (views is not null)
                units = views(units, diagnostics);
            Parsed.Keep(sources.Select(s => s.Path));
            // A file found parsed is the text it was parsed from (what the diagnostics and the recorded spans name).
            document = units[0].Source;
            foreach (var bag in bags)
                diagnostics.AddRange(bag);
            var timings = new Dictionary<string, long> { ["parse"] = watch.ElapsedMilliseconds };
            var recorder = new BindingRecorder();
            var expanded = Variadic.Expand(Derive.Expand(units, diagnostics, References, table), diagnostics, References, table);
            timings["variadic"] = watch.ElapsedMilliseconds;
            var binder = new Binder(assemblyName, expanded, diagnostics, parallel: true, References) { Recorder = recorder, Operators = table, Options = Options, BodiesOf = EveryBody ? null : document };
            binder.ExternalAssemblies.UnionWith(ExternalAssemblies);
            var bindWatch = Stopwatch.StartNew();
            var assembly = binder.Bind(timings);
            timings["bind"] = bindWatch.ElapsedMilliseconds;
            var catalog = HirCatalog.Create([assembly, .. References]);
            timings["catalog"] = watch.ElapsedMilliseconds;
            return new AntrilAnalysis(document, units[0], catalog, catalog.Assemblies[0], recorder, diagnostics, watch.Elapsed.TotalMilliseconds) { Timings = timings };
        }
    }

    /// <summary>One Antril document analyzed: what is at each position, for <see cref="LanguageService"/>.</summary>
    public sealed class AntrilAnalysis : IDocumentAnalysis
    {
        private readonly SourceText source;
        private readonly CompilationUnit unit;
        private readonly CatalogAssembly program;
        private readonly List<RecordedSpan> spans;
        private readonly List<RecordedLocal> locals;
        private readonly List<RecordedBody> bodies;
        private readonly List<RecordedCall> calls;
        private readonly DiagnosticBag diagnostics;

        internal AntrilAnalysis(SourceText source, CompilationUnit unit, HirCatalog catalog, CatalogAssembly program, BindingRecorder recorder,
            DiagnosticBag diagnostics, double milliseconds)
        {
            this.source = source;
            this.unit = unit;
            Catalog = catalog;
            this.program = program;
            spans = [.. recorder.Spans.Where(s => s.Source == source)];
            locals = [.. recorder.Locals.Where(l => l.Source == source)];
            bodies = [.. recorder.Bodies.Where(b => b.Source == source)];
            calls = [.. recorder.Calls.Where(c => c.Source == source)];
            this.diagnostics = diagnostics;
            Milliseconds = milliseconds;
        }

        public HirCatalog Catalog { get; }

        /// <summary>How long parsing, binding and making the catalog took.</summary>
        public double Milliseconds { get; }

        /// <summary>Milliseconds per phase (parse, variadic, the binder's phases, bind, catalog; parse, variadic and catalog from the start).</summary>
        public IReadOnlyDictionary<string, long> Timings { get; init; } = new Dictionary<string, long>();

        public string Text => source.Text;

        private int SourceEnd => Math.Min(source.ViewFrom, source.Text.Length);

        private IEnumerable<ImportDirective> SourceImports => unit.Imports.Where(i => i.Span.Start < SourceEnd);

        /// <summary>Where an `import` goes: the start of the line after the last one (the start of the file without any).</summary>
        public int ImportOffset
        {
            get
            {
                int end = SourceImports.Select(i => Math.Min(i.Span.End, SourceEnd)).DefaultIfEmpty(-1).Max();
                if (end < 0)
                    return 0;
                int newline = source.Text.IndexOf('\n', end, SourceEnd - end);
                return newline < 0 ? SourceEnd : newline + 1;
            }
        }

        /// <summary>Whether the document imports anything yet (a first import is followed by a blank line).</summary>
        public bool HasImports => SourceImports.Any();

        private H.HirType Global(H.HirType type) => Catalog.Globalize(type, program);

        private SourceSpot Spot(TextSpan span)
        {
            var (line, column) = source.LineColumn(span.Start);
            return new SourceSpot(source.Path, line, column);
        }

        // ── Where a position is ────────────────────────────

        private RecordedBody? BodyAt(int offset)
        {
            RecordedBody? best = null;
            foreach (var body in bodies)
                if (body.Span.Start <= offset && offset <= body.Span.End && (best is null || body.Span.Length < best.Span.Length))
                    best = body;
            return best;
        }

        // Joined members keep their generated positions even though their owner lives in the original source.
        private static (string Namespace, TypeDecl Type)? JoinedViewAt(MemberDecl[] members, string ns, int offset)
        {
            foreach (var member in members)
            {
                if (member is TypeDecl { ViewSpan: { } span } type && span.Start <= offset && offset <= span.End)
                    return (ns, type);
                if (member is NamespaceDecl n
                    && JoinedViewAt(n.Members, ns.Length == 0 ? n.Name.ToString() : $"{ns}.{n.Name}", offset) is { } found)
                    return found;
            }
            return null;
        }

        /// <summary>The namespace and type declarations around a position, outermost first.</summary>
        private (string Namespace, TypeDecl? Type) DeclarationsAt(int offset)
        {
            string ns = "";
            TypeDecl? type = null;
            var members = unit.Members;
            if (offset >= SourceEnd && JoinedViewAt(members, ns, offset) is { } view)
            {
                ns = view.Namespace;
                type = view.Type;
                members = type.Members;
            }
            bool found = true;
            while (found)
            {
                found = false;
                foreach (var member in members)
                {
                    if (member.Span.Start > offset || offset > member.Span.End)
                        continue;
                    if (member is NamespaceDecl n)
                    {
                        ns = ns.Length == 0 ? n.Name.ToString() : $"{ns}.{n.Name}";
                        members = n.Members;
                        found = true;
                    }
                    else if (member is TypeDecl t)
                    {
                        type = t;
                        members = t.Members;
                        found = true;
                    }
                    break;
                }
            }
            return (ns, type);
        }

        private CatalogType? TypeAt(int offset)
        {
            if (BodyAt(offset) is { } body)
                return Catalog.Resolve(body.Method.Owner.Token, program);
            var (ns, type) = DeclarationsAt(offset);
            return type is null ? Catalog.Find(program.Name, ns, "$Module", 0) : Catalog.Find(program.Name, ns, type.Name, type.Generics.Length);
        }

        /// <summary>The namespaces whose names a position sees: its own and its parents, and the file's imports.</summary>
        private List<string> VisibleNamespaces(int offset)
        {
            var (ns, _) = DeclarationsAt(offset);
            var visible = new List<string>();
            for (string n = ns; n.Length > 0; n = n.Contains('.') ? n[..n.LastIndexOf('.')] : "")
                visible.Add(n);
            visible.AddRange(unit.Imports.Where(i => i.Alias is null && i.Picked.Length == 0).Select(i => i.Name.ToString()));
            return visible;
        }

        /// <summary>
        /// A name the file's imports give (<c>import D as X</c>: X is D; <c>import A from D as E</c>: E is D.A), as the full
        /// name it stands for; null when it is neither.
        /// </summary>
        private string? ImportedName(string name)
        {
            foreach (var import in unit.Imports)
            {
                if (import.Alias == name)
                    return import.Name.ToString();
                foreach (var picked in import.Picked)
                {
                    if (picked.Visible == name)
                        return $"{import.Name}.{picked.Name}";
                }
            }
            return null;
        }

        /// <summary>The names the file's imports give, for completion: namespaces' aliases, and the names taken (with what they are).</summary>
        private IEnumerable<CompletionItem> ImportedItems()
        {
            foreach (var import in unit.Imports)
            {
                if (import.Alias is { } alias)
                    yield return new CompletionItem(alias, CompletionKind.Namespace, $"namespace {import.Name}");
                foreach (var picked in import.Picked)
                {
                    string full = $"{import.Name}.{picked.Name}";
                    if (Catalog.IsNamespace(full))
                        yield return new CompletionItem(picked.Visible, CompletionKind.Namespace, $"namespace {full}");
                    else if (Catalog.Find(full) is { } type)
                        yield return new CompletionItem(picked.Visible, LanguageService.Kind(type), AntrilView.Instance.Header(type), type.Doc);
                    else if (Catalog.Find(import.Name.ToString(), "$Module", 0)?.Declared.FirstOrDefault(m => m.Name == picked.Name) is { } member)
                        yield return new CompletionItem(picked.Visible, LanguageService.Kind(member), AntrilView.Instance.Signature(member), member.Doc);
                }
            }
        }

        private List<RecordedLocal> LocalsAt(int offset)
        {
            var visible = new Dictionary<string, RecordedLocal>(StringComparer.Ordinal);
            foreach (var local in locals)
            {
                if (local.Scope.Start <= offset && offset <= local.Scope.End && (local.Parameter || local.Declared.Start < offset))
                {
                    // The innermost declaration of a name wins.
                    if (!visible.TryGetValue(local.Name, out var other) || local.Scope.Length <= other.Scope.Length)
                        visible[local.Name] = local;
                }
            }
            return [.. visible.Values];
        }

        private static bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '_';

        /// <summary>The document's tokens (read once): what is code, what is text, and the comments between them.</summary>
        private List<Token> Words => words ??= Lexer.Tokenize(source, []);
        private List<Token>? words;

        /// <summary>
        /// Whether a position is in a comment or inside a string or character literal (the text of an interpolated string;
        /// its holes are code), by the document's tokens: a <c>"/*"</c> in a string opens no comment.
        /// </summary>
        private bool InCommentOrText(int offset)
        {
            var tokens = Words;
            // The last token that starts before the position.
            int low = 0, high = tokens.Count - 1, at = -1;
            while (low <= high)
            {
                int middle = (low + high) / 2;
                if (tokens[middle].Span.Start < offset)
                {
                    at = middle;
                    low = middle + 1;
                }
                else
                    high = middle - 1;
            }
            string text = source.Text;
            if (at >= 0 && tokens[at] is var token && token.Kind is TokenKind.String or TokenKind.Char or TokenKind.HoleFormat)
            {
                // Inside it, or at the end of one left open (`"abc` as it is typed).
                var span = token.Span;
                char close = token.Kind == TokenKind.Char ? '\'' : '"';
                bool closed = token.Kind == TokenKind.String && at + 1 < tokens.Count && tokens[at + 1] is { Kind: TokenKind.HoleStart } or { Kind: TokenKind.InterpolationEnd, Span.Length: > 0 }
                    || span.Length >= 2 && text[span.End - 1] == close && text[span.Start] is '"' or '\'' or '@' or '$';
                if (offset < span.End || offset == span.End && !closed && token.Kind != TokenKind.HoleFormat)
                    return true;
            }
            // Between tokens only spaces and comments: one open at the position.
            int i = at >= 0 ? Math.Min(tokens[at].Span.End, offset) : 0;
            while (i < offset - 1)
            {
                if (text[i] == '/' && text[i + 1] == '/')
                {
                    int end = text.IndexOf('\n', i);
                    if (end < 0 || end >= offset)
                        return true;
                    i = end + 1;
                }
                else if (text[i] == '/' && text[i + 1] == '*')
                {
                    int end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    if (end < 0 || end + 2 > offset)
                        return true;
                    i = end + 2;
                }
                else
                    i++;
            }
            return false;
        }

        // ── Completion ─────────────────────────────────────

        public CompletionRequest? CompletionAt(int offset)
        {
            string text = source.Text;
            offset = Math.Clamp(offset, 0, text.Length);
            if (InCommentOrText(offset))
                return new CompletionRequest(new CompletionContext.Nothing(), "", offset, 0);
            int start = offset;
            while (start > 0 && IsWord(text[start - 1]))
                start--;
            string prefix = text[start..offset];
            var from = TypeAt(offset);
            // `import A.B.`: namespaces.
            int lineStart = start;
            while (lineStart > 0 && text[lineStart - 1] != '\n')
                lineStart--;
            string line = text[lineStart..start].TrimStart();
            if (line.StartsWith("import ", StringComparison.Ordinal) || line.StartsWith("into namespace ", StringComparison.Ordinal))
            {
                string written = line[(line.IndexOf(' ', line.StartsWith("into") ? 5 : 0) + 1)..].Trim();
                // `import A, B from D.`: the namespace after `from`.
                if (line.StartsWith("import ", StringComparison.Ordinal) && line.LastIndexOf(" from ", StringComparison.Ordinal) is var at and >= 0)
                    written = line[(at + 6)..].Trim();
                string parent = written.EndsWith('.') ? written[..^1] : "";
                return new CompletionRequest(new CompletionContext.Namespace(parent), prefix, start, offset - start) { From = from };
            }
            int dot = start - 1;
            if (dot >= 0 && text[dot] == '.' && !(dot > 0 && text[dot - 1] == '.'))
            {
                var context = Receiver(dot, offset, out var extra);
                return context is null ? null : new CompletionRequest(context, prefix, start, offset - start) { From = from, Extra = extra };
            }
            var body = BodyAt(offset);
            bool typesOnly = body is null || PreviousWord(start) is "new" or "is" or "as";
            var scopeLocals = body is null ? [] : LocalsAt(offset).Select(l => new ScopeSymbol(l.Name,
                l.Parameter ? CompletionKind.Parameter : CompletionKind.Local, Global(l.Type), Spot(l.Declared))).ToList();
            var typeParameters = TypeParametersAt(offset, body);
            return new CompletionRequest(new CompletionContext.Scope([.. scopeLocals, .. typeParameters], VisibleNamespaces(offset), typesOnly, body?.Method.IsStatic ?? false),
                prefix, start, offset - start) { From = from, Extra = [.. ImportedItems()] };
        }

        private IEnumerable<ScopeSymbol> TypeParametersAt(int offset, RecordedBody? body)
        {
            var (_, type) = DeclarationsAt(offset);
            if (type is not null)
                foreach (var g in type.Generics)
                    yield return new ScopeSymbol(g.Name, CompletionKind.TypeParameter, new H.GenericParamType(H.GenericOwner.Type, 0), Spot(g.Span));
            if (body?.Method.Function is { } function)
                foreach (var g in function.Generics)
                    yield return new ScopeSymbol(g.Name, CompletionKind.TypeParameter, new H.GenericParamType(H.GenericOwner.Method, 0), Spot(g.Span));
        }

        private string PreviousWord(int position)
        {
            string text = source.Text;
            int end = position;
            while (end > 0 && char.IsWhiteSpace(text[end - 1]))
                end--;
            int begin = end;
            while (begin > 0 && IsWord(text[begin - 1]))
                begin--;
            return text[begin..end];
        }

        /// <summary>What is before a dot: a value (its members), a type (its static members), a namespace (what is in it).</summary>
        private CompletionContext? Receiver(int dot, int offset, out IReadOnlyList<CompletionItem> extra)
        {
            extra = [];
            // Where the receiver ends: spaces and lines may come before the dot (a chain written one call a line), and `?.`
            // reads the members of what is not null.
            string text = source.Text;
            bool conditional = false;
            while (dot > 0 && char.IsWhiteSpace(text[dot - 1]))
                dot--;
            if (dot > 0 && text[dot - 1] == '?')
            {
                conditional = true;
                dot--;
                while (dot > 0 && char.IsWhiteSpace(text[dot - 1]))
                    dot--;
            }
            H.HirType Held(H.HirType type) => conditional && type is H.NullableType { Inner: var inner } ? inner : type;
            RecordedSpan? best = null;
            foreach (var span in spans)
            {
                if (span.Span.End != dot || span.Kind is not (RecordedKind.Expression or RecordedKind.Type))
                    continue;
                if (best is null || span.Span.Length > best.Span.Length || span.Span.Length == best.Span.Length && span.Kind == RecordedKind.Type)
                    best = span;
            }
            if (best is { Kind: RecordedKind.Type, Type: { } typeName })
                return new CompletionContext.Members(Global(typeName), Static: true);
            if (best is { Type: { } valueType })
                return ValueMembers(Global(Held(valueType)), out extra);
            // `(a + b).`, `(x as T).`: the value in the brackets (a bracket records no span of its own).
            if (Bracketed(dot) is { } bracketed)
                return ValueMembers(Global(Held(bracketed)), out extra);
            // Not bound (the code around does not parse yet): read the name chain before the dot.
            var chain = new List<string>();
            int end = dot;
            // A constructed receiver needs both the declaration's arity and its substituted type arguments.
            bool constructed = false;
            if (end > 0 && text[end - 1] == '>')
            {
                int depth = 0, open = end - 1;
                for (; open >= 0; open--)
                {
                    char c = text[open];
                    if (c == '>')
                        depth++;
                    else if (c == '<' && --depth == 0)
                        break;
                    else if (!IsWord(c) && c is not (' ' or ',' or '.' or '[' or ']' or '?' or '*' or '<'))
                        return null;
                }
                if (open <= 0)
                    return null;
                constructed = true;
                end = open;
            }
            while (true)
            {
                int begin = end;
                while (begin > 0 && IsWord(source.Text[begin - 1]))
                    begin--;
                if (begin == end)
                    return null;
                chain.Insert(0, source.Text[begin..end]);
                if (begin > 0 && source.Text[begin - 1] == '.')
                {
                    end = begin - 1;
                    continue;
                }
                if (constructed)
                    return Parser.ParseTypeFragment(new SourceText(text[begin..dot], source.Path)) is NamedTypeSyntax named
                        && CompletionType(named, offset) is { } receiver
                        ? new CompletionContext.Members(receiver, Static: true) : null;
                break;
            }
            return Chain(chain, offset, out extra);
        }

        /// <summary>The type of the expression in the brackets that close right before <paramref name="dot"/>, or null.</summary>
        private H.HirType? Bracketed(int dot)
        {
            string text = source.Text;
            int close = dot - 1;
            while (close >= 0 && char.IsWhiteSpace(text[close]))
                close--;
            if (close < 0 || text[close] != ')')
                return null;
            int depth = 0, open = close;
            for (; open >= 0; open--)
            {
                if (text[open] == ')')
                    depth++;
                else if (text[open] == '(' && --depth == 0)
                    break;
            }
            if (open < 0)
                return null;
            // A call's brackets (`F(x).`) are the call's: its span ends at the dot and was found already.
            int before = open - 1;
            while (before >= 0 && char.IsWhiteSpace(text[before]))
                before--;
            if (before >= 0 && (IsWord(text[before]) || text[before] is ']' or '>'))
                return null;
            RecordedSpan? widest = null;
            foreach (var span in spans)
            {
                if (span.Kind != RecordedKind.Expression || span.Type is null || span.Span.Start <= open || span.Span.End > close)
                    continue;
                if (widest is null || span.Span.Length > widest.Span.Length)
                    widest = span;
            }
            // The widest expression must be the whole of what is in the brackets.
            if (widest is null || text.AsSpan(open + 1, widest.Span.Start - open - 1).Trim().Length > 0
                || text.AsSpan(widest.Span.End, close - widest.Span.End).Trim().Length > 0)
                return null;
            return widest.Type;
        }

        private CompletionContext ValueMembers(H.HirType type, out IReadOnlyList<CompletionItem> extra)
        {
            var view = AntrilView.Instance;
            extra = type switch
            {
                H.ArrayType => [new CompletionItem("Length", CompletionKind.Property, "i32 Length { get; }", "How many elements the array has.")],
                H.NullableType { Inner: var inner } when Catalog.TypeOf(inner) is not { IsClass: true } => [
                    new CompletionItem("HasValue", CompletionKind.Property, "bool HasValue { get; }", "Whether it holds a value (it is not null)."),
                    new CompletionItem("Value", CompletionKind.Property, $"{view.Type(inner, Catalog, GenericNames.None)} Value {{ get; }}", "The value it holds (an error when it is null)."),
                ],
                _ => [],
            };
            // A nullable has no members of its own until it is checked (a nullable value: HasValue and Value).
            return new CompletionContext.Members(type is H.NullableType ? H.HirType.Void : type, Static: false);
        }

        /// <summary>A dotted name read as text: a local and its members, a type, or a namespace.</summary>
        private CompletionContext? Chain(List<string> chain, int offset, out IReadOnlyList<CompletionItem> extra)
        {
            extra = [];
            // `X.` with `import D as X;`, `E.` with `import A from D as E;`: what they stand for.
            if (ImportedName(chain[0]) is { } imported)
                chain = [.. imported.Split('.'), .. chain.Skip(1)];
            string full = string.Join(".", chain);
            if (Catalog.IsNamespace(full))
                return new CompletionContext.Namespace(full);
            H.HirType? current = null;
            bool isStatic = false;
            int first = 1;
            if (chain[0] == "this" && TypeAt(offset) is { } self)
                current = self.SelfType;
            else if (LocalsAt(offset).FirstOrDefault(l => l.Name == chain[0]) is { } local)
                current = Global(local.Type);
            else if (TypeNamed(chain[0], offset) is { } type)
            {
                // `str` (and `String` written alone) is text in UTF-8: String<u8>.
                current = type.FullName == "System.String" && type.Arity == 1 ? new H.NamedType(H.TypeToken.Def(type.Id), [H.HirType.U8]) : type.SelfType;
                isStatic = true;
            }
            else
            {
                // A namespace prefix then a type: `System.IO.File`.
                for (int n = chain.Count - 1; n > 0 && current is null; n--)
                {
                    string ns = string.Join(".", chain.Take(n));
                    if (Catalog.TypesIn(ns).FirstOrDefault(t => t.Name == chain[n]) is { } qualified)
                    {
                        current = qualified.SelfType;
                        isStatic = true;
                        first = n + 1;
                    }
                }
                if (current is null)
                    return null;
            }
            for (int i = first; i < chain.Count; i++)
            {
                if (Catalog.TypeOf(current) is not { } owner)
                    return null;
                var arguments = current is H.NamedType named ? named.Arguments : [];
                var member = owner.Members(arguments).FirstOrDefault(m => m.Name == chain[i] && m.Member.Kind is CatalogMemberKind.Field or CatalogMemberKind.Property or CatalogMemberKind.Constant);
                if (member is null)
                    return null;
                current = member.ValueType;
                isStatic = false;
            }
            return isStatic ? new CompletionContext.Members(current, true) : ValueMembers(current, out extra);
        }

        private H.HirType? CompletionType(TypeSyntax syntax, int offset)
        {
            switch (syntax)
            {
                case PrimitiveTypeSyntax p when Binder.PrimitiveNamed(p.Keyword.ToString().ToLowerInvariant()) is { } primitive:
                    return H.HirType.Of(primitive);
                case ArrayTypeSyntax a when CompletionType(a.Element, offset) is { } element:
                    return new H.ArrayType(element, a.Rank);
                case NullableTypeSyntax n when CompletionType(n.Inner, offset) is { } inner:
                    return new H.NullableType(inner);
                case PointerTypeSyntax p when CompletionType(p.Target, offset) is { } target:
                    return new H.PointerType(target);
                case NamedTypeSyntax n:
                {
                    var parts = n.Name.Parts;
                    if (parts is ["str"] && n.Arguments.Length == 0 && TypeNamed("str", offset) is { } str)
                        return str.Arity == 1 ? new H.NamedType(H.TypeToken.Def(str.Id), [H.HirType.U8]) : str.SelfType;
                    if (parts.Length == 1 && n.Arguments.Length == 0 && BodyAt(offset)?.Method.Scope.TypeParameter(parts[0]) is { } parameter)
                        return parameter;
                    int arity = n.Arguments.Length;
                    string written = n.Name.ToString();
                    string full = ImportedName(parts[0]) is { } imported
                        ? string.Join(".", new[] { imported }.Concat(parts.Skip(1))) : written;
                    CatalogType? type = parts.Length == 1 && full == written
                        ? TypeNamed(written, offset, arity)
                        : VisibleNamespaces(offset).Prepend("").Select(ns => Catalog.Find((ns.Length == 0 ? full : $"{ns}.{full}") + $"`{arity}"))
                            .FirstOrDefault(t => t is not null);
                    if (type is null || type.Arity != arity)
                        return null;
                    var arguments = new H.HirType[arity];
                    for (int i = 0; i < arity; i++)
                    {
                        if (CompletionType(n.Arguments[i], offset) is not { } argument)
                            return null;
                        arguments[i] = argument;
                    }
                    return new H.NamedType(H.TypeToken.Def(type.Id), arguments);
                }
                default:
                    return null;
            }
        }

        private CatalogType? TypeNamed(string name, int offset, int? arity = null)
        {
            switch (name)
            {
                case "str":
                    return Catalog.Find("System", "String", 1) ?? Catalog.Find("System", "String", 0);
                case "any":
                    return Catalog.Find("System", "Any", 0);
            }
            // `i32.` and the other primitive keywords: the provider that holds their static members and extensions.
            if (Binder.PrimitiveNamed(name) is { } primitive && Catalog.TypeOf(H.HirType.Of(primitive)) is { } provider)
                return provider;
            foreach (var ns in VisibleNamespaces(offset))
                if (Catalog.TypesIn(ns).FirstOrDefault(t => t.Name == name && (arity is null || t.Arity == arity)) is { } type)
                    return type;
            if (ImportedName(name) is { } imported && Catalog.Find(arity is { } count ? $"{imported}`{count}" : imported) is { } named)
                return named;
            if (Catalog.TypesIn("").FirstOrDefault(t => t.Name == name && (arity is null || t.Arity == arity)) is { } global)
                return global;
            return null;
        }

        // ── Symbols ────────────────────────────────────────

        /// <summary>The word at <paramref name="offset"/> as the lexer reads it (a keyword or a name); null in a string, a number or a comment.</summary>
        public string? WordAt(int offset)
        {
            // An attribute the compiler reads (`[Inline]`): said as it is written, for what it does.
            if (AttributeAt(offset) is { } attribute && AttributeType(attribute, offset) is null)
                return $"[{attribute.Name.Parts[^1]}]";
            foreach (var token in Syntax.Lexer.Tokenize(new SourceText(Text, "word.ant"), new DiagnosticBag()))
            {
                if (token.Span.Start > offset)
                    break;
                if (offset <= token.Span.End && token.Text.Length > 0 && (char.IsLetter(token.Text[0]) || token.Text[0] == '_')
                    && token.Kind is not (Syntax.TokenKind.String or Syntax.TokenKind.Char))
                    return token.Text;
            }
            return null;
        }

        /// <summary>The token at <paramref name="offset"/> (the one before it when the offset is right after one), or null.</summary>
        private Syntax.Token? TokenAt(int offset)
        {
            Syntax.Token? found = null;
            foreach (var token in Syntax.Lexer.Tokenize(new SourceText(Text, "word.ant"), new DiagnosticBag()))
            {
                if (token.Span.Start > offset || token.Kind == Syntax.TokenKind.EndOfFile)
                    break;
                if (offset <= token.Span.End && token.Span.Length > 0)
                    found = token;
            }
            return found;
        }

        /// <summary>
        /// A literal, <c>this</c>, <c>base</c> or a lambda (at its <c>=&gt;</c>) and the type binding gave it; null for a
        /// name, and where binding gave no type.
        /// </summary>
        public ValueInfo? ValueAt(int offset)
        {
            if (offset >= SourceEnd || TokenAt(offset) is not { } token)
                return null;
            string? kind = token.Kind switch
            {
                Syntax.TokenKind.Integer or Syntax.TokenKind.Float or Syntax.TokenKind.String or Syntax.TokenKind.Char
                    or Syntax.TokenKind.True or Syntax.TokenKind.False => "literal",
                Syntax.TokenKind.Identifier when token.Text is "this" or "base" => token.Text,
                Syntax.TokenKind.Arrow => "lambda",
                _ => null,
            };
            if (kind is null)
                return null;
            RecordedSpan? found = null;
            foreach (var span in spans)
            {
                if (span.Kind != RecordedKind.Expression || span.Type is null)
                    continue;
                bool fits = kind == "lambda"
                    ? span.Span.Start < token.Span.Start && token.Span.End <= span.Span.End && span.Type is H.FuncType
                    : span.Span.Start == token.Span.Start && span.Span.End == token.Span.End;
                if (fits && (found is null || span.Span.Length < found.Span.Length))
                    found = span;
            }
            return found is { Type: { } type } && !BodyBinder.HasError(type) ? new ValueInfo(kind, Global(type)) : null;
        }

        /// <summary>
        /// The type binding gave a local declared at <paramref name="offset"/> (a lambda's parameter written without one),
        /// as Antril writes it; null where it is not used, or binding could not work it out.
        /// </summary>
        public string? LocalTypeDeclaredAt(int offset)
        {
            foreach (var span in spans)
            {
                if (span.Kind == RecordedKind.Local && span.Declared.Start == offset && span.Declared.Length > 0 && span.Type is { } type && !BodyBinder.HasError(type))
                    return AntrilView.Instance.Type(Global(type), Catalog, GenericNames.None);
            }
            return null;
        }

        /// <summary>The range the hover is about: the token at <paramref name="offset"/> (0-based lines and columns).</summary>
        public (int Line, int Column, int EndLine, int EndColumn)? HoverRange(int offset)
        {
            if (offset >= SourceEnd || TokenAt(offset) is not { } token)
                return null;
            var (line, column) = source.LineColumn(token.Span.Start);
            var (endLine, endColumn) = source.LineColumn(token.Span.End);
            return (line - 1, column - 1, endLine - 1, endColumn - 1);
        }

        /// <summary>
        /// The type parameter of that name of the declarations around <paramref name="offset"/> (the innermost), or the
        /// one whose name is at the offset when <paramref name="name"/> is null.
        /// </summary>
        private GenericParamSyntax? GenericParameter(int offset, string? name)
        {
            GenericParamSyntax? found = null;
            void Look(GenericParamSyntax[] generics)
            {
                foreach (var g in generics)
                {
                    if (name is null ? g.Span.Start <= offset && offset <= g.Span.Start + g.Name.Length : g.Name == name)
                        found = g;
                }
            }
            var members = unit.Members;
            while (members.FirstOrDefault(m => m.Span.Start <= offset && offset <= m.Span.End) is { } member)
            {
                switch (member)
                {
                    case NamespaceDecl n:
                        members = n.Members;
                        continue;
                    case TypeDecl t:
                        Look(t.Generics);
                        members = t.Members;
                        continue;
                    case FunctionDecl f:
                        Look(f.Generics);
                        break;
                }
                break;
            }
            return found;
        }

        /// <summary>" : snumber, copy": the constraints as written, after the name.</summary>
        private string? Constraints(GenericParamSyntax? parameter) => parameter is { Constraints.Length: > 0 } p
            ? " : " + string.Join(", ", p.Constraints.Select(c => source.Text.Substring(c.Span.Start, c.Span.Length)))
            : null;

        /// <summary>The attribute whose name is at <paramref name="offset"/> (<c>[FriendOf(T)]</c>: <c>FriendOf</c>), or null.</summary>
        private AttributeSyntax? AttributeAt(int offset)
        {
            if (offset >= SourceEnd)
                return null;
            AttributeSyntax? In(IEnumerable<MemberDecl> members)
            {
                foreach (var member in members)
                {
                    foreach (var attribute in member.Attributes)
                    {
                        if (attribute.Name.Span.Start <= offset && offset <= attribute.Name.Span.End)
                            return attribute;
                    }
                    var inner = member switch { NamespaceDecl n => In(n.Members), TypeDecl t => In(t.Members), _ => null };
                    if (inner is not null)
                        return inner;
                }
                return null;
            }
            return In(unit.Members);
        }

        /// <summary>The type an attribute names (<c>FriendOf</c>: <c>FriendOfAttribute</c>), or null for one the compiler reads.</summary>
        private CatalogType? AttributeType(AttributeSyntax attribute, int offset)
        {
            string name = attribute.Name.Parts[^1];
            return TypeNamed(name.EndsWith("Attribute", StringComparison.Ordinal) ? name : name + "Attribute", offset) ?? TypeNamed(name, offset);
        }

        public SymbolInfo? SymbolAt(int offset)
        {
            RecordedSpan? best = null;
            foreach (var span in spans)
            {
                if (span.Kind == RecordedKind.Expression || span.Span.Start > offset || offset > span.Span.End)
                    continue;
                if (best is null || span.Span.Length < best.Span.Length)
                    best = span;
            }
            if (best is not null)
                return Symbol(best);
            // A keyword that names a type (`i32`, `str`, `any`): the type it stands for (System.Int32…).
            if (KeywordTypeAt(offset) is { } keyword)
                return new SymbolInfo(SymbolKind.Type, keyword.Name) { CatalogType = keyword };
            // An attribute that is a type of the program or a library (`[FriendOf(T)]`): that type.
            if (AttributeAt(offset) is { } attribute && AttributeType(attribute, offset) is { } attributeType)
                return new SymbolInfo(SymbolKind.Type, attributeType.Name) { CatalogType = attributeType };
            // A type parameter where it is declared (`<T : snumber>`).
            if (offset < SourceEnd && GenericParameter(offset, null) is { } declared)
                return new SymbolInfo(SymbolKind.TypeParameter, declared.Name) { Constraints = Constraints(declared) };
            // A declaration's name: the type or member declared there.
            return Declaration(offset);
        }

        private CatalogType? KeywordTypeAt(int offset)
        {
            string text = source.Text;
            int start = Math.Min(offset, text.Length), end = start;
            while (start > 0 && char.IsAsciiLetterOrDigit(text[start - 1]))
                start--;
            while (end < text.Length && char.IsAsciiLetterOrDigit(text[end]))
                end++;
            if (end - start is < 2 or > 7 || start > 0 && (text[start - 1] is '_' or '$' or '.'))
                return null;
            string word = text[start..end];
            return word is "str" or "any" || Binder.PrimitiveNamed(word) is not null ? TypeNamed(word, offset) : null;
        }

        private SymbolInfo? Symbol(RecordedSpan span)
        {
            switch (span.Kind)
            {
                case RecordedKind.Local or RecordedKind.Parameter:
                    return new SymbolInfo(span.Kind == RecordedKind.Local ? SymbolKind.Local : SymbolKind.Parameter, span.Name ?? "?")
                    {
                        Type = span.Type is { } t ? Global(t) : null,
                        Declared = Spot(span.Declared),
                    };
                // A type parameter (`T`): no type of the program (its span has no type token).
                case RecordedKind.Type when span.Type is H.GenericParamType:
                {
                    string name = source.Text.Substring(span.Span.Start, span.Span.Length);
                    return new SymbolInfo(SymbolKind.TypeParameter, name) { Type = Global(span.Type), Constraints = Constraints(GenericParameter(span.Span.Start, name)) };
                }
                case RecordedKind.Type when Catalog.Resolve(span.Token, program) is { } type:
                    return new SymbolInfo(SymbolKind.Type, type.Name) { CatalogType = type };
                // An operator a type declares: that method (not a call of a library's method, as `+` of strings is).
                case RecordedKind.Operator when Catalog.Resolve(span.Member, span.MemberKind, program) is { } op && op.Name.StartsWith("$op_", StringComparison.Ordinal):
                    return new SymbolInfo(SymbolKind.Member, op.Name) { Member = op, CatalogType = op.Type };
                case RecordedKind.Member when Catalog.Resolve(span.Member, span.MemberKind, program) is { } member:
                {
                    MemberView? view = null;
                    if (span.Receiver is { } receiver && Global(receiver) is var global && Catalog.TypeOf(global) is { } owner)
                        view = owner.Members(global is H.NamedType n ? n.Arguments : []).FirstOrDefault(v => v.Member == member);
                    return new SymbolInfo(SymbolKind.Member, member.Name) { Member = member, View = view, CatalogType = member.Type };
                }
            }
            return null;
        }

        private SymbolInfo? Declaration(int offset)
        {
            string ns = "";
            var members = unit.Members;
            CatalogType? owner = null;
            if (offset >= SourceEnd && JoinedViewAt(members, ns, offset) is { } view)
            {
                ns = view.Namespace;
                var type = view.Type;
                owner = Catalog.Find(program.Name, ns, type.Name, type.Generics.Length);
                members = type.Members;
            }
            while (true)
            {
                var member = members.FirstOrDefault(m => m.Span.Start <= offset && offset <= m.Span.End);
                switch (member)
                {
                    case NamespaceDecl n:
                        ns = ns.Length == 0 ? n.Name.ToString() : $"{ns}.{n.Name}";
                        members = n.Members;
                        continue;
                    case TypeDecl t:
                        owner = Catalog.Find(program.Name, ns, t.Name, t.Generics.Length);
                        if (t.NameSpan.Start <= offset && offset <= t.NameSpan.End)
                            return owner is null ? null : new SymbolInfo(SymbolKind.Type, owner.Name) { CatalogType = owner };
                        members = t.Members;
                        continue;
                    case FunctionDecl f when f.NameSpan.Start <= offset && offset <= f.NameSpan.End:
                        return MemberNamed(owner ?? Catalog.Find(program.Name, ns, "$Module", 0), f.Name, f.NameSpan);
                    case FieldDecl f when f.NameSpan.Start <= offset && offset <= f.NameSpan.End:
                        return MemberNamed(owner ?? Catalog.Find(program.Name, ns, "$Module", 0), f.Name, f.NameSpan);
                    case PropertyDecl p when p.NameSpan.Start <= offset && offset <= p.NameSpan.End:
                        return MemberNamed(owner, p.Name, p.NameSpan);
                }
                return null;
            }
        }

        private SymbolInfo? MemberNamed(CatalogType? owner, string name, TextSpan span)
        {
            var (line, column) = source.LineColumn(span.Start);
            var member = owner?.Declared.FirstOrDefault(m => m.Name == name && m.Location is { } at && at.Line == line && at.Column == column)
                ?? owner?.Declared.FirstOrDefault(m => m.Name == name);
            return member is null ? null : new SymbolInfo(SymbolKind.Member, name) { Member = member, CatalogType = owner };
        }

        // ── Calls ──────────────────────────────────────────

        public CallSite? CallAt(int offset)
        {
            string text = source.Text;
            offset = Math.Clamp(offset, 0, text.Length);
            // The '(' of the call the position is in, and which argument (commas at that depth before it), by the tokens:
            // the brackets and commas of strings and comments do not count.
            int depth = 0, commas = 0, open = -1;
            var tokens = Words;
            int last = tokens.Count - 1;
            while (last >= 0 && tokens[last].Span.Start >= offset)
                last--;
            for (int t = last; t >= 0; t--)
            {
                var kind = tokens[t].Kind;
                if (kind is TokenKind.CloseParen or TokenKind.CloseBracket or TokenKind.CloseBrace or TokenKind.HoleEnd)
                    depth++;
                else if (kind is TokenKind.OpenParen or TokenKind.OpenBracket or TokenKind.OpenBrace or TokenKind.HoleStart)
                {
                    if (depth == 0)
                    {
                        if (kind == TokenKind.OpenParen)
                            open = tokens[t].Span.Start;
                        break;
                    }
                    depth--;
                }
                else if (kind == TokenKind.Comma && depth == 0)
                    commas++;
                else if (kind == TokenKind.Semicolon && depth == 0)
                    break;
            }
            if (open <= 0)
                return null;
            RecordedCall? best = null;
            foreach (var call in calls)
            {
                if (call.Span.Start < open && open < call.Span.End && (best is null || call.Span.Length < best.Span.Length))
                    best = call;
            }
            var candidates = new List<MemberView>();
            if (best is not null)
            {
                foreach (var (method, declaring) in best.Candidates)
                {
                    if (Catalog.Resolve(method.Owner.Token, program) is not { } owner || owner.Member(H.MemberKind.Method, method.Index) is not { } member)
                        continue;
                    candidates.Add(new MemberView(member, [.. declaring.Select(Global)], false));
                }
            }
            else if (CompletionAt(open) is { Context: var context } && WordBefore(open) is { Length: > 0 } name)
            {
                // Not bound yet: the methods of that name where the call's target is.
                IEnumerable<MemberView> found = context switch
                {
                    CompletionContext.Members m when Catalog.TypeOf(m.Type) is { } t => t.Members(m.Type is H.NamedType n ? n.Arguments : []),
                    CompletionContext.Scope when TypeAt(open) is { } t => t.Members(),
                    _ => [],
                };
                candidates.AddRange(found.Where(v => v.Name == name && v.Member.Kind is CatalogMemberKind.Method or CatalogMemberKind.Constructor));
                if (candidates.Count == 0 && PreviousWord(open - name.Length) == "new" && TypeNamed(name, open) is { } created)
                    candidates.AddRange(created.Members().Where(v => v.Member.Kind == CatalogMemberKind.Constructor));
            }
            return candidates.Count == 0 ? null : new CallSite(candidates, commas, commas + 1);
        }

        private string WordBefore(int position)
        {
            int end = position;
            int begin = end;
            while (begin > 0 && IsWord(source.Text[begin - 1]))
                begin--;
            return source.Text[begin..end];
        }

        // ── Outline and problems ───────────────────────────

        public IReadOnlyList<DocumentSymbol> Outline => outline ??= [.. unit.Members.SelectMany(Named)];
        private DocumentSymbol[]? outline;

        /// <summary>
        /// A member's outline, when it has a name: one still being written (`class ` with no name yet) is not in the
        /// outline, and what it holds is in its place.
        /// </summary>
        private IEnumerable<DocumentSymbol> Named(MemberDecl member) =>
            member.Span.Start >= SourceEnd ? []
                : Outlined(member).SelectMany(s => string.IsNullOrWhiteSpace(s.Name) ? s.Children : [s]);

        /// <summary>A declaration's head as written: its first line, up to its body (`static ext(i32)`, `op +(Money a, Money b) : Money`).</summary>
        private string Head(TextSpan span)
        {
            string first = source[span].Split('\n')[0];
            int brace = first.IndexOf('{'), arrow = first.IndexOf("=>", StringComparison.Ordinal);
            int body = brace < 0 ? arrow : arrow < 0 ? brace : Math.Min(brace, arrow);
            return (body > 0 ? first[..body] : first).Trim();
        }

        private IEnumerable<DocumentSymbol> Outlined(MemberDecl member)
        {
            var (line, column) = source.LineColumn(member.Span.Start);
            switch (member)
            {
                case NamespaceDecl n:
                    yield return new DocumentSymbol(n.Name.ToString(), CompletionKind.Namespace, "namespace", line, column, [.. n.Members.SelectMany(Named)]);
                    break;
                case TypeDecl t:
                {
                    var kind = t.Kind switch
                    {
                        Syntax.TypeKind.Interface => CompletionKind.Interface,
                        Syntax.TypeKind.Enum or Syntax.TypeKind.BitflagEnum => CompletionKind.Enum,
                        Syntax.TypeKind.Value => CompletionKind.Struct,
                        _ => CompletionKind.Class,
                    };
                    (line, column) = source.LineColumn(t.NameSpan.Start);
                    // An extension's name is made up (`$ext.<file>.<offset>`): the outline shows its head, `ext(i32 n)`.
                    string name = t.Kind == Syntax.TypeKind.Extension ? Head(t.Span) : t.Name;
                    yield return new DocumentSymbol(name, kind, t.Kind.ToString().ToLowerInvariant(), line, column, [.. t.Members.SelectMany(Named)]);
                    break;
                }
                case FunctionDecl f:
                    (line, column) = source.LineColumn(f.NameSpan.Start);
                    // An operator is declared under a method name (`$op_Add`): the outline shows `op +`.
                    string function = !f.Name.StartsWith('$') ? f.Name : Parser.OperatorSymbol(f.Name) is { } symbol ? "op " + symbol : Head(f.Span);
                    yield return new DocumentSymbol(function, CompletionKind.Method, source[f.Span].Split('\n')[0].Trim(), line, column, []);
                    break;
                case ConstructorDecl c:
                    yield return new DocumentSymbol("new", CompletionKind.Constructor, source[c.HeadSpan.Length > 0 ? c.HeadSpan : c.Span].Split('\n')[0].Trim(), line, column, []);
                    break;
                case FieldDecl f:
                    (line, column) = source.LineColumn(f.NameSpan.Start);
                    yield return new DocumentSymbol(f.Name, CompletionKind.Field, source[f.Type.Span] + " " + f.Name, line, column, []);
                    break;
                case PropertyDecl p:
                    (line, column) = source.LineColumn(p.NameSpan.Start);
                    yield return new DocumentSymbol(p.Name, CompletionKind.Property, source[p.Type.Span] + " " + p.Name, line, column, []);
                    break;
                case EnumMemberDecl e:
                    yield return new DocumentSymbol(e.Name, CompletionKind.EnumValue, e.Name, line, column, []);
                    break;
            }
        }

        // ── Semantic tokens ────────────────────────────────

        public IReadOnlyList<SemanticToken> Tokens => tokens ??= MakeTokens();
        private SemanticToken[]? tokens;

        private SemanticToken[] MakeTokens()
        {
            var list = new List<SemanticToken>();
            string text = source.Text;
            void Add(int offset, int length, SemanticKind kind, SemanticModifiers modifiers = SemanticModifiers.None)
            {
                if (length > 0 && offset >= 0 && offset + length <= SourceEnd)
                    list.Add(new SemanticToken(offset, length, kind, modifiers));
            }
            // `A.B.C`: the namespaces, then the last name as what it is.
            void Qualified(TextSpan span, SemanticKind last, SemanticModifiers modifiers)
            {
                int start = span.Start;
                for (int i = span.Start; i <= span.End && i <= text.Length; i++)
                {
                    bool word = i < span.End && i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_');
                    if (word)
                        continue;
                    bool isLast = i >= span.End || i < text.Length && text[i] == '<';
                    if (i > start)
                        Add(start, i - start, isLast ? last : SemanticKind.Namespace, isLast ? modifiers : SemanticModifiers.None);
                    if (isLast || i < text.Length && char.IsWhiteSpace(text[i]))
                        break;
                    start = i + 1;
                }
            }
            SemanticModifiers Library(CatalogType type) => type.Assembly != program ? SemanticModifiers.DefaultLibrary : SemanticModifiers.None;
            foreach (var span in spans)
            {
                switch (span.Kind)
                {
                    case RecordedKind.Local:
                        Add(span.Span.Start, span.Span.Length, SemanticKind.Variable, span.Const ? SemanticModifiers.Readonly : SemanticModifiers.None);
                        break;
                    case RecordedKind.Parameter:
                        Add(span.Span.Start, span.Span.Length, SemanticKind.Parameter);
                        break;
                    case RecordedKind.Type when span.Type is H.GenericParamType:
                        Add(span.Span.Start, span.Span.Length, SemanticKind.TypeParameter);
                        break;
                    // `any` and `str` are keywords (System.Any, System.String<u8>), as `i32` is: the grammar colors them.
                    case RecordedKind.Type when text.AsSpan(span.Span.Start, span.Span.Length) is "any" or "str":
                        break;
                    case RecordedKind.Type when Catalog.Resolve(span.Token, program) is { } type:
                        Qualified(span.Span, Semantic.Of(type), Library(type));
                        break;
                    case RecordedKind.Member when Catalog.Resolve(span.Member, span.MemberKind, program) is { } member:
                        if (member.Kind == CatalogMemberKind.Constructor)
                            Qualified(span.Span, Semantic.Of(member.Type), Library(member.Type));
                        else if (span.Span.Length >= member.Name.Length)
                            Add(span.Span.End - member.Name.Length, member.Name.Length, Semantic.Of(member), Semantic.Modifiers(member, program));
                        break;
                }
            }
            foreach (var local in locals)
            {
                if (!local.Parameter && local.Declared.Length == local.Name.Length && text.AsSpan(local.Declared.Start, local.Declared.Length).SequenceEqual(local.Name))
                    Add(local.Declared.Start, local.Declared.Length, SemanticKind.Variable, SemanticModifiers.Declaration | (local.Const ? SemanticModifiers.Readonly : SemanticModifiers.None));
            }
            // Words that are keywords only where they stand (`const i32 x`, `import A from B`, `nameof(x)`): marked here, so
            // they read as keywords whatever the grammar makes of them.
            var words = Words;
            bool inImport = false;
            for (int t = 0; t < words.Count; t++)
            {
                var word = words[t];
                if (word.Kind == TokenKind.Import)
                    inImport = true;
                else if (word.Kind == TokenKind.Semicolon)
                    inImport = false;
                if (word.Kind != TokenKind.Identifier || t + 1 >= words.Count)
                    continue;
                var next = words[t + 1].Kind;
                bool keyword = word.Text switch
                {
                    "const" => next is TokenKind.Identifier or TokenKind.OpenParen || Lexer.IsPrimitive(next),
                    "from" => inImport && next == TokenKind.Identifier,
                    "nameof" => next == TokenKind.OpenParen,
                    _ => false,
                };
                if (keyword)
                    Add(word.Span.Start, word.Span.Length, SemanticKind.Keyword);
            }
            foreach (var import in unit.Imports)
            {
                Qualified(import.Name.Span, SemanticKind.Namespace, SemanticModifiers.None);
                if (import.Alias is { } alias)
                    Add(import.AliasSpan.Start, alias.Length, SemanticKind.Namespace);
                foreach (var picked in import.Picked)
                {
                    string full = $"{import.Name}.{picked.Name}";
                    var kind = Catalog.IsNamespace(full) ? SemanticKind.Namespace : Catalog.Find(full) is { } type ? Semantic.Of(type)
                        : Catalog.Find(import.Name.ToString(), "$Module", 0)?.Declared.FirstOrDefault(m => m.Name == picked.Name) is { } member ? Semantic.Of(member) : SemanticKind.Type;
                    Add(picked.Span.Start, picked.Name.Length, kind);
                    if (picked.Alias is { } pickedAlias)
                        Add(picked.AliasSpan.Start, pickedAlias.Length, kind);
                }
            }
            void Parameters(ParameterSyntax[] parameters)
            {
                foreach (var p in parameters)
                    Add(p.Span.End - p.Name.Length, p.Name.Length, SemanticKind.Parameter, SemanticModifiers.Declaration);
            }
            // The parameters, and the type-group words of their constraints (`T : copy, unmanaged`).
            void Generics(GenericParamSyntax[] generics)
            {
                foreach (var g in generics)
                {
                    Add(g.Span.Start, g.Name.Length, SemanticKind.TypeParameter, SemanticModifiers.Declaration);
                    foreach (var constraint in g.Constraints)
                        if (constraint.Word is { } word)
                            Add(constraint.Span.Start, word.Length, SemanticKind.Keyword);
                }
            }
            CatalogType? DeclaredType(TypeDecl t, string ns) => Catalog.Find(program.Name, ns, t.Name, t.Generics.Length);
            // `[Tag]`: the attribute applied (TagAttribute, or a type named Tag), colored as what it is.
            void Applied(AttributeSyntax[] attributes)
            {
                foreach (var attribute in attributes)
                {
                    string last = attribute.Name.Parts[^1];
                    if ((TypeNamed(last + "Attribute", attribute.Span.Start) ?? TypeNamed(last, attribute.Span.Start)) is { } applied)
                        Qualified(attribute.Name.Span, Semantic.Of(applied), Library(applied));
                }
            }
            // `staticType`: the members of a `static class` (and of a `static ext`) are static without the word; an `ext` block's
            // methods are called on their receiver. Where they are used they read the same (Semantic.Modifiers).
            void Declarations(MemberDecl[] members, bool inModule, string ns, bool staticType = false)
            {
                bool Static(Syntax.Modifiers modifiers) => staticType || (modifiers & Syntax.Modifiers.Static) != 0;
                foreach (var member in members)
                {
                    Applied(member.Attributes);
                    switch (member)
                    {
                        case NamespaceDecl n:
                            Qualified(n.Name.Span, SemanticKind.Namespace, SemanticModifiers.Declaration);
                            Declarations(n.Members, true, ns.Length == 0 ? n.Name.ToString() : $"{ns}.{n.Name}");
                            break;
                        case TypeDecl t:
                        {
                            // What the catalog says the type is (a class derived from an exception or an attribute through a
                            // base of its own too), else what its declaration says.
                            var kind = DeclaredType(t, ns) is { } declared ? Semantic.Of(declared) : t.Kind switch
                            {
                                Syntax.TypeKind.Interface => SemanticKind.Interface,
                                Syntax.TypeKind.Enum => SemanticKind.Enum,
                                Syntax.TypeKind.BitflagEnum => SemanticKind.Bitflags,
                                Syntax.TypeKind.Value or Syntax.TypeKind.RecordValue => SemanticKind.Struct,
                                _ when t.Implied == "Exception" => SemanticKind.Exception,
                                _ when t.Implied == "Attribute" => SemanticKind.Attribute,
                                _ => SemanticKind.Class,
                            };
                            // An extension has no name of its own: its `ext` is a keyword.
                            if (t.Kind != Syntax.TypeKind.Extension)
                                Add(t.NameSpan.Start, t.NameSpan.Length, kind, SemanticModifiers.Declaration);
                            Generics(t.Generics);
                            Declarations(t.Members, false, ns, (t.Modifiers & Syntax.Modifiers.Static) != 0);
                            break;
                        }
                        case FunctionDecl f:
                            if (!f.Name.StartsWith('$'))
                                Add(f.NameSpan.Start, f.NameSpan.Length, inModule ? SemanticKind.Function : SemanticKind.Method,
                                    SemanticModifiers.Declaration | (Static(f.Modifiers) && !inModule ? SemanticModifiers.Static : 0));
                            Generics(f.Generics);
                            Parameters(f.Parameters);
                            break;
                        case ConstructorDecl c:
                            Parameters(c.Parameters);
                            break;
                        case FieldDecl f when (f.Modifiers & Syntax.Modifiers.Const) != 0:
                            Add(f.NameSpan.Start, f.NameSpan.Length, SemanticKind.Variable, SemanticModifiers.Declaration | SemanticModifiers.Readonly | SemanticModifiers.Static);
                            break;
                        case FieldDecl f:
                            Add(f.NameSpan.Start, f.NameSpan.Length, inModule ? SemanticKind.Variable : SemanticKind.Field,
                                SemanticModifiers.Declaration | (Static(f.Modifiers) && !inModule ? SemanticModifiers.Static : 0)
                                | ((f.Modifiers & Syntax.Modifiers.Readonly) != 0 ? SemanticModifiers.Readonly : 0));
                            break;
                        case PropertyDecl p:
                            Add(p.NameSpan.Start, p.NameSpan.Length, SemanticKind.Property, SemanticModifiers.Declaration
                                | (Static(p.Modifiers) ? SemanticModifiers.Static : 0)
                                | (!p.Accessors.Any(a => !a.IsGetter) ? SemanticModifiers.Readonly : 0));
                            break;
                        case EnumMemberDecl e:
                            Add(e.Span.Start, e.Name.Length, SemanticKind.EnumMember, SemanticModifiers.Declaration | SemanticModifiers.Readonly);
                            if (e.Value is NameExpr { Name: "declbits" or "allbits" } bits)
                                Add(bits.Span.Start, bits.Span.Length, SemanticKind.Keyword);
                            break;
                    }
                }
            }
            Declarations(unit.Members, true, "");
            // In order; of overlapping ones the first is kept (a name is one token), and none crosses a line.
            list.Sort((a, b) => a.Offset != b.Offset ? a.Offset.CompareTo(b.Offset) : a.Length.CompareTo(b.Length));
            var result = new List<SemanticToken>(list.Count);
            int end = 0;
            foreach (var token in list)
            {
                if (token.Offset < end || text.AsSpan(token.Offset, token.Length).ContainsAny('\r', '\n'))
                    continue;
                result.Add(token);
                end = token.Offset + token.Length;
            }
            return [.. result];
        }


        public IReadOnlyList<Problem> Problems => problems ??= [.. diagnostics.Select(Here).OfType<Diagnostic>().Select(d =>
        {
            var (line, column) = source.LineColumn(d.Span.Start);
            var (endLine, endColumn) = source.LineColumn(d.Span.End);
            return new Problem(d.IsError ? ProblemSeverity.Error : ProblemSeverity.Warning, d.Code, d.Message, line, column, endLine, endColumn)
            {
                Related = [.. d.Related.Select(r =>
                {
                    var (l, c) = r.Source.LineColumn(r.Span.Start);
                    var (el, ec) = r.Source.LineColumn(r.Span.End);
                    return new ProblemPlace(l, c, el, ec, r.Message) { Path = r.Source == source ? null : r.Source.Path };
                })],
                Fixes = [.. d.Fixes.Select(f =>
                {
                    var (l, c) = source.LineColumn(f.Span.Start);
                    var (el, ec) = source.LineColumn(f.Span.End);
                    return new ProblemFix(f.Title, l, c, el, ec, f.Text);
                })],
            };
        })];
        private Problem[]? problems;

        /// <summary>
        /// The diagnostic as this document shows it, or null when it is another file's. A name declared here and again in
        /// another file is said there (this document is bound first): it is said here too, pointing at the other one.
        /// </summary>
        private Diagnostic? Here(Diagnostic diagnostic)
        {
            if (diagnostic.Source == source)
                return diagnostic;
            if (diagnostic.Code is not ("AN1002" or "AN1004" or "AN1020" or "AN1030" or "AN1031") || diagnostic.Related.FirstOrDefault(r => r.Source == source) is not { } first)
                return null;
            return diagnostic with { Source = source, Span = first.Span, Fixes = [],
                Related = diagnostic.Source.FromLibrary ? [] : [new RelatedPlace(diagnostic.Source, diagnostic.Span, "the other declaration is here")] };
        }
    }
}
