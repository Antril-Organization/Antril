// An enum in generic code: its own type (typeof, a box, a List of it), and its integer in every operation.

using System.Diagnostics;

namespace Antril.Tests;

/// <summary>A type parameter that stands for an enum knows which enum it is, on each back end and across libraries.</summary>
public sealed class EnumIdentityTests : CheckedTest
{
    private static readonly Dictionary<string, string> NoExtras = [];

    private readonly string root = TestEnvironment.TempFolder("enum-identity");

    public override void Dispose()
    {
        if (Directory.Exists(root))
            Directory.Delete(root, true);
        base.Dispose();
    }

    private string At(string name) => Path.Combine(root, name);

    private (int Code, string Text) Larva(params string[] arguments) => LarvaCommand.RunAsGiven(NoExtras, root, arguments);

    private void Prints(string what, string source, string expected)
    {
        Directory.CreateDirectory(root);
        File.WriteAllText(At("enums.ant"), source);
        foreach (string backend in Platform.NativeBackends)
        {
            string exe = At(Platform.Exe($"enums-{backend}"));
            var (code, text) = Larva("build", "--backend", backend, "-o", exe, At("enums.ant"));
            Same($"{what} ({backend})", code == 0 ? LarvaCommand.Execute(exe) : text, expected);
        }
        if (FindNode() is { } node)
        {
            var (code, text) = Larva("build", "--target", "wasm", "-o", At("enums.js"), At("enums.ant"));
            Same($"{what} (WebAssembly)", code == 0 ? RunNode(node, At("enums.js")) : text, expected);
        }
    }

    private void Same(string what, string shown, string expected) =>
        Check(what, shown.ReplaceLineEndings("\n").TrimEnd('\n') == expected.ReplaceLineEndings("\n"), shown);

    private static string RunNode(string node, string script)
    {
        var start = new ProcessStartInfo(node) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        start.ArgumentList.Add(script);
        using var process = Process.Start(start)!;
        var errors = process.StandardError.ReadToEndAsync();
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return output + errors.Result;
    }

    private static string? FindNode() =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Where(d => d.Length > 0)
            .Select(d => Path.Combine(d, Platform.Exe("node"))).FirstOrDefault(File.Exists);

    [Fact]
    public void A_type_parameter_is_the_enum_it_stands_for() => Prints("typeof, boxes and casts", """
        import System;

        enum Color : u8 { Red, Green, Blue }
        enum Size { Small = 5, Big = 9 }
        enum Word : str { Yes = "y", No = "n" }
        enum Huge : u64 { Max = 18446744073709551615 }
        bitflag enum Access : u32 { Read, Write, Run }

        Show<T>(T value) : str
        {
        	any? boxed = value;
        	return $"{typeof(T).Name} {boxed?.ToString() ?? "null"} {typeof(T).IsEnum}";
        }
        Names<T>() : str
        {
        	str all = "";
        	loop (str n in typeof(T).GetEnumNames())
        		all = all + n + ";";
        	return all;
        }
        Back<T>(any value) : T => (T)value;
        IsColor<T>() : bool => typeof(T) == typeof(Color);
        IsByte<T>() : bool => typeof(T) == typeof(u8);
        Made<T>(T[] values) : str => typeof(T[]).Name + " " + typeof(T?).Name;

        Main()
        {
        	Console.WriteLine(Show(Color.Green));
        	Console.WriteLine(Show(Size.Big));
        	Console.WriteLine(Show(Word.No));
        	Console.WriteLine(Show(Huge.Max));
        	Console.WriteLine(Show(Access.Read | Access.Run));
        	Console.WriteLine(Show((Color)7));
        	Console.WriteLine(Show((u8)1));
        	Color? some = Color.Blue;
        	Color? none = null;
        	Console.WriteLine(Show(some) + " " + Show(none));
        	Console.WriteLine(Names<Color>() + " " + Names<Access>() + " " + Names<u8>());
        	Console.WriteLine(typeof(Huge).GetEnumValues()[0]);
        	Console.WriteLine($"{IsColor<Color>()} {IsByte<Color>()} {IsColor<u8>()} {IsByte<u8>()} {IsColor<Size>()}");
        	Console.WriteLine(Made([Color.Red]));
        	any o = Color.Green;
        	Console.WriteLine(Back<Color>(o) == Color.Green);
        	try { Console.WriteLine(Back<u8>(o)); }
        	catch (InvalidCastException) { Console.WriteLine("a Color is not a u8"); }
        	try { Console.WriteLine(Back<Color>((u8)1) == Color.Green); }
        	catch (InvalidCastException) { Console.WriteLine("a u8 is not a Color"); }
        }
        """, """
        Color Green true
        Size Big true
        Word No true
        Huge Max true
        Access Read | Run true
        Color 7 true
        UInt8 1 false
        Color? Blue false Color? null false
        Red;Green;Blue; Read;Write;Run; 
        -1
        true false false true false
        Color[] Color?
        true
        a Color is not a u8
        a u8 is not a Color
        """);

