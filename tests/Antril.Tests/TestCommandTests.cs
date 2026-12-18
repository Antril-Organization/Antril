namespace Antril.Tests;

/// <summary>
/// <c>larva test</c>: the tests of a project ([Test], [Case], in its sources and in Name.test.ant) built as a program and
/// run, what it tells and its exit code; and what System.Testing needs of the language: `==` on a type parameter's values,
/// the more specific of two generic overloads, attributes that take any constant, functions found by reflection.
/// </summary>
public sealed class TestCommandTests : CheckedTest
{
    private readonly string root = TestEnvironment.TempFolder("test-command");

    private static readonly Dictionary<string, string> NoExtras = [];

    private const string Tests = """
        import System;
        import System.Collections;
        import System.Testing;
        import System.Threading.Tasks;

        into namespace Shapes
        {
        	public class AreaTests
        	{
        		i32 made = 1;
        		[Test] Passes() { Assert.Equal(6, Area.Of(2, 3)); Assert.Equal(1, made); made = 2; }
        		[Test("a name")] Named() { Assert.Equal(1, made); Assert.Equal(2, Hidden.Two()); }
        		[Case(2, 3, 6)]
        		[Case(2, 3, 7)]
        		Cases(i32 w, i32 h, i32 area) { Assert.Equal(area, Area.Of(w, h)); }
        		[Test(Skip = "later")] Skipped() { Assert.Fail("not run"); }
        		[Test(Alone = true)] Throws()
        		{
        			Assert.Equal("negative", Assert.Throws<ArgumentException>(() => { Area.Checked(-1); }).Message);
        			Assert.Throws<KeyNotFoundException>(() => { Area.Checked(-1); });
        		}
        		[Test] Lists()
        		{
        			List<i32> a = new List<i32>();
        			a.Add(1);
        			Assert.Equal(a, a);
        			Assert.Equal([1, 2], [1, 3]);
        		}
        		[Test] async Waits() : Task { await Task.Delay(TimeSpan.FromMilliseconds(5)); throw new InvalidOperationException("after <waiting>"); }
        		[Test] Closes() { made = 5; }
        		public: Dispose() { if (made == 5) throw new InvalidOperationException("disposed"); }
        	}

        	[Test] Free() { Assert.Near(0.3, 0.1 + 0.2, 1e-9); Assert.Null(null); Assert.Contains("a", "cat"); }
        	[Case(1, 2, 3)] Numbers(i64 a, u8 b, f32 c) { Assert.Equal((i64)1, a); Assert.Equal((u8)2, b); }
        	[Case(1.5, 7, null)] Nulls(f32 a, i64? b, str? c) { Assert.Null(c); Assert.Equal((i64)7, b ?? 0); }
        	[Case(Color.Green, true, typeof(i32))] Kinds(Color c, bool b, Type t) { Assert.Equal(Color.Green, c); Assert.True(b); Assert.True(t == typeof(i32)); }
        	[Case(300)] Outside(u8 a) { }
        	enum Color { Red, Green }
        }
        """;

    /// <summary>A library project with its sources and its tests beside them.</summary>
    private string Project(string name, string tests)
    {
        string folder = Path.Combine(root, name);
        Directory.CreateDirectory(Path.Combine(folder, "tests"));
        File.WriteAllText(Path.Combine(folder, "project.queen"), $$"""
            queen 1.0;

            chunk PROJ:
               name: {{name}},
               type: library

            chunk BUILD:
               reflection: none
            """);
        File.WriteAllText(Path.Combine(folder, "Shapes.ant"), """
            import System;

            into namespace Shapes
            {
            	public static class Area
            	{
            		public:
            			Of(i32 w, i32 h) : i32 => w * h;
            			Checked(i32 w) : i32 { if (w < 0) throw new ArgumentException("negative"); return w; }
            	}
            	internal static class Hidden { public: Two() : i32 => 2; }
            }
            """);
        File.WriteAllText(Path.Combine(folder, "tests", "Area.test.ant"), tests);
        return folder;
    }

    private static (int Code, string Output) Larva(string folder, params string[] arguments) => LarvaCommand.RunAsGiven(NoExtras, folder, arguments);

