using Antril.Binding;
using Antril.Syntax;
using Larva.Hir;
using Larva.Hir.Encoding;
using Larva.Hir.Services;

namespace Antril.Tests;

/// <summary>
/// System.Hir.Services, Larva's catalog and editor services written in Antril, held against Larva.Hir.Services: a
/// program built with each back end lists, shows, searches and writes as JSON the types of System.Core, System.Data,
/// System.Hir and an assembly of awkward texts, and answers what an editor asks at a few positions (completion, hover,
/// definition, signatures, colors); what it writes is what Larva.Hir.Services writes.
/// </summary>
public sealed class HirServicesTests : CheckedTest
{
    private const string Program = """
        import System;
        import System.IO;
        import System.Text;
        import System.Collections;
        import System.Hir;
        import System.Hir.Services;

        // What an editor asks at a few positions, answered by a document whose answers are written here.
        final class Scripted : DocumentAnalysis
        {
        	public:
        		List<CompletionRequest?> Completions = new List<CompletionRequest?>();
        		List<SymbolInfo?> Symbols = new List<SymbolInfo?>();
        		List<CallSite?> Calls = new List<CallSite?>();
        		List<ValueInfo?> Values = new List<ValueInfo?>();
        		new(HirCatalog catalog) : base(catalog) { }
        		override CompletionAt(i32 offset) : CompletionRequest? => offset < Completions.Count ? Completions[offset] : null;
        		override SymbolAt(i32 offset) : SymbolInfo? => offset < Symbols.Count ? Symbols[offset] : null;
        		override CallAt(i32 offset) : CallSite? => offset < Calls.Count ? Calls[offset] : null;
        		override ValueAt(i32 offset) : ValueInfo? => offset < Values.Count ? Values[offset] : null;
        		override Outline() : List<DocumentSymbol> => new List<DocumentSymbol>();
        		override Problems() : List<Problem> => new List<Problem>();
        		override Tokens() : List<SemanticToken> => new List<SemanticToken>();
        }

        Text(str? s) : str => s is str t ? t.Replace("\n", "\\n") : "-";

        Spot(SourceSpot? s) : str => s is SourceSpot t ? t.ToString() : "-";

        Request(CompletionContext context, str prefix, CatalogType? from) : CompletionRequest?
        {
        	CompletionRequest r = new CompletionRequest(context, prefix, 3, prefix.Length);
        	r.From = from;
        	return r;
        }

        B(bool b) : str => b ? "1" : "0";

        Symbol(SymbolKind kind, str name) : SymbolInfo => new SymbolInfo(kind, name);

        // commands <script> <out> <files...> (each line of the script a catalog command, `command|word|word`, `!` first: non-public
        // too) | editor <out> <files...> (what an editor asks at a few positions)
        Main(str[] args)
        {
        	if (args[0] == "commands")
        		Commands(args);
        	else
        		Editor(args);
        }

        Commands(str[] args)
        {
        	List<HirAssembly> assemblies = new List<HirAssembly>();
        	loop (i32 i = 3..args.Length)
        		assemblies.Add(LvaFormat.Load(args[i]));
        	HirCatalog catalog = HirCatalog.Create(assemblies);
        	StringBuilder all = new StringBuilder();
        	HirView view = new HirView();
        	loop (str line in File.ReadAllText(args[1]).Split('\n'))
        	{
        		str text = line.Trim();
        		if (text.Length == 0)
        			continue;
        		DecompileOptions options = new DecompileOptions();
        		if (text.StartsWith("!"))
        			text = text.Substring(1);
        		else
        			options.NonPublic = false;
        		List<str> parts = text.Split('|');
        		List<str> words = parts.GetRange(1, parts.Count - 1);
        		StringBuilder output = new StringBuilder();
        		StringBuilder error = new StringBuilder();
        		i32 code = CatalogCommands.Run(parts[0], catalog, view, words, options, output, error);
        		all.Append("== " + line.Trim() + " -> " + code + "\n").Append(output.ToString()).Append("-- error\n").Append(error.ToString());
        	}
        	File.WriteAllText(args[2], all.ToString());
        }

        Editor(str[] args)
        {
        	List<HirAssembly> assemblies = new List<HirAssembly>();
        	loop (i32 i = 2..args.Length)
        		assemblies.Add(LvaFormat.Load(args[i]));
        	HirCatalog catalog = HirCatalog.Create(assemblies);
        	CatalogType list = catalog.Find("System.Collections.List`1") ?? catalog.AllTypes[0];
        	CatalogType text = catalog.Find("System.String") ?? catalog.AllTypes[0];
        	HirType listOfInt = new NamedType(TypeToken.Def(list.Id), [HirType.I32]);
        	Scripted document = new Scripted(catalog);
        	document.Completions.Add(Request(new MembersContext(listOfInt, false), "", null));
        	document.Completions.Add(Request(new MembersContext(text.SelfType, true), "Jo", null));
        	document.Completions.Add(Request(new NamespaceContext("System.Collections"), "", null));
        	List<ScopeSymbol> locals = new List<ScopeSymbol>();
        	locals.Add(new ScopeSymbol("count", CompletionKind.Local, HirType.I32));
        	locals.Add(new ScopeSymbol("name", CompletionKind.Parameter, text.SelfType));
        	List<str> imports = new List<str>();
        	imports.Add("System");
        	imports.Add("System.Collections");
        	imports.Add("System");
        	document.Completions.Add(Request(new ScopeContext(locals, imports), "Co", list));
        	ScopeContext typesOnly = new ScopeContext(new List<ScopeSymbol>(), new List<str>());
        	typesOnly.TypesOnly = true;
        	document.Completions.Add(Request(typesOnly, "Str", null));
        	ScopeContext statics = new ScopeContext(locals, imports);
        	statics.StaticOnly = true;
        	document.Completions.Add(Request(statics, "", text));
        	document.Completions.Add(Request(new NothingContext(), "", null));
        	document.Completions.Add(Request(new MembersContext(new NullableType(text.SelfType), false), "", null));
        	document.Completions.Add(null);

        	SymbolInfo local = Symbol(SymbolKind.Local, "count");
        	local.Type = HirType.I32;
        	local.Declared = new SourceSpot("a.ant", 3, 9);
        	document.Symbols.Add(local);
        	SymbolInfo parameter = Symbol(SymbolKind.Parameter, "name");
        	parameter.Type = text.SelfType;
        	document.Symbols.Add(parameter);
        	SymbolInfo generic = Symbol(SymbolKind.TypeParameter, "T");
        	generic.Constraints = " : snumber";
        	document.Symbols.Add(generic);
        	SymbolInfo type = Symbol(SymbolKind.Type, "List");
        	type.CatalogType = list;
        	document.Symbols.Add(type);
        	List<MemberView> views = list.Members([HirType.I32], true);
        	SymbolInfo member = Symbol(SymbolKind.Member, views[0].Name);
        	member.Member = views[0].Member;
        	member.View = views[0];
        	document.Symbols.Add(member);
        	loop (CatalogType t in catalog.AllTypes)
        	{
        		if (t.IsExtension && t.Declared.Count > 0)
        		{
        			SymbolInfo extension = Symbol(SymbolKind.Member, t.Declared[0].Name);
        			extension.Member = t.Declared[0];
        			document.Symbols.Add(extension);
        			break;
        		}
        	}
        	loop (CatalogType t in catalog.AllTypes)
        	{
        		if (t.IsModule && t.Namespace.Length > 0 && t.Declared.Count > 0)
        		{
        			SymbolInfo function = Symbol(SymbolKind.Member, t.Declared[0].Name);
        			function.Member = t.Declared[0];
        			document.Symbols.Add(function);
        			break;
        		}
        	}
        	document.Symbols.Add(Symbol(SymbolKind.Namespace, "System.Text"));
        	document.Symbols.Add(null);
        	document.Symbols.Add(null);
        	loop (i32 i = 0..document.Symbols.Count - 1)
        		document.Values.Add(null);
        	document.Values.Add(new ValueInfo("literal", HirType.I32));

        	List<MemberView> substrings = new List<MemberView>();
        	loop (MemberView v in text.Members(null, true))
        		if (v.Name == "Substring" || v.Name == "IndexOf")
        			substrings.Add(v);
        	document.Calls.Add(new CallSite(substrings, 1, 1));
        	document.Calls.Add(new CallSite(new List<MemberView>(), 0, 0));
        	document.Calls.Add(new CallSite(substrings, 0, 3));

        	LanguageService service = new LanguageService(new HirView());
        	StringBuilder all = new StringBuilder();
        	loop (i32 at = 0..document.Completions.Count)
        	{
        		CompletionList found = service.Complete(document, at);
        		all.Append("complete " + at + ": " + found.ReplaceStart + " " + found.ReplaceLength + " " + found.Items.Count + "\n");
        		loop (CompletionItem item in found.Items)
        			all.Append("  " + item.Label + "|" + item.Kind.ToString() + "|" + Text(item.Detail) + "|" + Text(item.Doc) + "|" + item.InsertText + "|" + item.Overloads + "|" + item.Sort + "|" + Text(item.Import) + "\n");
        	}
        	loop (i32 at = 0..document.Symbols.Count + 1)
        	{
        		HoverInfo? hover = service.Hover(document, at);
        		if (hover is HoverInfo h)
        			all.Append("hover " + at + ": " + Text(h.Signature) + "|" + Text(h.Doc) + "|" + Spot(h.Definition) + "\n");
        		else
        			all.Append("hover " + at + ": none\n");
        		all.Append("definition " + at + ": " + Spot(service.Definition(document, at)) + "\n");
        	}
        	loop (i32 at = 0..document.Calls.Count + 1)
        	{
        		SignatureHelp? help = service.Signatures(document, at);
        		if (help is SignatureHelp s)
        		{
        			all.Append("signatures " + at + ": " + s.ActiveSignature + " " + s.ActiveParameter + "\n");
        			loop (SignatureItem item in s.Signatures)
        			{
        				all.Append("  " + item.Label + "|" + Text(item.Doc));
        				loop (LabelRange r in item.Parameters)
        					all.Append("|" + r.Start + "," + r.Length);
        				all.Append("\n");
        			}
        		}
        		else
        			all.Append("signatures " + at + ": none\n");
        	}
        	CatalogAssembly program = catalog.Assemblies[catalog.Assemblies.Count - 1];
        	loop (CatalogType t in catalog.AllTypes)
        	{
        		if (t.IsHidden)
        			continue;
        		all.Append("semantic " + t.FullName + ": " + Semantic.Of(t).ToString() + "\n");
        		loop (CatalogMember m in t.Declared)
        			all.Append("  " + m.Name + ": " + Semantic.Of(m).ToString() + " " + (i32)Semantic.Modifiers(m, program) + " " + B(LanguageService.Visible(m, list)) + " " + B(LanguageService.Visible(m, null)) + "\n");
        	}
        	File.WriteAllText(args[1], all.ToString());
        }
        """;