    [Fact]
    public void A_generic_type_of_an_enum_is_not_that_of_its_integer() => Prints("generic types", """
        import System;
        import System.Collections;

        enum Color : u8 { Red, Green, Blue }
        enum Shade : u8 { Dark, Light }

        public record class Pair<A, B> { public: A First; B Second; new(A a, B b) { First = a; Second = b; } }

        class Count<T>
        {
        	public:
        		static i32 Made;
        		new() { Made++; }
        }

        class Box<T>
        {
        	public:
        		enum Kind { Empty, Full }
        		Kind<T> Is = Kind<T>.Full;
        		T Value;
        		new(T value) { Value = value; }
        }

        KindOf(any value) : str
        {
        	if (value is List<u8>) return "bytes";
        	if (value is List<Shade>) return "shades";
        	if (value is List<Color> colors) return "colors " + colors.Count;
        	return "other";
        }

        Main()
        {
        	List<Color> colors = new List<Color>();
        	colors.Add(Color.Blue);
        	colors.Add(Color.Red);
        	Console.WriteLine(KindOf(colors) + " " + KindOf(new List<Shade>()) + " " + KindOf(new List<u8>()) + " " + KindOf(new List<i32>()));
        	Console.WriteLine(colors.GetType().FullName);
        	any array = new Color[2];
        	Console.WriteLine($"{array is u8[]} {array is Color[]} {array is Shade[]}");
        	Console.WriteLine(new Pair<Color, i32>(Color.Green, 3));
        	Console.WriteLine(new Pair<Color, i32>(Color.Green, 3) == new Pair<Color, i32>(Color.Green, 3));
        	Console.WriteLine(new Pair<Color, i32>(Color.Green, 3).Hash() == new Pair<Color, i32>(Color.Red, 3).Hash());
        	Console.WriteLine((Color.Red, 2));
        	Count<Color> a = new Count<Color>();
        	Count<Color> b = new Count<Color>();
        	Count<u8> c = new Count<u8>();
        	Console.WriteLine($"{Count<Color>.Made} {Count<u8>.Made} {Count<Shade>.Made}");
        	Console.WriteLine(new Box<i32>(1).Is.ToString());
        }
        """, """
        colors 2 shades bytes other
        System.Collections.List<Color>
        false true false
        Pair { First = Green, Second = 3 }
        true
        false
        (Red, 2)
        2 1 0
        Full
        """);

    [Fact]
    public void An_enum_of_a_library_is_the_same_in_the_program()
    {
        Directory.CreateDirectory(At("app"));
        File.WriteAllText(At("Paint.ant"), """
            import System;
            import System.Collections;

            into namespace Paint
            {
            	public enum Color : u8 { Red, Green, Blue }

            	public class Palette
            	{
            		public:
            			static NameOf<T>() : str => typeof(T).FullName;
            			static Shown<T>(T value) : str { any? boxed = value; return boxed?.ToString() ?? "null"; }
            			static Colors() : any => new List<Color>();
            			static Own() : str => NameOf<Color>() + " " + Shown(Color.Blue);
            	}
            }
            """);
        var (libCode, libText) = Larva("lib", "-o", At("Paint.dll"), At("Paint.ant"));
        Check("the library compiles", libCode == 0, libText);
        File.WriteAllText(Path.Combine(root, "app", "App.ant"), """
            import System;
            import System.Collections;
            import Paint;

            enum Mood : u8 { Calm, Loud }

            Main()
            {
            	Console.WriteLine(Palette.Own());
            	Console.WriteLine(Palette.NameOf<Color>() + " " + Palette.Shown(Color.Green));
            	Console.WriteLine(Palette.NameOf<Mood>() + " " + Palette.Shown(Mood.Loud));
            	any colors = Palette.Colors();
            	Console.WriteLine($"{colors is List<Color>} {colors is List<Mood>} {colors is List<u8>}");
            }
            """);
        File.WriteAllText(Path.Combine(root, "app", "project.queen"), """
            queen 1.0;

            chunk PROJ:
               name: App,
               type: exe

            chunk DEPS:
               assembly: ../Paint.dll
            """);
        foreach (string backend in Platform.NativeBackends)
        {
            string exe = Path.Combine(root, "app", Platform.Exe($"app-{backend}"));
            var (code, text) = Larva("build", "-o", exe, "--backend", backend, Path.Combine(root, "app", "project.queen"));
            Same($"a library's enum ({backend})", code == 0 ? LarvaCommand.Execute(exe) : text, """
                Paint.Color Blue
                Paint.Color Green
                Mood Loud
                true false false
                """);
        }
    }
}