    [Fact]
    public void Tests_are_found_run_and_told()
    {
        string folder = Project("Shapes", Tests);
        var (code, text) = Larva(folder, "test", "--report", "results.xml");
        Check("some fail: exit code 1", code == 1, text);
        foreach (string line in (string[])[
            "7 passed, 6 failed, 1 skipped",
            "FAILED  Shapes.AreaTests.Cases(2, 3, 7)", "expected 7, got 6",
            "skipped Shapes.AreaTests.Skipped: later",
            "FAILED  Shapes.AreaTests.Throws", "expected System.KeyNotFoundException, got System.ArgumentException: negative",
            "FAILED  Shapes.AreaTests.Lists", "element 1: expected 2, got 3",
            "FAILED  Shapes.AreaTests.Waits", "threw System.InvalidOperationException: after <waiting>",
            "FAILED  Shapes.AreaTests.Closes", "threw System.InvalidOperationException: disposed",
            "FAILED  Shapes.Outside(300)", "the value is not a u8"])
            Check($"it says `{line}`", text.Contains(line), text);
        string report = Path.Combine(folder, "results.xml");
        var suite = File.Exists(report) ? System.Xml.Linq.XDocument.Load(report).Root!.Element("testsuite")! : new System.Xml.Linq.XElement("none");
        Check("the report is JUnit's: the counts, a case per test, why each failed",
            (string?)suite.Attribute("name") == "Shapes" && (string?)suite.Attribute("tests") == "14" && (string?)suite.Attribute("failures") == "6" && (string?)suite.Attribute("skipped") == "1"
            && suite.Elements("testcase").Count() == 14
            && suite.Elements("testcase").Any(c => (string?)c.Attribute("classname") == "Shapes.AreaTests" && (string?)c.Attribute("name") == "a name" && !c.HasElements)
            && suite.Elements("testcase").Any(c => (string?)c.Element("failure")?.Attribute("message") == "threw System.InvalidOperationException: after <waiting>"), suite.ToString());

        var (listCode, list) = Larva(folder, "test", "--list", "--filter", "AREATESTS.cases");
        Check("--list with --filter names the chosen ones, without building again",
            listCode == 0 && list.ReplaceLineEndings("\n").Trim() == "Shapes.AreaTests.Cases(2, 3, 6)\nShapes.AreaTests.Cases(2, 3, 7)", list);
        File.WriteAllText(Path.Combine(folder, "tests", "More.test.ant"), "import System.Testing;\n[Test] PassesToo() { }\n");
        var (passCode, pass) = Larva(folder, "test", "--filter", "Passes", "--jobs", "1");
        Check("only tests that pass: exit code 0 (one in a file just added)", passCode == 0 && pass.Contains("2 passed, 0 failed, 0 skipped"), pass);
        var (noneCode, none) = Larva(folder, "test", "--filter", "nothing like it");
        Check("a filter that leaves none: exit code 2, not a pass", noneCode == 2 && none.Contains("none of the 15 tests"), none);
        var (usageCode, usage) = Larva(folder, "test", "--jobs", "0");
        Check("a wrong option says how it is used", usageCode == 2 && usage.Contains("usage: larva test"), usage);
        var (buildCode, build) = Larva(folder, "build", "--check", "project.queen");
        Check("larva build leaves Name.test.ant out (they would need System.Testing)", OperatingSystem.IsWindows() ? buildCode == 0 : !build.Contains("test.ant"), build);
    }

    [Fact]
    public void Tests_that_cannot_run_are_said_before_any_runs()
    {
        string folder = Project("Wrong", """
            import System;
            import System.Testing;

            class NeedsOne { public: new(i32 x) { } [Test] NoObject() { } }
            [Test] WithParameters(i32 x) { }
            [Case(1, 2)] TooMany(i32 x) { }
            [Case(1)] Generic<T>(i32 x) { }
            [Test] Fine() { }
            """);
        var (code, text) = Larva(folder, "test");
        Check("exit code 2, with what is wrong with each", code == 2
            && text.Contains("NeedsOne.NoObject: NeedsOne cannot be made without arguments")
            && text.Contains("WithParameters takes 1 argument(s) and is given 0")
            && text.Contains("TooMany(1, 2) takes 1 argument(s) and is given 2")
            && text.Contains("Generic(1) has type parameters") && !text.Contains("passed"), text);
        File.WriteAllText(Path.Combine(folder, "tests", "Area.test.ant"), "");
        var (emptyCode, empty) = Larva(folder, "test");
        Check("a project without tests: exit code 2", emptyCode == 2 && empty.Contains("no tests"), empty);
    }