    /// <summary>The catalog commands asked, one a line (<c>command|word|word</c>; <c>!</c> first: non-public too).</summary>
    private const string Script = """
        types
        types|System.Collections
        !types|System.Text
        show|System.Collections.List
        !show|System.String
        show|List`1|Dictionary<K,V>
        show|System
        show|Nope.Lisst
        show
        search|sb
        search|List
        search|tostring
        search|Parse
        types.json
        !types.json|System.Collections
        types.json|System.Text
        !types.json
        types.json|Odd
        !show|Odd.Thing
        search|thing
        """;

    private static readonly string[] Backends = OperatingSystem.IsWindows() ? ["llvm", "x64"] : ["llvm"];

    /// <summary>A standard library compiled against System.Core, as its <c>.lva</c>.</summary>
    private byte[]? Library(string name)
    {
        var compiled = AntrilCompiler.Compile(Repositories.LibrarySources(name), [CoreLibrary.Read()], name);
        Check($"{name} compiles", compiled.Success, string.Join("\n    ", compiled.Diagnostics.Take(8)));
        return compiled.Success ? LvaFormat.Write(compiled.Assembly!) : null;
    }

    /// <summary>An assembly whose texts a JSON writer must escape: quotes, backslashes, control characters, letters past ASCII, an emoji.</summary>
    private static byte[] Odd()
    {
        var assembly = new HirAssembly { Name = "Odd" };
        string awkward = "a \"quote\", a back\\slash, a\ttab, a\u0001control, \u007f, é ü ñ, 😀, <a&b> 'x' \u2028 end";
        var type = new TypeDef { Namespace = "Odd", Name = "Thing", Kind = Larva.Hir.TypeKind.Class, Access = Access.Public, Doc = awkward };
        type.Fields.Add(new FieldDef("Ünïcode", HirType.I32) { Access = Access.Public, Doc = "line one\nline two\r\n\b\f" });
        type.Fields.Add(new FieldDef("hidden", HirType.Bool) { Access = Access.Private, Doc = "😀😀" });
        assembly.Types.Add(type);
        return LvaFormat.Write(assembly);
    }

