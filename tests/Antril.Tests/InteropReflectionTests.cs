using System.Diagnostics;
using Antril.Binding;
using Antril.Syntax;
using Larva.Hir.Lowering;
using Larva.Llvm;
using Larva.Runtime.Vm;
using Larva.X64;

namespace Antril.Tests;

/// <summary>
/// Item 9: interop with C (imports, exports, func*, pointers, Marshal) and reflection (Type, members, attributes,
/// typeof(T) and generic boxing): programs whose printed output must be the same on LVM, x64 and LLVM (and right).
/// Each is its own assembly, so reflection does not make the other tests' programs bigger.
/// </summary>
public sealed unsafe class InteropReflectionTests : CheckedTest
{
    [Fact]
    public void Interop_program_prints_alike_on_the_VM_x64_and_LLVM()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the interop program calls Windows' libraries (ucrtbase.dll)");
        RunPrinting(CoreLibrary.Sources, "interop", InteropSource, InteropExpected);
    }

    /// <summary>A library loaded while the program runs (NativeLibrary): its functions called, what it lacks, what cannot be loaded.</summary>
    [Fact]
    public void A_native_library_is_loaded_while_the_program_runs_on_the_VM_x64_and_LLVM()
    {
        string library = OperatingSystem.IsWindows() ? "ucrtbase.dll" : OperatingSystem.IsMacOS() ? "libSystem.B.dylib" : "libm.so.6";
        RunPrinting(CoreLibrary.Sources, "native library", NativeLibrarySource.Replace("$LIBRARY", library), NativeLibraryExpected.Replace("$LIBRARY", library));
    }

    private const string NativeLibrarySource = """"
        import System;
        import System.Runtime.InteropServices;

        Why(str path) : str
        {
        	try
        	{
        		NativeLibrary.Load(path);
        		return "loaded";
        	}
        	catch (NativeLibraryException e)
        	{
        		return e.Message;
        	}
        }

        Twice(i32 x) : i32 => x * 2;

        Main()
        {
        	NativeLibrary math = NativeLibrary.Load("$LIBRARY");
        	Console.WriteLine(math.Name);
        	unsafe
        	{
        		func*<f64> : f64 root = (func*<f64> : f64)math.Get("sqrt");
        		Console.WriteLine(root(2.25));
        		Console.WriteLine(math.TryGet("no_such_function") == null);
        		func*<i32> : i32 twice = &Twice;
        		void* pointer = (void*)twice;
        		u64 number = (u64)twice;
        		Console.WriteLine(((func*<i32> : i32)pointer)(4) + " " + ((func*<i32> : i32)number)(5) + " " + ((u64)pointer == number));
        	}
        	try { math.Get("no_such_function"); } catch (NativeLibraryException e) { Console.WriteLine(e.Message); }
        	math.Dispose();
        	math.Dispose();
        	try { math.TryGet("sqrt"); } catch (InvalidOperationException e) { Console.WriteLine(e.Message); }
        	Console.WriteLine(Why("./no/such/library"));
        	Console.WriteLine(Why("no-such-library").StartsWith("cannot load the native library `no-such-library`: "));
        	Console.WriteLine(NativeLibrary.TryLoad("no-such-library") == null);
        	try { NativeLibrary.Load(""); } catch (ArgumentException e) { Console.WriteLine(e.Message); }
        }
        """";

    private const string NativeLibraryExpected = """
        $LIBRARY
        1.5
        true
        8 10 true
        `no_such_function` not found in `$LIBRARY`
        the native library `$LIBRARY` was disposed
        cannot load the native library `./no/such/library`: there is no such file
        true
        true
        a native library has a name

        """;

    /// <summary>
    /// `T?` of an unconstrained type parameter inside another type, given a class for T: generic code and the code
    /// outside it keep the nulls of such a value differently, and an array or a function cannot be made from the other
    /// as one value can. Refused where it is written, with what to do, never compiled to code that reads one as the other.
    /// </summary>
    [Fact]
    public void A_nullable_of_a_type_parameter_inside_another_type_is_refused_for_a_class()
    {
        (string What, string Source)[] cases =
        [
            ("an array of T? as an argument", "Count<T>(T?[] items) : i32 => items.Length; Main() : i32 { str?[] words = [\"a\", null]; return Count(words); }"),
            ("a function over T? as an argument", "Apply<T>(func<T?> : T? f, T? x) : T? => f(x); Main() : i32 { str? r = Apply<str>(s => s, \"a\"); return 0; }"),
            ("an array of T? as a result", "Make<T>(T? x) : T?[] => [x, x]; Main() : i32 { str?[] made = Make<str>(\"a\"); return made.Length; }"),
            ("a field that is an array of T?", "class Row<T> { public: T?[] Items = new T?[2]; new() { } } Main() : i32 { Row<str> row = new Row<str>(); return row.Items.Length; }"),
        ];
        foreach (var (what, source) in cases)
        {
            var compiled = CoreLibrary.CompileAgainst([new SourceText("import System;\n" + source, "apart.ant")], "Apart");
            Check($"{what}: the program compiles", compiled.Success, string.Join("; ", compiled.Diagnostics.Take(3)));
            if (!compiled.Success)
                continue;
            var lowered = CoreLibrary.LinkAndLower(compiled, "Apart").Lowered!;
            string errors = string.Join("; ", lowered.Errors.Select(e => e.ToString()));
            Check($"{what}: refused, with what to do", !lowered.Success && errors.Contains("holds a nullable of a type parameter inside another type") && errors.Contains("`T : class`")
                && errors.Contains("apart.ant"), errors[..Math.Min(400, errors.Length)]);
        }
        // The same with numbers for T, where both sides keep the value with a flag: nothing to refuse.
        var numbers = CoreLibrary.CompileAgainst([new SourceText("import System;\nCount<T>(T?[] items) : i32 => items.Length; Main() : i32 { i32?[] n = [1, null]; return Count(n); }", "numbers.ant")], "Numbers");
        Check("with a number for T it lowers", numbers.Success && CoreLibrary.LinkAndLower(numbers, "Numbers").Lowered?.Success == true);
    }

    [Fact]
    public void Reflection_program_prints_alike_on_the_VM_x64_and_LLVM() => RunPrinting(CoreLibrary.Sources, "reflection", ReflectionSource, ReflectionExpected);

    [Fact]
    public void Enums_and_attributes_program_prints_alike_on_the_VM_x64_and_LLVM() =>
        RunPrinting(CoreLibrary.Sources, "enums and attributes", EnumsAttributesSource, EnumsAttributesExpected);

    [Fact]
    public void Assemblies_and_documentation_program_prints_alike_on_the_VM_x64_and_LLVM() =>
        // Compiled whole with the library (a copy of its sources, so not against its .lva): the program counts one assembly.
        RunPrinting([.. CoreLibrary.Sources], "assemblies and documentation", AssembliesSource, AssembliesExpected);

    [Fact]
    public void Nulls_and_any_program_prints_alike_on_the_VM_x64_and_LLVM() =>
        RunPrinting(CoreLibrary.Sources, "nulls and any", NullsAndAnySource, NullsAndAnyExpected);

    /// <summary>
    /// `x!` (the value, or a NullException), a `?.` that skips the rest of its chain, and every kind of value as an `any`:
    /// objects as themselves, values in their boxes, arrays, functions and nullable values too, by conversion or through
    /// a type parameter, and back with `is` and casts.
    /// </summary>
    internal const string NullsAndAnySource = """
        import System;
        import System.Collections;
        import System.Reflection;

        into namespace Nulls
        {
        	public class Node
        	{
        		public:
        			i32 Value;
        			Node? Next;
        			i32[] Items;
        			new(i32 value) { Value = value; Items = [value, value * 2]; }
        			Children() : List<Node>
        			{
        				List<Node> all = new List<Node>();
        				all.Add(this);
        				return all;
        			}
        	}

        	public class Ints : List<i32>
        	{
        		public:
        			new() { }
        	}

        	public record value Pair<T>
        	{
        		public:
        			T First;
        			new(T First);
        	}

        	public class Settings
        	{
        		public:
        			static i32? Seed = 4;
        			static i32? Unset = null;
        			static Ping() : i32 => 9;
        	}

        	Count(i32[]? items) : i32 => items?.Length ?? -1;

        	Show<T>(T value) : str
        	{
        		any? held = value;
        		return held?.ToString() ?? "null";
        	}

        	Main()
        	{
        		Node first = new Node(1);
        		first.Next = new Node(2);
        		Node? none = first.Next!.Next;
        		Console.WriteLine(first.Next!.Value);
        		Console.WriteLine(first.Next!.Items[1]);
        		Console.WriteLine(none?.Children().Count ?? -1);
        		Console.WriteLine(first.Next?.Children().Count ?? -1);
        		Console.WriteLine(none?.Items[0] ?? -1);
        		Console.WriteLine(first.Next?.Items[1] ?? -1);
        		Console.WriteLine(none?.Next!.Value ?? -1);
        		try
        		{
        			Console.WriteLine(none!.Value);
        		}
        		catch (NullException e)
        		{
        			Console.WriteLine(e.Message);
        		}

        		// Every value is an `any`.
        		i32[] numbers = [3, 4];
        		func<i32> : i32 twice = (i32 x) => x * 2;
        		i32? some = 7;
        		i32? missing = null;
        		i32[]? noArray = null;
        		any a = numbers;
        		any f = twice;
        		any? s = some;
        		any? m = missing;
        		any? n = noArray;
        		any o = first;
        		any v = 5;
        		Console.WriteLine(a is i32[] ? "array" : "no");
        		Console.WriteLine(a is str[] ? "str[]" : "not str[]");
        		Console.WriteLine(f is i32[] ? "wrong" : "a function is no array");
        		if (a is i32[] back)
        			Console.WriteLine(back[0] + back[1]);
        		Console.WriteLine(((i32[])a).Length);
        		Console.WriteLine(((func<i32> : i32)f)(21));
        		Console.WriteLine(s is i32 seven ? seven : -1);
        		Console.WriteLine(m is null && n is null ? "nulls stay null" : "no");
        		Console.WriteLine(o is Node ? "object" : "no");
        		Console.WriteLine(v is i32 five ? five : -1);
        		Console.WriteLine(Show(numbers) == "null" ? "lost" : "kept");
        		Console.WriteLine(Show(missing));
        		Console.WriteLine(Show(some));
        		List<any> all = new List<any>();
        		all.Add(numbers);
        		all.Add(first);
        		all.Add(3);
        		Console.WriteLine(all.Count);

        		// A generic class's instances are told apart (List<i32> is no List<str>), its derived classes too.
        		any ints = new List<i32>();
        		any derived = new Ints();
        		any pair = new Pair<i32>(1);
        		Console.WriteLine((ints is List<i32> ? "List<i32> " : "- ") + (ints is List<str> ? "List<str>" : "-"));
        		Console.WriteLine((derived is List<i32> ? "List<i32> " : "- ") + (derived is List<str> ? "List<str>" : "-"));
        		Console.WriteLine((pair is Pair<i32> ? "Pair<i32> " : "- ") + (pair is Pair<str> ? "Pair<str>" : "-"));
        		Console.WriteLine(((ints as List<str>) is null ? "as: null " : "as: list ") + ((derived as List<i32>) is null ? "null" : "list"));

        		// `as` to an array, a function or a value: what the `any` holds, or null.
        		i32[]? asArray = a as i32[];
        		str[]? asText = a as str[];
        		i32? asNumber = v as i32;
        		i32? asNone = o as i32;
        		Console.WriteLine(asArray!.Length + " " + (asText is null) + " " + asNumber! + " " + (asNone is null));
        		Console.WriteLine(((f as func<i32> : i32)!)(4));

        		// A nullable joins a string as its value's text, or as nothing; it is written the same way.
        		str? word = null;
        		str? other = "b";
        		Console.WriteLine("[" + some + "|" + missing + "|" + word + "|" + other + "|" + none?.Items.Length + "]");
        		Console.WriteLine(missing);
        		Console.WriteLine(some);
        		Console.WriteLine(first.Next?.Value);
        		Console.WriteLine(other == "b" ? "same text" : "other text");

        		// A static nullable starts with its value; an array literal is a nullable array's too.
        		Console.WriteLine(Settings.Seed! + " " + (Settings.Unset is null) + " " + Count([1, 2, 3]) + " " + Count(null));

        		// A method that takes nothing is called with no arguments: null, or an empty array.
        		MethodInfo? ping = typeof(Settings).GetMethod(nameof(Settings.Ping));
        		Console.WriteLine(ping!.Invoke(null, null));
        		Console.WriteLine(ping!.Invoke(null, []));

        		// A type asked for by its name has its members, as one named with typeof; each exception says its class.
        		MethodInfo? write = Type.Find("System.Console")!.GetMethod(nameof(Console.WriteLine), [typeof(str)]);
        		write!.Invoke(null, ["written through reflection"]);
        		try
        		{
        			write!.Invoke(null, null);
        		}
        		catch (Exception e)
        		{
        			Console.WriteLine(e.ToString());
        		}
        		Console.WriteLine(new NullException("gone").ToString() + " | " + new IndexException().TypeName());
        	}
        }
        """;

    internal const string NullsAndAnyExpected = """
        2
        4
        -1
        1
        -1
        4
        -1
        `none` is null
        array
        not str[]
        a function is no array
        7
        2
        42
        7
        nulls stay null
        object
        5
        kept
        null
        7
        3
        List<i32> -
        List<i32> -
        Pair<i32> -
        as: null list
        2 true 5 true
        8
        [7|||b|]

        7
        2
        same text
        4 true 3 -1
        9
        9
        written through reflection
        System.ArgumentException: WriteLine takes 1 argument(s), not 0
        System.NullException: gone | System.IndexException

        """;

    [Fact]
    public void Variadic_parameters_program_prints_alike_on_the_VM_x64_and_LLVM() =>
        RunPrinting(CoreLibrary.Sources, "variadic parameters", VariadicSource, VariadicExpected);

    /// <summary>
    /// `variadic T[] rest`: the last parameter of a function, a method or a constructor takes its elements one by one,
    /// none at all, or the array itself; overloads without it win, and a generic one infers its type from the elements.
    /// </summary>
    internal const string VariadicSource = """
        import System;
        import System.Collections;

        into namespace Variadics
        {
        	Sum(variadic i32[] values) : i32
        	{
        		i32 total = 0;
        		loop (i32 v in values)
        			total = total + v;
        		return total;
        	}

        	Join(str separator, variadic str[] parts) : str
        	{
        		str text = "";
        		loop (i32 i = 0..parts.Length)
        			text = text + (i > 0 ? separator : "") + parts[i];
        		return text;
        	}

        	Count<T>(variadic T[] items) : i32 => items.Length;
        	First<T>(T fallback, variadic T[] items) : T => items.Length > 0 ? items[0] : fallback;

        	Pick(i32 one) : str => "one";
        	Pick(variadic i32[] many) : str => "many " + many.Length;

        	Show(variadic any?[] values) : str
        	{
        		str text = "";
        		loop (any? v in values)
        			text = text + "<" + v + ">";
        		return text;
        	}

        	public class Bag
        	{
        		i32[] items;

        		public:
        			new(variadic i32[] items) { this.items = items; }
        			i32 Size { get => items.Length; }
        			Add(variadic i32[] more) : i32 => items.Length + more.Length;
        			static Of(str name, variadic i32[] items) : str => name + items.Length;
        	}

        	// An extension's method of a name the type has: called when the type's own do not take the call.
        	ext(Bag b)
        	{
        		public:
        			Add(str label, variadic i32[] more) : str => label + b.Add(more);
        	}

        	Main()
        	{
        		Console.WriteLine(Sum() + " " + Sum(5) + " " + Sum(1, 2, 3));
        		i32[] numbers = [10, 20];
        		Console.WriteLine(Sum(numbers) + " " + Sum([4, 4]));
        		Console.WriteLine(Join(", ") + "|" + Join(", ", "a") + "|" + Join(", ", "a", "b", "c"));
        		Console.WriteLine(Count(1, 2, 3) + " " + Count("x") + " " + Count<i64>() + " " + Count(numbers));
        		Console.WriteLine(First(0) + " " + First("none", "some", "more"));
        		Console.WriteLine(Pick(1) + ", " + Pick() + ", " + Pick(1, 2));
        		Console.WriteLine(Show(1, "two", null, 3.5));
        		Bag bag = new Bag(1, 2, 3);
        		Bag empty = new Bag();
        		Console.WriteLine(bag.Size + " " + empty.Size + " " + bag.Add() + " " + bag.Add(7, 8) + " " + Bag.Of("n") + " " + Bag.Of("n", 1, 2));
        		Console.WriteLine(bag.Add("x", 1, 2) + " " + bag.Add("y") + " " + bag.Add(1));
        		func<i32[]> : i32 sum = Sum;
        		Console.WriteLine(sum([1, 1]) + " " + Sum(Sum(1, 2), Sum()));
        	}
        }
        """;

    internal const string VariadicExpected = """
        0 5 6
        30 8
        |a|a, b, c
        3 1 0 2
        0 some
        one, many 0, many 2
        <1><two><><3.5>
        3 0 3 5 n0 n2
        x5 y3 4
        2 3

        """;

    [Fact]
    public void Wrong_interop_and_reflection_get_their_diagnostics() => InteropAndReflection(CoreLibrary.Sources);

    /// <summary>
    /// The program's assemblies (compiled whole here: one assembly, Item9, with System.Core's types in it; a build that
    /// links libraries has one each, see LinkerAntrilTests), a type found by name, and the `///` documentation of types and
    /// members.
    /// </summary>
    internal const string AssembliesSource = """
        import System;
        import System.Collections;
        import System.Reflection;

        into namespace Docs
        {
        	/// A thing with a name.
        	/// Two lines of it.
        	public class Thing
        	{
        		public:
        			/// How many there are.
        			i32 Count;

        			/// A thing of `count`.
        			new(i32 count) { Count = count; }

        			/// Twice the count.
        			Twice() : i32 => Count * 2;

        			/// The count as text.
        			str Text { get => Count.ToString(); }

        			Plain() : i32 => 0;

        			/// Inside a thing.
        			public class Part { }
        	}

        	internal class Hidden { }

        	Main()
        	{
        		Assembly[] all = Assembly.Loaded;
        		Console.WriteLine(all.Length);
        		Assembly own = all[0];
        		Console.WriteLine(own.Name + " " + own.FullName + " " + own.IsEntry + " " + own.ToString());
        		Console.WriteLine(Assembly.Entry?.Name ?? "none");
        		Console.WriteLine(Assembly.Named("Item9") == own);
        		Console.WriteLine(Assembly.Named("Nope") == null);
        		Type thing = typeof(Thing);
        		Console.WriteLine(own.GetType("Docs.Thing") == thing);
        		Console.WriteLine(own.GetType("Docs.Thing.Part")?.FullName ?? "no part");
        		Console.WriteLine(own.GetType("Docs.Hidden")?.IsPublic ?? true);
        		Console.WriteLine(own.GetType("System.Collections.List") == null);
        		i32 exported = 0;
        		loop (Type t in own.GetExportedTypes())
        		{
        			if (t.Namespace == "Docs")
        				exported++;
        		}
        		Console.WriteLine(exported);
        		Console.WriteLine(Type.Find("Docs.Thing") == thing);
        		Console.WriteLine(Type.Find("Docs.Nothing") == null);
        		Console.WriteLine(thing.Assembly == own);
        		Console.WriteLine(typeof(List<i32>).Assembly?.Name ?? "none");
        		Console.WriteLine(typeof(i32[]).Assembly == null);
        		Console.WriteLine(thing.Documentation ?? "-");
        		Console.WriteLine(typeof(List<i32>).Documentation == null);
        		Console.WriteLine(typeof(Thing.Part).Documentation ?? "-");
        		Console.WriteLine(thing.GetField("Count")?.Documentation ?? "-");
        		Console.WriteLine(thing.GetMethod("Twice")?.Documentation ?? "-");
        		Console.WriteLine(thing.GetMethod("Plain")?.Documentation ?? "-");
        		Console.WriteLine(thing.GetProperty("Text")?.Documentation ?? "-");
        		Console.WriteLine(thing.GetConstructors()[0].Documentation ?? "-");
        		if (Type.Find("Docs.Thing") is Type found && found.GetMethod("Twice") is MethodInfo twice)
        		{
        			any made = Activator.CreateInstance(found, [21]);
        			Console.WriteLine(twice.Invoke(made, []) is i32 result ? result : -1);
        		}
        	}
        }
        """;

    private const string AssembliesExpected = """
        1
        Item9 Item9, 1.0 true Item9, 1.0
        Item9
        true
        true
        true
        Docs.Thing.Part
        false
        true
        1
        true
        true
        true
        Item9
        true
        A thing with a name.
        Two lines of it.
        true
        Inside a thing.
        How many there are.
        Twice the count.
        -
        The count as text.
        A thing of `count`.
        42

        """;

    private void InteropAndReflection(List<SourceText> library)
    {
        (string Source, string Code, string What)[] wrong =
        [
            ("[Import(\"x.dll\")] F() : i32 { return 1; }", "AN1051", "an import with a body"),
            ("[Import] F() : i32;", "AN1052", "an import without its library"),
            ("class C { } [Import(\"x.dll\")] F(C c) : i32;", "AN1053", "an import taking an object"),
            ("[Import(\"x.dll\")] F() : str;", "AN1054", "an import giving a string"),
            ("[Export] G<T>(T x) : i32 => 1;", "AN1055", "a generic export"),
            ("[Export] G(str s) : i32 => 1;", "AN1056", "an export taking a string"),
            ("class C { } F(func*<C> : i32 f) { }", "AN1057", "a func* over an object type"),
            ("[Unknown] F() { }", "AN1058", "an attribute that is not a class"),
            ("class NotAttr { } [NotAttr] F() { }", "AN1058", "an attribute class not derived from Attribute"),
            ("class A : Attribute { public: new(i32 x) { } } [A(\"text\")] F() { }", "AN1060", "attribute arguments no constructor takes"),
            ("class A : Attribute { } [A(Missing = 1)] F() { }", "AN1061", "a named attribute argument that is not a member"),
            ("H(i32 x) : i32 => x; F() { func*<i64> : i32 f = &H; }", "AN2118", "&F with the wrong signature"),
            ("F(func*<i32> : i32 f) : i32 => f(1);", "AN2120", "calling a func* outside unsafe code"),
            ("F(void* p) { func*<i32> : i32 f = (func*<i32> : i32)p; }", "AN2083", "an address as a func* outside unsafe code"),
            ("F(void* p) { unsafe { func*<i32> : i32 f = p; } }", "AN2084", "an address as a func* without saying it"),
            ("F(void* p) { unsafe { func*<i32> : i32 f = (func*<i32> : i32)p; void* q = (void*)f; u64 n = (u64)f; } }", "", "a func* from an address and back"),
            ("F() { unsafe { i32* p = null; i64* q = null; i64 d = p - q; } }", "AN2122", "subtracting pointers to different types"),
            ("F() { i32* p = null; p = p + 1; }", "AN2121", "pointer arithmetic outside unsafe code"),
            ("[Import(\"x.dll\", \"Y\")] F(i32 a, str b, String<u16> c, void* d, func*<i32> : i32 e) : f64;", "", "an import with numbers, strings, pointers and func*"),
            ("F<T>(T x) : any => x; G<T>(any x) : T => (T)x;", "", "a type parameter's value as any and back"),
            ("public value P { public: i32 x; } public enum E : P { A }", "AN1019", "a member of a value-based enum without its value"),
            ("public value P { public: i32 x; } public bitflag enum E : P { A }", "AN1064", "a bitflag enum over a value"),
            ("public class C { } public enum E : C { A }", "AN1006", "an enum over a class"),
        ];
        foreach (var (text, code, what) in wrong)
        {
            var result = AntrilCompiler.Compile([.. library, new SourceText("import System;\nimport System.Collections;\nimport System.Reflection;\n" + text, "wrong.ant")], "Wrong");
            if (code.Length == 0)
            {
                Check($"accepted: {what}", result.Success, string.Join("; ", result.Diagnostics.Take(4)));
                continue;
            }
            Check($"{code}: {what}", !result.Success && result.Diagnostics.Any(d => d.Code == code),
                string.Join("; ", result.Diagnostics.Take(4).Select(d => d.ToString())));
        }
    }

    /// <summary>What a program prints: its Main run on the three back ends, each output compared with the expected one.</summary>
    private void RunPrinting(List<SourceText> library, string name, string source, string expected)
    {
        var watch = Stopwatch.StartNew();
        // System.Core's own sources: the program is compiled against its .lva, and only what it reaches is lowered.
        bool againstCore = ReferenceEquals(library, CoreLibrary.Sources);
        var compiled = againstCore ? CoreLibrary.CompileAgainst([new SourceText(source, name + ".ant")], "Item9")
            : AntrilCompiler.Compile([.. library, new SourceText(source, name + ".ant")], "Item9");
        Check($"the {name} program compiles", compiled.Success, string.Join("; ", compiled.Diagnostics.Take(6)));
        if (!compiled.Success)
            return;
        long frontend = watch.ElapsedMilliseconds;
        watch.Restart();
        var (linked, linkError) = againstCore ? CoreLibrary.LinkAndLower(compiled, "Item9") : (HirLowerer.Lower(compiled.Assembly!), null);
        Check($"the {name} program links", linked is not null, linkError ?? "");
        if (linked is null)
            return;
        var lowered = linked;
        Check($"the {name} program lowers", lowered.Success, string.Join("; ", lowered.Errors.Take(6)));
        if (!lowered.Success)
            return;
        long lowering = watch.ElapsedMilliseconds;
        watch.Restart();
        var vm = Larva.IR.Compiler.Compile(lowered.Module!);
        long checks = watch.ElapsedMilliseconds;
        Check($"its IR passes the checks", vm.Success, string.Join("; ", vm.TypeErrors.Concat<object>(vm.Diagnostics).Take(6)));
        watch.Restart();
        var x64 = X64Backend.Compile(lowered.Module!);
        long x64Ms = watch.ElapsedMilliseconds;
        watch.Restart();
        var llvm = LlvmBackend.Compile(lowered.Module!, new LlvmOptions { OptimizationLevel = 0 });
        long llvmMs = watch.ElapsedMilliseconds;
        Check("x64 and LLVM compile it", x64.Success && llvm.Success, $"{x64.Error} {llvm}");
        if (!vm.Success || !x64.Success || !llvm.Success)
            return;
        string main = lowered.Module!.Functions.First(f => f.Name.EndsWith("$Module.Main") && !f.Name.StartsWith("System.")).Name;
        expected = expected.Replace("\r\n", "\n");
        var onVm = Capture(() =>
        {
            var interpreter = new Interpreter(vm.Il!);
            interpreter.Run(HirLowerer.StaticInitName);
            interpreter.Run(main);
        });
        Check($"{name} on LVM", onVm == expected, Difference(onVm, expected));
        Platform.RequireInProcessNative();
        using (var image = x64.Program!.Load())
        {
            var onX64 = Capture(() =>
            {
                ((delegate* unmanaged<void>)image.Address(HirLowerer.StaticInitName))();
                ((delegate* unmanaged<void>)image.Address(main))();
            });
            Check($"{name} on x64", onX64 == expected, Difference(onX64, expected));
        }
        using var program = llvm.Program!;
        using var jit = program.Jit();
        var onLlvm = Capture(() =>
        {
            ((delegate* unmanaged<void>)jit.Address(HirLowerer.StaticInitName))();
            ((delegate* unmanaged<void>)jit.Address(main))();
        });
        Check($"{name} on LLVM", onLlvm == expected, Difference(onLlvm, expected));
    }

    private static string Capture(Action run)
    {
        var old = Console.Out;
        var writer = new StringWriter();
        Console.SetOut(writer);
        try
        {
            run();
        }
        catch (Exception e)
        {
            writer.Write($"[{e.GetType().Name}: {e.Message}]");
        }
        finally
        {
            Console.SetOut(old);
        }
        return writer.ToString().Replace("\r\n", "\n");
    }

    /// <summary>The first line that differs.</summary>
    private static string Difference(string actual, string expected)
    {
        var a = actual.Split('\n');
        var e = expected.Split('\n');
        for (int i = 0; i < Math.Max(a.Length, e.Length); i++)
        {
            string have = i < a.Length ? a[i] : "(end)", want = i < e.Length ? e[i] : "(end)";
            if (have != want)
                return $"line {i + 1}: \"{have}\", expected \"{want}\"";
        }
        return "";
    }

    internal const string InteropSource = """"
        import System;
        import System.Text;
        import System.Runtime.InteropServices;

        into namespace InteropTest
        {
        	[Import("ucrtbase.dll")] abs(i32 x) : i32;
        	[Import("ucrtbase.dll", "strlen")] CLength(str text) : u64;
        	[Import("ucrtbase.dll")] sqrt(f64 x) : f64;
        	[Import("kernel32.dll")] GetCurrentProcessId() : u32;
        	[Import("kernel32.dll")] lstrlenW(String<u16> text) : i32;
        	[Import("kernel32.dll")] GetModuleHandleW(String<u16> name) : void*;
        	[Import("kernel32.dll")] GetProcAddress(void* module, str name) : func*<i32> : i32;
        	[Import("ucrtbase.dll")] qsort(void* items, u64 count, u64 size, func*<void*, void*> : i32 compare);
        	[Import("ucrtbase.dll", Entry = "memset")] Fill(void* block, i32 value, u64 bytes) : void*;

        	unsafe Compare(void* a, void* b) : i32
        	{
        		i32 x = *(i32*)a;
        		i32 y = *(i32*)b;
        		return x < y ? -1 : x > y ? 1 : 0;
        	}

        	Twice(i32 x) : i32 => x * 2;

        	value Pair
        	{
        		public:
        			i32 A;
        			i64 B;
        	}

        	class Counter<T>
        	{
        		static i32 made;
        		public:
        			new() { made++; }
        			static Made() : i32 => made;
        	}

        	Main()
        	{
        		Console.WriteLine(abs(-42));
        		Console.WriteLine(CLength("héllo"));
        		Console.WriteLine(sqrt(2.25));
        		Console.WriteLine(GetCurrentProcessId() > 0);
        		Console.WriteLine(lstrlenW(new String<u16>(Unicode.ToUtf16("año 2026"))));
        		unsafe
        		{
        			i32* items = (i32*)Marshal.AllocHGlobal(5 * 4);
        			items[0] = 5; items[1] = 3; items[2] = 9; items[3] = 1; items[4] = 7;
        			qsort(items, 5, 4, Compare);
        			str line = "";
        			loop (i32 i = 0..5)
        				line = line + items[i] + " ";
        			Console.WriteLine(line);
        			i32* last = items + 4;
        			Console.WriteLine((last - items) + " " + *last);
        			last--;
        			last -= 1;
        			Console.WriteLine(last[0] + " " + (items < last) + " " + (last == items + 2));
        			Fill(items, 0, 20);
        			Console.WriteLine(items[2]);
        			Marshal.WriteInt32(items, 8, 1234);
        			Marshal.WriteByte(items, 0, 7);
        			Console.WriteLine(Marshal.ReadInt32(items, 8) + " " + Marshal.ReadByte(items));
        			Marshal.FreeHGlobal(items);
        			u8* text = Marshal.StringToCoTaskMemUTF8("hola C");
        			Console.WriteLine(Marshal.PtrToStringUTF8(text) + " " + Marshal.PtrToStringUTF8(text, 4));
        			Marshal.FreeCoTaskMem(text);
        			u16* wide = Marshal.StringToHGlobalUni("ñandú");
        			Console.WriteLine(Marshal.PtrToStringUni(wide));
        			Marshal.FreeHGlobal(wide);
        			func*<i32> : i32 twice = &Twice;
        			Console.WriteLine(twice(21));
        			func*<i32> : i32 cAbs = GetProcAddress(GetModuleHandleW(new String<u16>(Unicode.ToUtf16("ucrtbase.dll"))), "abs");
        			Console.WriteLine(cAbs(-17));
        			i32* none = null;
        			Console.WriteLine(none == null);
        			i32[] numbers = [10, 20, 30];
        			i32* inside = &numbers[1];
        			Console.WriteLine(*inside + inside[1]);
        			Pair* pair = (Pair*)NativeMemory.AllocZeroed(1, (u64)sizeof(Pair));
        			pair->A = 3;
        			pair->B = 40;
        			Console.WriteLine(pair->A + pair->B + " " + sizeof(Pair) + " " + Marshal.SizeOf<Pair>());
        			i64[] wideNumbers = [1, 2, 3];
        			Marshal.Copy<i64>(wideNumbers, 0, pair, 2);
        			Console.WriteLine(pair->A + " " + pair->B);
        			NativeMemory.Free(pair);
        		}
        		new Counter<i32>();
        		new Counter<i32>();
        		new Counter<str>();
        		Console.WriteLine(Counter<i32>.Made() + " " + Counter<str>.Made() + " " + Counter<f64>.Made());
        	}
        }
        """";

    private const string InteropExpected = """"
        42
        6
        1.5
        true
        8
        1 3 5 7 9 
        4 9
        5 true true
        0
        1234 7
        hola C hola
        ñandú
        42
        17
        true
        50
        43 16 16
        1 2
        2 1 0
        """" + "\n";

    /// <summary>
    /// A value-based enum (`enum Shade : Rgb`: `(Rgb)shade`, `(Shade)rgb`, a value no member has), enums printed through
    /// `any` (their names), and attributes on enum members, fields of classes and values, constructors, properties,
    /// methods and parameters, read back through reflection.
    /// </summary>
    internal const string EnumsAttributesSource = """"
        import System;
        import System.Reflection;

        into namespace EnumAttr
        {
        	public record value Rgb
        	{
        		public:
        			u8 R;
        			u8 G;
        			u8 B;
        			new(u8 R, u8 G, u8 B);
        	}

        	public value Plain { public: i32 x; new(i32 x); }

        	public enum Shade : Rgb
        	{
        		Red = new Rgb(255, 0, 0),
        		[Tag("verde")] Green = new Rgb(0, 255, 0),
        	}

        	public enum Size : Plain { Small = new Plain(1), Big = new Plain(10) }

        	public enum Day { Lunes, Martes }

        	public enum Word : str { Hola, Chau = "adios" }

        	public class TagAttribute : Attribute
        	{
        		public:
        			str text;
        			new(str text) { this.text = text; }
        	}

        	public value Point
        	{
        		public:
        			[Tag("x")] i32 x;
        			i32 y;
        	}

        	public class Shop
        	{
        		[Tag("count")] i32 count;
        		public:
        			[Tag("ctor")] new([Tag("start")] i32 start) { count = start; }
        			[Tag("prop")] i32 Count { get => count; }
        			[Tag("method")] Add([Tag("amount")] i32 amount, str note) : i32 => amount;
        	}

        	Tags(any[] found) : str
        	{
        		str text = "";
        		loop (any a in found)
        		{
        			if (a is TagAttribute tag)
        				text = text + "[" + tag.text + "]";
        		}
        		return text;
        	}

        	Main()
        	{
        		Shade shade = Shade.Green;
        		Rgb rgb = (Rgb)shade;
        		Console.WriteLine(rgb.G + " " + ((Plain)Size.Big).x);
        		Console.WriteLine(shade);
        		Console.WriteLine((Shade)new Rgb(255, 0, 0));
        		Console.WriteLine((i32)(Shade)new Rgb(1, 2, 3));
        		any day = Day.Martes;
        		Console.WriteLine(day.ToString() + " " + Word.Chau + " " + (str)Word.Chau);
        		BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        		loop (FieldInfo f in typeof(Shade).GetFields(all))
        			Console.WriteLine("enum " + f.Name + Tags(f.GetCustomAttributes()));
        		loop (FieldInfo f in typeof(Point).GetFields())
        			Console.WriteLine("value field " + f.Name + Tags(f.GetCustomAttributes()));
        		loop (FieldInfo f in typeof(Shop).GetFields(all))
        			Console.WriteLine("field " + f.Name + Tags(f.GetCustomAttributes()));
        		loop (ConstructorInfo c in typeof(Shop).GetConstructors())
        		{
        			Console.WriteLine("constructor" + Tags(c.GetCustomAttributes()));
        			loop (ParameterInfo p in c.GetParameters())
        				Console.WriteLine("  " + p.Name + Tags(p.GetCustomAttributes()));
        		}
        		Console.WriteLine("property" + Tags(typeof(Shop).GetProperty("Count")?.GetCustomAttributes() ?? []));
        		MethodInfo? add = typeof(Shop).GetMethod("Add");
        		Console.WriteLine("method" + Tags(add?.GetCustomAttributes() ?? []));
        		loop (ParameterInfo p in add?.GetParameters() ?? [])
        			Console.WriteLine("  " + p.Name + Tags(p.GetCustomAttributes()) + " " + p.IsDefined(typeof(TagAttribute)));
        	}
        }
        """";

    private const string EnumsAttributesExpected = """"
        255 10
        Green
        Red
        -1
        Martes Chau adios
        enum Red
        enum Green[verde]
        value field x[x]
        value field y
        field count[count]
        constructor[ctor]
          start[start]
        property[prop]
        method[method]
          amount[amount] true
          note false

        """";

    internal const string ReflectionSource = """"
        import System;
        import System.Collections;
        import System.Reflection;

        into namespace ReflTest
        {
        	public enum Color { Red, Green = 5, Blue }

        	public interface IShape { Area() : f64; }

        	public class Animal
        	{
        		public:
        			str name;
        			i32 legs;
        			static i32 created;
        			new(str name, i32 legs) { this.name = name; this.legs = legs; created++; }
        			virtual Speak() : str => "...";
        			Describe(str prefix) : str => prefix + name + " (" + legs + ")";
        			i32 Legs { get => legs; set => legs = value; }
        	}

        	public class Dog : Animal, IShape
        	{
        		public:
        			bool good;
        			new(str name) : base(name, 4) { good = true; }
        			override Speak() : str => "Woof";
        			Area() : f64 => 1.5;
        	}

        	public value Point
        	{
        		public:
        			i32 X;
        			i32 Y;
        			new(i32 x, i32 y) { X = x; Y = y; }
        			Sum() : i32 => X + Y;
        	}

        	public class Box<T>
        	{
        		public:
        			T item;
        			new(T item) { this.item = item; }
        			Get() : T => item;
        	}

        	public enum Level { Low, High }

        	public class DescriptionAttribute : Attribute
        	{
        		public:
        			str Text;
        			i32 Priority;
        			Level Level { get; set; }
        			Type? Related;
        			new(str text) { Text = text; }
        			override ToString() : str => "Description(" + Text + ", " + Priority + ", " + (i32)Level + ", " + (Related?.Name ?? "-") + ")";
        	}

        	public class Marker : Attribute { }

        	[Description("a thing", Priority = 3, Level = Level.High, Related = typeof(i64))]
        	[Marker]
        	public class Thing
        	{
        		public:
        			[Description("its size")] i32 Size;
        			[Marker] Grow(i32 by) { Size += by; }
        			[Description("its name", Priority = -1)] str Name { get; set; }
        			new() { Name = "thing"; }
        	}


        	NameOf<T>() : str => typeof(T).FullName;

        	Boxed<T>(T value) : any => value;

        	Back<T>(any value) : T => (T)value;

        	Main()
        	{
        		Type dogType = typeof(Dog);
        		Console.WriteLine(dogType.Name + " " + dogType.FullName + " " + dogType.IsClass);
        		Console.WriteLine(dogType.BaseType?.Name ?? "none");
        		Console.WriteLine(typeof(i32).FullName + " " + typeof(i32).IsPrimitive + " " + typeof(i32).IsValueType);
        		Console.WriteLine(typeof(str).FullName);
        		Console.WriteLine(typeof(Box<i32>).FullName + " " + typeof(Box<i32>).GetGenericArguments()[0].Name);
        		Console.WriteLine(typeof(i32[]).FullName + " " + typeof(Dog[,]).FullName + " " + typeof(i32?).FullName);
        		Console.WriteLine(typeof(Dog) == new Dog("Rex").GetType());
        		Console.WriteLine(typeof(Animal) == new Dog("Rex").GetType());
        		any p = new Point(2, 3);
        		Console.WriteLine(p.GetType().FullName);
        		any seven = 7;
        		Console.WriteLine(seven.GetType().Name);
        		Console.WriteLine(NameOf<i64>() + " " + NameOf<Dog>() + " " + NameOf<List<str>>() + " " + NameOf<f64[]>());
        		Console.WriteLine(typeof(IShape).IsAssignableFrom(typeof(Dog)) + " " + typeof(Animal).IsAssignableFrom(typeof(Dog)) + " " + typeof(Dog).IsSubclassOf(typeof(Animal)));
        		loop (str n in typeof(Color).GetEnumNames())
        			Console.Write(n + " ");
        		Console.WriteLine();
        		loop (i64 v in typeof(Color).GetEnumValues())
        			Console.Write(v + " ");
        		Console.WriteLine();
        		Dog rex = new Dog("Rex");
        		loop (FieldInfo f in typeof(Dog).GetFields())
        			Console.WriteLine("field " + f.Name + " : " + f.FieldType.Name + " = " + (f.GetValue(rex)?.ToString() ?? "null"));
        		FieldInfo? legs = typeof(Dog).GetField("legs");
        		legs?.SetValue(rex, 3);
        		Console.WriteLine(rex.legs);
        		MethodInfo? speak = typeof(Animal).GetMethod("Speak");
        		Console.WriteLine(speak?.Invoke(rex, [])?.ToString() ?? "null");
        		MethodInfo? describe = typeof(Dog).GetMethod("Describe");
        		Console.WriteLine(describe?.Invoke(rex, ["a dog: "])?.ToString() ?? "null");
        		PropertyInfo? legsProperty = typeof(Animal).GetProperty("Legs");
        		legsProperty?.SetValue(rex, 5);
        		Console.WriteLine(legsProperty?.GetValue(rex)?.ToString() ?? "null");
        		any made = Activator.CreateInstance(typeof(Dog), ["Fido"]);
        		if (made is Dog fido)
        			Console.WriteLine(fido.name + " " + fido.Speak());
        		any point = Activator.CreateInstance(typeof(Point), [10, 20]);
        		Console.WriteLine(typeof(Point).GetMethod("Sum")?.Invoke(point, [])?.ToString() ?? "null");
        		Console.WriteLine(typeof(Point).GetField("X")?.GetValue(point)?.ToString() ?? "null");
        		Console.WriteLine(Boxed<i32>(41).GetType().Name + " " + Back<i32>(Boxed<i32>(41)) + " " + Back<str>(Boxed<str>("hey")));
        		Box<str> b = new Box<str>("inside");
        		Console.WriteLine(typeof(Box<str>).GetField("item")?.GetValue(b)?.ToString() ?? "null");
        		Console.WriteLine(typeof(Animal).GetField("created")?.GetValue(null)?.ToString() ?? "null");
        		loop (MethodInfo m in typeof(Dog).GetMethods())
        			Console.Write(m.Name + " ");
        		Console.WriteLine();
        		loop (ConstructorInfo c in typeof(Animal).GetConstructors())
        			Console.WriteLine(c.ToString());

        		// attributes
        		loop (any a in typeof(Thing).GetCustomAttributes())
        			Console.WriteLine(a.ToString() + " " + a.GetType().Name);
        		Console.WriteLine(typeof(Thing).IsDefined(typeof(Marker)) + " " + typeof(Thing).GetCustomAttributes(typeof(DescriptionAttribute)).Length);
        		loop (any a in typeof(Thing).GetField("Size")?.GetCustomAttributes() ?? [])
        			Console.WriteLine("Size: " + a.ToString());
        		Console.WriteLine("Grow marked: " + (typeof(Thing).GetMethod("Grow")?.IsDefined(typeof(Marker)) ?? false));
        		loop (any a in typeof(Thing).GetProperty("Name")?.GetCustomAttributes() ?? [])
        			Console.WriteLine("Name: " + a.ToString());
        		Console.WriteLine(typeof(func<i32, str> : bool).FullName + " " + typeof(func<i32> : void).FullName);
        		Console.WriteLine(typeof(Point?).FullName + " " + typeof(Point?).IsNullable + " " + typeof(Point?).GetGenericArguments()[0].Name);
        		Console.WriteLine(typeof(Box<Dog>).GetGenericArguments()[0].BaseType?.Name ?? "-");
        		Console.WriteLine(typeof(Dog).GetInterfaces().Length + " " + typeof(Dog).GetInterfaces()[0].Name + " " + typeof(IShape).IsInterface);
        		any? nothing = null;
        		Console.WriteLine(typeof(Dog).IsInstanceOfType(rex) + " " + typeof(Dog).IsInstanceOfType(nothing) + " " + typeof(IShape).IsInstanceOfType(rex));
        	}
        }
        """";

    private const string ReflectionExpected = """"
        Dog ReflTest.Dog true
        Animal
        System.Int32 true true
        System.String
        ReflTest.Box<System.Int32> Int32
        System.Int32[] ReflTest.Dog[,] System.Int32?
        true
        false
        ReflTest.Point
        Int32
        System.Int64 ReflTest.Dog System.Collections.List<System.String> System.Float64[]
        true true true
        Red Green Blue 
        0 5 6 
        field good : Boolean = true
        field name : String = Rex
        field legs : Int32 = 4
        3
        Woof
        a dog: Rex (3)
        5
        Fido Woof
        30
        10
        Int32 41 hey
        inside
        4
        Speak Area Describe GetType ToString Hash 
        Void .ctor(System.String, System.Int32)
        Description(a thing, 3, 1, Int64) DescriptionAttribute
        System.Any Marker
        true 1
        Size: Description(its size, 0, 0, -)
        Grow marked: true
        Name: Description(its name, -1, 0, -)
        func<System.Int32, System.String> : System.Boolean func<System.Int32> : System.Void
        ReflTest.Point? true Point
        Animal
        1 IShape true
        true false true
        """" + "\n";

    [Fact]
    public void Seldom_written_syntax_program_prints_alike_on_the_VM_x64_and_LLVM() =>
        RunPrinting(CoreLibrary.Sources, "seldom written syntax", SeldomSource, SeldomExpected);

    /// <summary>
    /// What is written seldom: a hole's width and format (`{x,6}`, `{x,-w}`, `{pi:F2}`), arrays of arrays that start null
    /// and arrays of two dimensions, a `+` before a number, `var` and comparison patterns, a type's own operators (between
    /// two operands, before one and after one), `yield break`, `checked` and `unchecked` as blocks and as expressions,
    /// `nameof` of a type that is more than a name, `sizeof`, a primitive's static members and `with`.
    /// </summary>
    internal const string SeldomSource = """"
        import System;
        import System.Collections;

        record value Vec
        {
        public:
            i32 X; i32 Y;
            new(i32 x, i32 y) { X = x; Y = y; }
            op <+>(Vec a, Vec b) : Vec precedence(PrecedenceLevel.Additive) => new Vec(a.X + b.X, a.Y + b.Y);
            left op ~~(Vec a) : i32 => a.X * a.Y;
            right op !!(Vec a) : i32 => a.X + 100;
        }

        Evens(i32 upTo) : Iterator<i32>
        {
            loop (i32 i = 0..upTo)
            {
                if (i % 2 == 1) continue;
                if (i > 6) yield break;
                yield i;
            }
        }

        Main() : i32
        {
            i32 x = 42;
            f64 pi = 3.14159;
            Console.WriteLine($"[{x,6}] [{x,-6}] [{pi:F2}] [{x:X}]");
            i32 w = 5;
            Console.WriteLine($"[{x,w}] [{x,-w}]");
            i32[]?[] jag = new i32[3][]?;
            jag[0] = [1, 2];
            Console.WriteLine(jag[0]!.Length + jag.Length);
            i32[]?[] holes = new i32[2][]?;
            Console.WriteLine(holes[0] == null);
            i32[,] grid = new i32[2, 3];
            grid[1, 2] = 7;
            Console.WriteLine(grid[1, 2] + grid.Length);
            Console.WriteLine(+x);
            any thing = x;
            if (thing is var seen) Console.WriteLine(seen is i32);
            if (x is > 40 and < 50 and not 45) Console.WriteLine(x);
            Vec v = new Vec(1, 2) <+> new Vec(3, 4);
            Console.WriteLine(v.X + v.Y);
            Console.WriteLine(~~v);
            Console.WriteLine(v!!);
            i32 total = 0;
            loop (i32 e in Evens(100)) total += e;
            Console.WriteLine(total);
            i32 big = 2147483647;
            unchecked { big = big + 1; }
            Console.WriteLine(big);
            try { checked { big = big - 1; } Console.WriteLine("no"); } catch (Exception e) { Console.WriteLine(e.TypeName()); }
            Console.WriteLine(checked(x + 1) + unchecked(x * 2));
            Console.WriteLine(nameof(List<i32>) + nameof(i32[]) + nameof(x));
            Console.WriteLine(sizeof(i64) + sizeof(Vec));
            Console.WriteLine(i32.MaxValue);
            Vec moved = v with { X = 10 };
            Console.WriteLine(moved.X + moved.Y);
            return 0;
        }
        """";

    internal const string SeldomExpected = """"
        [    42] [42    ] [3.14] [2A]
        [   42] [42   ]
        5
        true
        13
        42
        true
        42
        10
        24
        104
        12
        -2147483648
        System.OverflowException
        127
        ListInt32[]x
        16
        2147483647
        16
        """" + "\n";

    [Fact]
    public void Values_holding_objects_as_type_arguments_program_prints_alike_on_the_VM_x64_and_LLVM() =>
        RunPrinting(CoreLibrary.Sources, "values holding objects", HeldValuesSource, HeldValuesExpected);

    /// <summary>
    /// A value or a tuple that holds objects (a string, an object of the program's) is a type argument like any other:
    /// kept in a List and a Dictionary while the collector runs, passed to and returned from generic functions, in an
    /// array, nullable. (Where references are counted it is not: a copy made by generic code would be an owner nothing
    /// counted.)
    /// </summary>
    internal const string HeldValuesSource = """"
        import System;
        import System.Collections;

        into namespace Held
        {
        	value Named { public: str Name; i32 Number; new(str name, i32 number) { Name = name; Number = number; } }

        	class Tag { public: str Text; new(str text) { Text = text; } }

        	value Tagged { public: Tag Mark; str Note; new(Tag mark, str note) { Mark = mark; Note = note; } }

        	First<T>(T a, T b) : T => a;

        	Both<T>(T a, T b) : (T, T) => (b, a);

        	Keep<T>(List<T> list, T item, i32 times)
        	{
        		loop (i32 i = 0..times)
        			list.Add(item);
        	}

        	Last<T>(T[] items) : T => items[items.Length - 1];

        	Main() : i32
        	{
        		// Values that hold strings, kept in a list while much else is made and thrown away.
        		List<Named> people = new List<Named>();
        		loop (i32 i = 0..3000)
        		{
        			people.Add(new Named("n" + i, i));
        			str waste = "w" + i + "-" + (i * 7);
        		}
        		i64 lengths = 0;
        		i64 numbers = 0;
        		loop (Named p in people)
        		{
        			lengths += p.Name.Length;
        			numbers += p.Number;
        		}
        		Console.WriteLine(people.Count + " " + lengths + " " + numbers);
        		Console.WriteLine(people[0].Name + " " + people[2999].Name + " " + people[1234].Name);

        		// Tuples with a string, in a list and in a dictionary.
        		List<(i32, str)> pairs = new List<(i32, str)>();
        		Dictionary<i32, (str, Named)> byNumber = new Dictionary<i32, (str, Named)>();
        		loop (i32 i = 0..500)
        		{
        			pairs.Add((i, "p" + i));
        			byNumber[i] = ("k" + i, new Named("d" + i, i * 2));
        		}
        		Console.WriteLine(pairs[499].Item2 + " " + pairs.Count + " " + byNumber[250].Item1 + " " + byNumber[250].Item2.Name + " " + byNumber[250].Item2.Number);

        		// Through generic functions: an argument, a result, a tuple of them, an array.
        		Named one = new Named("one", 1);
        		Named two = new Named("two", 2);
        		Console.WriteLine(First(one, two).Name + " " + First(("a", 1), ("b", 2)).Item1);
        		(Named, Named) swapped = Both(one, two);
        		Console.WriteLine(swapped.Item1.Name + " " + swapped.Item2.Name);
        		Named[] row = [one, two, new Named("three", 3)];
        		Console.WriteLine(Last(row).Name + " " + Last([("x", 1), ("y", 2)]).Item1);

        		// A value that holds an object of the program's own.
        		List<Tagged> tagged = new List<Tagged>();
        		Keep(tagged, new Tagged(new Tag("mark"), "note"), 3);
        		loop (i32 i = 0..2000)
        			tagged.Add(new Tagged(new Tag("t" + i), "n" + i));
        		Console.WriteLine(tagged.Count + " " + tagged[1].Mark.Text + " " + tagged[2002].Mark.Text + " " + tagged[2002].Note);

        		// Nullable, removed, sorted.
        		Named? maybe = people.Count > 0 ? people[7] : null;
        		Console.WriteLine(maybe.HasValue ? maybe.Value.Name : "none");
        		people.RemoveAt(0);
        		Console.WriteLine(people[0].Name + " " + people.Count);
        		return 0;
        	}
        }
        """";

    internal const string HeldValuesExpected = """"
        3000 13890 4498500
        n0 n2999 n1234
        p499 500 k250 d250 500
        one a
        two one
        three y
        2003 mark t1999 n1999
        n7
        n1 2999
        """" + "\n";

    [Fact]
    public void Nullable_type_parameters_program_prints_alike_on_the_VM_x64_and_LLVM() =>
        RunPrinting(CoreLibrary.Sources, "nullable type parameters", NullableParametersSource, NullableParametersExpected);

    /// <summary>
    /// `T?` of a type parameter that may be anything, with a class, a string, a number and a value for T: as a parameter
    /// and a result of a generic function, through two calls, as a field of a generic class (read and written by its
    /// methods and from outside), in a virtual method called through its base, and in a generic value's constructor.
    /// Generic code keeps one shape for its `T?`; where it meets code that knows T is a class, one is made from the other.
    /// </summary>
    internal const string NullableParametersSource = """"
        import System;
        import System.Collections;

        into namespace Maybe
        {
        	class Dog { public: str Name; new(str name) { Name = name; } }

        	IsNone<T>(T? x) : bool => x == null;

        	Or<T>(T? x, T other) : T => x ?? other;

        	Same<T>(T? x) : T? => x;

        	Twice<T>(T? x) : T? => Same(Same(x));

        	FirstOr<T>(List<T> items, T? none) : T? => items.Count > 0 ? items[0] : none;

        	class Slot<T>
        	{
        		public:
        			T? Item;
        			new() { }
        			Put(T? item) { Item = item; }
        			Take() : T? => Item;
        			TakeOr(T other) : T => Item ?? other;
        			Empty() : bool => Item == null;
        	}

        	base class Source<T>
        	{
        		public:
        			virtual Next(T? last) : T? => last;
        	}

        	class Echo<T> : Source<T>
        	{
        		public:
        			override Next(T? last) : T? => last;
        	}

        	value Pair<T> { public: T? Left; T? Right; new(T? left, T? right) { Left = left; Right = right; } }

        	Main() : i32
        	{
        		// A function over `T?`, with a class, a string, a number and a value for T.
        		Console.WriteLine(IsNone<str>("s") + " " + IsNone<str>(null) + " " + IsNone<i32>(3) + " " + IsNone<i32>(null) + " " + IsNone<Dog>(new Dog("rex")) + " " + IsNone<Dog>(null));
        		Console.WriteLine(Or<str>(null, "fallback") + " " + Or<str>("given", "fallback") + " " + Or<i32>(null, 7) + " " + Or<i32>(5, 7) + " " + Or<Dog>(null, new Dog("b")).Name);

        		// A result that is `T?`: as it came, through two calls, and from a list.
        		str? back = Same<str>("back");
        		str? none = Same<str>(null);
        		Console.WriteLine((back ?? "-") + " " + (none ?? "-") + " " + (Twice<str>("twice") ?? "-") + " " + (Twice<Dog>(null) == null) + " " + (Twice<i32>(4) ?? 0));
        		List<str> names = new List<str>();
        		Console.WriteLine(FirstOr(names, null) ?? "empty");
        		names.Add("first");
        		Console.WriteLine(FirstOr(names, null) ?? "empty");

        		// A generic class with a `T?` field, read and written through its methods and directly.
        		Slot<str> text = new Slot<str>();
        		Console.WriteLine(text.Empty() + " " + (text.Take() ?? "-") + " " + text.TakeOr("other") + " " + (text.Item == null));
        		text.Put("put");
        		Console.WriteLine(text.Empty() + " " + (text.Take() ?? "-") + " " + text.TakeOr("other") + " " + (text.Item ?? "-"));
        		text.Item = "set";
        		Console.WriteLine(text.Take() ?? "-");
        		text.Item = null;
        		Console.WriteLine(text.Empty());
        		Slot<Dog> dog = new Slot<Dog>();
        		dog.Put(new Dog("fido"));
        		Console.WriteLine(dog.Take()!.Name + " " + dog.Item!.Name);
        		Slot<i32> number = new Slot<i32>();
        		number.Put(9);
        		Console.WriteLine((number.Take() ?? 0) + " " + (number.Item ?? 0) + " " + number.TakeOr(1));

        		// A virtual method over `T?`, called through its base.
        		Source<str> source = new Echo<str>();
        		Console.WriteLine((source.Next("echo") ?? "-") + " " + (source.Next(null) ?? "-"));

        		// A value with `T?` fields.
        		Pair<str> pair = new Pair<str>("left", null);
        		Console.WriteLine((pair.Left ?? "-") + " " + (pair.Right ?? "-"));
        		return 0;
        	}
        }
        """";

    internal const string NullableParametersExpected = """"
        false true false true false true
        fallback given 7 5 b
        back - twice true 4
        empty
        first
        true - other true
        false put put put
        set
        true
        fido fido
        9 9 9
        echo -
        left -
        """" + "\n";

    [Fact]
    public void Nullables_of_a_class_parameter_inside_other_types_program_prints_alike_on_the_VM_x64_and_LLVM() =>
        RunPrinting(CoreLibrary.Sources, "nullables of a class parameter", ClassNullablesSource, ClassNullablesExpected);

    /// <summary>
    /// `T?` inside another type (an array of them, a function over them) with `T : class`: every `T?` is then a class's
    /// nullable, in generic code and outside it, so arrays and functions of them go between the two as they are.
    /// </summary>
    internal const string ClassNullablesSource = """"
        import System;
        Count<T : class>(T?[] items) : i32
        {
            i32 n = 0;
            loop (T? item in items)
                if (item != null)
                    n++;
            return n;
        }
        Head<T : class>(T?[] items) : T? => items[0];
        Apply<T : class>(func<T?> : T? f, T? x) : T? => f(x);
        Main() : i32
        {
            str?[] words = ["a", null, "c"];
            Console.WriteLine(Count(words) + " " + (Head(words) ?? "-"));
            Console.WriteLine(Apply<str>(s => s == null ? "none" : s + "!", "hey") ?? "-");
            Console.WriteLine(Apply<str>(s => s == null ? "none" : s + "!", null) ?? "-");
            return 0;
        }
        """";

    internal const string ClassNullablesExpected = """"
        2 a
        hey!
        none
        """" + "\n";

    [Fact]
    public void Wide_integers_and_floats_program_prints_alike_on_the_VM_x64_and_LLVM() =>
        RunPrinting(CoreLibrary.Sources, "wide integers and floats", WideFloatsSource, WideFloatsExpected);

    /// <summary>
    /// Integers wider than 64 bits to and from floats, with values only known while the program runs: i128, u128 and
    /// i256 to f64 and f32 and back, out of range (saturating to the nearest limit) and NaN (zero).
    /// </summary>
    internal const string WideFloatsSource = """"
        import System;

        into namespace Wide
        {
        	Through(i128 x) : i128 => x;

        	Main() : i32
        	{
        		i32[] seeds = [0, 1, -3, 77, 1000, -2147483647];
        		loop (i32 s in seeds)
        		{
        			i128 a = Through((i128)s * (i128)1000000007);
        			f64 d = (f64)a;
        			f32 f = (f32)a;
        			u128 u = (u128)(s < 0 ? -s : s) * (u128)3;
        			i256 big = (i256)a * (i256)a;
        			Console.WriteLine(s + ": " + d + " " + f + " " + (f64)u + " " + (f64)big);
        			f64 back = d * 1.5;
        			Console.WriteLine("   " + (i128)back + " " + (u128)(back < 0.0 ? -back : back) + " " + (i256)back + " " + (i128)(f32)back);
        		}
        		f64 huge = 1e300;
        		Console.WriteLine((i128)huge + " " + (i128)(-huge) + " " + (u128)(-1.0) + " " + (i128)(0.0 / 0.0));
        		return 0;
        	}
        }
        """";

    internal const string WideFloatsExpected = """"
        0: 0 0 0 0
           0 0 0 0
        1: 1000000007 1E+09 3 1.000000014e+18
           1500000010 1500000010 1500000010 1500000000
        -3: -3000000021 -3E+09 9 9.000000126e+18
           -4500000031 4500000031 -4500000031 -4500000256
        77: 77000000539 7.7E+10 231 5.929000083006e+21
           115500000808 115500000808 115500000808 115499999232
        1000: 1000000007000 1E+12 3000 1.0000000140000001e+24
           1500000010500 1500000010500 1500000010500 1500000026624
        -2147483647: -2.1474836620323855e+18 -2.1474836E+18 6442450941 4.611686078696025e+36
           -3221225493048578048 3221225493048578048 -3221225493048578048 -3221225472000000000
        170141183460469231731687303715884105727 -170141183460469231731687303715884105728 0 0
        """" + "\n";
}