    /// <summary>Tests on several threads whose tasks and timers are the scheduler's, in a project called `test`, in a `System.…` namespace.</summary>
    [Fact]
    public void Tests_on_threads_wait_for_tasks_and_timers()
    {
        string folder = Project("test", """
            import System;
            import System.Testing;
            import System.Threading.Tasks;

            into namespace System.Mine
            {
            	class Waiting
            	{
            		public:
            			[Case(1)] [Case(2)] [Case(3)] [Case(4)]
            			Blocks(i32 n)
            			{
            				Task.Run(() => { Task.Delay(TimeSpan.FromMilliseconds(5)).Wait(); }).Wait();
            				Task.Delay(TimeSpan.FromMilliseconds(5)).Wait();
            				Later(n).Wait();
            			}
            			[Test] Fails() : Task { Task task = new Task(); task.Fail("only a text"); return task; }
            			Dispose(bool all) { Assert.Fail("not this one"); }
            			Dispose() { }
            	}
            	async Later(i32 n) : Task { await Task.Yield(); await Task.Delay(TimeSpan.FromMilliseconds(n)); }
            	[Case(1e300)] TooLarge(f32 x) { }
            }
            """);
        // A program: outside Windows it is the file `bin/test`, where the tests' folder would go.
        string queen = Path.Combine(folder, "project.queen");
        File.WriteAllText(queen, File.ReadAllText(queen).Replace("type: library", "type: exe"));
        File.WriteAllText(Path.Combine(folder, "Main.ant"), "Main() { }\n");
        Directory.CreateDirectory(Path.Combine(folder, "bin"));
        if (!OperatingSystem.IsWindows())
            File.WriteAllText(Path.Combine(folder, "bin", "test"), "the program");
        foreach (string jobs in (string[])["4", "1"])
        {
            var (code, text) = Larva(folder, "test", "--jobs", jobs);
            Check($"--jobs {jobs}: none hangs, what is no Exception is told, the Dispose without parameters is called", code == 1 && text.Contains("4 passed, 2 failed")
                && text.Contains("threw only a text") && text.Contains("the value is not a f32"), text);
        }
    }