    [Fact]
    public void System_Hir_Services_lists_searches_and_completes_as_Larva_Hir_Services_does()
    {
        Check("System.Core compiles", CoreLibrary.Compiled.Success, string.Join("; ", CoreLibrary.Compiled.Diagnostics.Take(4)));
        if (!CoreLibrary.Compiled.Success || Library("System.Hir") is not { } hir || Library("System.Data") is not { } data)
            return;
        string folder = TestEnvironment.TempFolder("system-hir-services");
        Directory.CreateDirectory(folder);
        string In(string file) => Path.Combine(folder, file);
        File.WriteAllBytes(In("System.Core.lva"), CoreLibrary.Lva);
        File.WriteAllBytes(In("System.Data.lva"), data);
        File.WriteAllBytes(In("System.Hir.dll"), LvaContainer.ToDll(hir));
        File.WriteAllBytes(In("Odd.lva"), Odd());
        File.WriteAllText(In("script.txt"), Script);
        string[] files = [In("System.Core.lva"), In("System.Data.lva"), In("System.Hir.dll"), In("Odd.lva")];
        string expectedCommands = Commands(Script, files), expectedEditor = Editor(files);
        string source = In("Services.ant");
        File.WriteAllText(source, Program);

        foreach (string backend in Backends)
        {
            string exe = In($"Services-{backend}" + (OperatingSystem.IsWindows() ? ".exe" : ""));
            var (code, text) = LarvaCommand.Run((IReadOnlyDictionary<string, string>?)null, folder, "build", "--backend", backend, "-o", exe, source);
            Check($"{backend}: a program that imports System.Hir.Services builds", code == 0 && File.Exists(exe), text.Trim());
            if (code != 0)
                continue;
            string ran = LarvaCommand.Execute(exe, null, ["commands", In("script.txt"), In($"{backend}-commands.txt"), .. files]);
            string commands = File.Exists(In($"{backend}-commands.txt")) ? File.ReadAllText(In($"{backend}-commands.txt")) : ran;
            Check($"{backend}: types, show, search and types.json write what Larva.Hir.Services writes", commands == expectedCommands, FirstDifference(expectedCommands, commands));
            ran = LarvaCommand.Execute(exe, null, ["editor", In($"{backend}-editor.txt"), .. files]);
            string editor = File.Exists(In($"{backend}-editor.txt")) ? File.ReadAllText(In($"{backend}-editor.txt")) : ran;
            Check($"{backend}: completion, hover, definition, signatures and colors are Larva.Hir.Services's", editor == expectedEditor, FirstDifference(expectedEditor, editor));
        }
    }

    /// <summary>What the program's <c>commands</c> writes, by Larva.Hir.Services.</summary>
    private static string Commands(string script, string[] files)
    {
        var catalog = HirCatalog.Create(files.Select(f => LvaFormat.Load(f)));
        var all = new System.Text.StringBuilder();
        var view = new HirView();
        foreach (var line in script.Split('\n'))
        {
            string text = line.Trim();
            if (text.Length == 0)
                continue;
            var options = new DecompileOptions { NonPublic = text.StartsWith('!') };
            if (text.StartsWith('!'))
                text = text[1..];
            var parts = text.Split('|');
            var output = new StringWriter { NewLine = "\n" };
            var error = new StringWriter { NewLine = "\n" };
            int code = CatalogCommands.Run(parts[0], catalog, view, parts[1..], options, output, error);
            all.Append("== " + line.Trim() + " -> " + code + "\n").Append(output).Append("-- error\n").Append(error);
        }
        return all.ToString();
    }

    /// <summary>What the program's <c>editor</c> writes, by Larva.Hir.Services.</summary>
    private static string Editor(string[] files)
    {
        var catalog = HirCatalog.Create(files.Select(f => LvaFormat.Load(f)));
        var list = catalog.Find("System.Collections.List`1") ?? catalog.AllTypes[0];
        var text = catalog.Find("System.String") ?? catalog.AllTypes[0];
        HirType listOfInt = new NamedType(TypeToken.Def(list.Id), [HirType.I32]);
        var document = new Scripted(catalog);
        CompletionRequest Request(CompletionContext context, string prefix, CatalogType? from) => new(context, prefix, 3, prefix.Length) { From = from };
        document.Completions.Add(Request(new CompletionContext.Members(listOfInt, false), "", null));
        document.Completions.Add(Request(new CompletionContext.Members(text.SelfType, true), "Jo", null));
        document.Completions.Add(Request(new CompletionContext.Namespace("System.Collections"), "", null));
        var locals = new List<ScopeSymbol> { new("count", CompletionKind.Local, HirType.I32), new("name", CompletionKind.Parameter, text.SelfType) };
        var imports = new List<string> { "System", "System.Collections", "System" };
        document.Completions.Add(Request(new CompletionContext.Scope(locals, imports), "Co", list));
        document.Completions.Add(Request(new CompletionContext.Scope([], [], TypesOnly: true), "Str", null));
        document.Completions.Add(Request(new CompletionContext.Scope(locals, imports, StaticOnly: true), "", text));
        document.Completions.Add(Request(new CompletionContext.Nothing(), "", null));
        document.Completions.Add(Request(new CompletionContext.Members(new NullableType(text.SelfType), false), "", null));
        document.Completions.Add(null);
        document.Symbols.Add(new SymbolInfo(SymbolKind.Local, "count") { Type = HirType.I32, Declared = new SourceSpot("a.ant", 3, 9) });
        document.Symbols.Add(new SymbolInfo(SymbolKind.Parameter, "name") { Type = text.SelfType });
        document.Symbols.Add(new SymbolInfo(SymbolKind.TypeParameter, "T") { Constraints = " : snumber" });
        document.Symbols.Add(new SymbolInfo(SymbolKind.Type, "List") { CatalogType = list });
        var views = list.Members([HirType.I32]);
        document.Symbols.Add(new SymbolInfo(SymbolKind.Member, views[0].Name) { Member = views[0].Member, View = views[0] });
        var ext = catalog.AllTypes.FirstOrDefault(t => t.IsExtension && t.Declared.Count > 0);
        if (ext is not null)
            document.Symbols.Add(new SymbolInfo(SymbolKind.Member, ext.Declared[0].Name) { Member = ext.Declared[0] });
        var module = catalog.AllTypes.FirstOrDefault(t => t.IsModule && t.Namespace.Length > 0 && t.Declared.Count > 0);
        if (module is not null)
            document.Symbols.Add(new SymbolInfo(SymbolKind.Member, module.Declared[0].Name) { Member = module.Declared[0] });
        document.Symbols.Add(new SymbolInfo(SymbolKind.Namespace, "System.Text"));
        document.Symbols.Add(null);
        document.Symbols.Add(null);
        for (int i = 0; i < document.Symbols.Count - 1; i++)
            document.Values.Add(null);
        document.Values.Add(new ValueInfo("literal", HirType.I32));
        var substrings = text.Members().Where(v => v.Name is "Substring" or "IndexOf").ToList();
        document.Calls.Add(new CallSite(substrings, 1, 1));
        document.Calls.Add(new CallSite([], 0, 0));
        document.Calls.Add(new CallSite(substrings, 0, 3));
        static string T(string? s) => s is null ? "-" : s.Replace("\n", "\\n");
        static string S(SourceSpot? s) => s is null ? "-" : s.ToString();
        static string B(bool b) => b ? "1" : "0";
        var service = new LanguageService(new HirView());
        var all = new System.Text.StringBuilder();
        for (int at = 0; at < document.Completions.Count; at++)
        {
            var found = service.Complete(document, at);
            all.Append($"complete {at}: {found.ReplaceStart} {found.ReplaceLength} {found.Items.Count}\n");
            foreach (var item in found.Items)
                all.Append($"  {item.Label}|{item.Kind}|{T(item.Detail)}|{T(item.Doc)}|{item.InsertText}|{item.Overloads}|{item.Sort}|{T(item.Import)}\n");
        }
        for (int at = 0; at < document.Symbols.Count + 1; at++)
        {
            var h = service.Hover(document, at);
            all.Append(h is null ? $"hover {at}: none\n" : $"hover {at}: {T(h.Signature)}|{T(h.Doc)}|{S(h.Definition)}\n");
            all.Append($"definition {at}: {S(service.Definition(document, at))}\n");
        }
        for (int at = 0; at < document.Calls.Count + 1; at++)
        {
            var s = service.Signatures(document, at);
            if (s is null)
            {
                all.Append($"signatures {at}: none\n");
                continue;
            }
            all.Append($"signatures {at}: {s.ActiveSignature} {s.ActiveParameter}\n");
            foreach (var item in s.Signatures)
            {
                all.Append($"  {item.Label}|{T(item.Doc)}");
                foreach (var (start, length) in item.Parameters)
                    all.Append($"|{start},{length}");
                all.Append('\n');
            }
        }
        var program = catalog.Assemblies[^1];
        foreach (var t in catalog.AllTypes)
        {
            if (t.IsHidden)
                continue;
            all.Append($"semantic {t.FullName}: {Semantic.Of(t)}\n");
            foreach (var m in t.Declared)
                all.Append($"  {m.Name}: {Semantic.Of(m)} {(int)Semantic.Modifiers(m, program)} {B(LanguageService.Visible(m, list))} {B(LanguageService.Visible(m, null))}\n");
        }
        return all.ToString();
    }