    /// <summary>The values of a type parameter compare as their type does; of two generic overloads the more specific is called.</summary>
    [Fact]
    public void Generic_code_compares_values_and_picks_the_more_specific_overload()
    {
        string source = Path.Combine(root, "same.ant"), exe = Path.Combine(root, Platform.Exe("same"));
        Directory.CreateDirectory(root);
        File.WriteAllText(source, """
            import System;
            import System.Collections;
            import System.Reflection;

            value V { public: i32 A; str? B; new(i32 a, str? b) { A = a; B = b; } }
            value Near { public: i32 A; new(i32 a) { A = a; } static op ==(Near a, Near b) : bool => a.A / 10 == b.A / 10; static op !=(Near a, Near b) : bool => !(a == b); }
            value Holds<T> { public: T It; new(T it) { It = it; } }
            class C { }
            enum E { One, Two }
            Same<T>(T a, T b) : bool => (a, 0) == (b, 0);
            Which<T>(T a, T b) : i32 => 1;
            Which<T>(List<T> a, List<T> b) : i32 => 2;
            Which<T>(T[] a, T[] b) : i32 => 3;
            Main()
            {
            	Console.WriteLine($"{Same(1, 1)} {Same(1, 2)} {Same(1.5, 1.5)} {Same("a" + 1, "a1")} {Same("a", "b")} {Same(E.One, E.One)} {Same(E.One, E.Two)}");
            	Console.WriteLine($"{Same(new V(1, "x"), new V(1, "x"))} {Same(new V(1, "x"), new V(1, null))} {Same(new Near(11), new Near(12))} {Same(new Near(11), new Near(22))}");
            	Console.WriteLine($"{Same(new Holds<V>(new V(1, null)), new Holds<V>(new V(1, null)))} {Same(new Holds<str>("a"), new Holds<str>("b"))}");
            	C c = new C();
            	Console.WriteLine($"{Same(c, c)} {Same(c, new C())} {Same((1, "a"), (1, "a"))} {Same((1, "a"), (1, "b"))}");
            	i32? one = 1;
            	i32? other = 1;
            	i32? none = null;
            	Console.WriteLine($"{Same(one, other)} {Same(one, none)} {Same(none, none)}");
            	i32[] x = [1];
            	i32[] y = [1];
            	Console.WriteLine($"{Same(x, y)} {Which(1, 2)} {Which(new List<i32>(), new List<i32>())} {Which(x, y)}");
            	if (Assembly.Entry is Assembly program)
            	{
            		loop (MethodInfo f in program.GetFunctions())
            			Console.Write(f.Name + " ");
            	}
            	Console.WriteLine(Activator.CreateInstance(typeof(C)).GetType().Name);
            }
            """);
        foreach (string backend in OperatingSystem.IsWindows() ? (string[])["x64", "llvm"] : ["llvm"])
        {
            var (code, text) = LarvaCommand.RunAsGiven(NoExtras, root, "build", "--backend", backend, "-o", exe, source);
            string shown = code == 0 ? LarvaCommand.Execute(exe).ReplaceLineEndings("\n") : text;
            Check($"generic values ({backend})", shown == """
                true false true true false true false
                true false true false
                true false
                true false true false
                true false true
                true 1 2 3
                Same Which Which Which Main C

                """.ReplaceLineEndings("\n"), shown);
        }
        File.WriteAllText(source, "F<T>(T a, T[] b) : i32 => 1;\nF<T>(T[] a, T b) : i32 => 2;\nMain() { F([1], [1]); }\n");
        var (tieCode, tie) = LarvaCommand.RunAsGiven(NoExtras, root, "build", "--check", source);
        Check("two generic overloads where neither says more are still ambiguous or take nothing", tieCode == 1 && (tie.Contains("AN2058") || tie.Contains("AN2057")), tie);
        // `Base<Box<i32>>`'s first parameter is a `Box<i32>?`, not `Derived<i32>`'s `i32?`: neither says more.
        File.WriteAllText(source, """
            class Box<T> { }
            class Base<T> { public: F<U>(T? a, U b) : i32 => 1; }
            class Derived<T> : Base<Box<T>> { public: F<U>(T? a, Box<U> b) : i32 => 2; }
            Main() { new Derived<i32>().F(null, new Box<i32>()); }
            """);
        (tieCode, tie) = LarvaCommand.RunAsGiven(NoExtras, root, "build", "--check", source);
        Check("the declaring types' arguments count when two overloads are compared", tieCode == 1 && tie.Contains("AN2058"), tie);
    }

    /// <summary>An attribute's `any` argument: a constant in the type it is written in.</summary>
    [Fact]
    public void An_attribute_s_any_argument_keeps_its_type()
    {
        string source = Path.Combine(root, "any.ant"), exe = Path.Combine(root, Platform.Exe("any"));
        Directory.CreateDirectory(root);
        File.WriteAllText(source, """
            import System;
            import System.Reflection;

            attribute Holds { public: any Value; new(any Value); }
            [Holds(1)] class A { }
            [Holds(1u8)] class B { }
            [Holds(true ? 2i64 : 1)] class C { }
            [Holds(false ? typeof(i32) : typeof(str))] class D { }
            Show(Type type)
            {
            	any held = ((HoldsAttribute)type.GetCustomAttributes(typeof(HoldsAttribute))[0]).Value;
            	Console.WriteLine(held is Type t ? "typeof " + t.Name : held.GetType().Name);
            }
            Main() { Show(typeof(A)); Show(typeof(B)); Show(typeof(C)); Show(typeof(D)); }
            """);
        var (code, text) = LarvaCommand.RunAsGiven(NoExtras, root, "build", "-o", exe, source);
        string shown = code == 0 ? LarvaCommand.Execute(exe).ReplaceLineEndings("\n") : text;
        Check("i32, u8, i64 and a type", shown == "Int32\nUInt8\nInt64\ntypeof String\n", shown);
        File.WriteAllText(source, "import System;\nattribute Holds { public: any Value; new(any Value); }\n[Holds(300u8)] class A { }\nMain() { }\n");
        (code, text) = LarvaCommand.RunAsGiven(NoExtras, root, "build", "--check", source);
        Check("a literal its suffix does not fit is no constant", code == 1 && text.Contains("AN1060"), text);
    }
}