    /// <summary>Where two texts part (the line, both ways), for a failed check.</summary>
    private static string FirstDifference(string expected, string printed)
    {
        string[] a = expected.Split('\n'), b = printed.Split('\n');
        for (int i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            string x = i < a.Length ? a[i] : "(end)", y = i < b.Length ? b[i] : "(end)";
            if (x != y)
                return $"line {i + 1}:\n    Larva.Hir.Services: {x}\n    System.Hir.Services: {y}";
        }
        return "";
    }

    /// <summary>A document whose answers the test writes, position by position.</summary>
    private sealed class Scripted(HirCatalog catalog) : IDocumentAnalysis
    {
        public List<CompletionRequest?> Completions = [];
        public List<SymbolInfo?> Symbols = [];
        public List<CallSite?> Calls = [];
        public List<ValueInfo?> Values = [];
        public HirCatalog Catalog => catalog;
        public CompletionRequest? CompletionAt(int offset) => offset < Completions.Count ? Completions[offset] : null;
        public SymbolInfo? SymbolAt(int offset) => offset < Symbols.Count ? Symbols[offset] : null;
        public CallSite? CallAt(int offset) => offset < Calls.Count ? Calls[offset] : null;
        public ValueInfo? ValueAt(int offset) => offset < Values.Count ? Values[offset] : null;
        public IReadOnlyList<DocumentSymbol> Outline => [];
        public IReadOnlyList<Problem> Problems => [];
        public IReadOnlyList<SemanticToken> Tokens => [];
    }
}
