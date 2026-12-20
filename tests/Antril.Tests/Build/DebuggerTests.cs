using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using Larva.Testing;

namespace Antril.Tests;

/// <summary><c>larva dap</c> as an editor uses it: a project built, stopped at lines, followed step by step and looked into.</summary>
public sealed class DebuggerTests : CheckedTest
{
    private readonly string root = TestEnvironment.TempFolder("debugger");

    private const string Program = """
        import System;
        import System.Collections;
        import System.Threading.Tasks;

        class Counter
        {
            private i32 total;
            public str Name { get; set; }

            public Add(i32 by) : i32
            {
                total = total + by;
                return total;
            }
        }

        Fail(i32 depth) : i32
        {
            if (depth == 0)
            {
                throw new InvalidOperationException("boom");
            }
            return Fail(depth - 1);
        }

        async Later(i32 count) : Task<i32>
        {
            i32 sum = 0;
            loop (i32 i = 0..count)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(1));
                sum = sum + i;
            }
            return sum;
        }

        Main() : void
        {
            Counter counter = new Counter();
            counter.Name = "ñandú";
            i32 factor = counter.Add(2) + counter.Add(3);
            List<str> words = new List<str>();
            words.Add("uno");
            i32[] numbers = [3, 4, 5];
            f64 half = 0.5;
            try
            {
                Fail(2);
            }
            catch (InvalidOperationException e)
            {
                Console.WriteLine(e.Message);
            }
            func<i32> : i32 times = n => n * factor;
            Console.WriteLine($"{times(4)} {words.Count} {numbers.Length} {half}");
            Console.WriteLine($"{Later(3).Result}");
        }
        """;

    private string Source => Path.Combine(root, "App.ant");

    /// <summary>The line (from 1) that has <paramref name="text"/>.</summary>
    private static int Line(string text) => Program.ReplaceLineEndings("\n").Split('\n').ToList().FindIndex(l => l.Contains(text)) + 1;

    public override void Dispose()
    {
        if (Directory.Exists(root))
            Directory.Delete(root, true);
        base.Dispose();
    }

    private string Project(string backend)
    {
        Directory.CreateDirectory(root);
        File.WriteAllText(Source, Program);
        string queen = Path.Combine(root, "project.queen");
        File.WriteAllText(queen, $"queen 1.0;\n\nchunk PROJ:\n   name: App,\n   type: exe\n\nchunk BUILD:\n   backend: {backend}\n");
        return queen;
    }

    [Theory]
    [InlineData("x64")]
    [InlineData("llvm")]
    public void A_program_is_followed_and_looked_into(string backend)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "larva's own debugger is for Windows");
        using var editor = new Editor();
        string queen = Project(backend);
        editor.Request("initialize");
        editor.Request("launch", new JsonObject { ["program"] = queen });
        editor.Event("initialized");
        // A line without code stands for the next one with some; past the end there is none.
        int moved = Line("if (depth == 0)") - 2, start = Line("i32 factor");
        var placed = editor.Break(Source, start, moved, 1000);
        Check("a breakpoint at its line", placed[0] == start, $"{placed[0]}");
        Check("a breakpoint where there is no code goes on to the next line with some", placed[1] == Line("if (depth == 0)"), $"{placed[1]}");
        Check("a breakpoint after the end has no place", placed[2] is null, $"{placed[2]}");
        editor.Break(Source, start);

        editor.Go("configurationDone");
        At(editor, "the breakpoint", "breakpoint", "Main", "i32 factor");
        Check("a local not assigned yet is zero", editor.Evaluate("half") == "0", editor.Evaluate("half"));
        editor.Go("stepIn");
        At(editor, "a step into a call", "step", "Counter.Add", "total = total + by");
        Check("a parameter", editor.Evaluate("by") == "2", editor.Evaluate("by"));
        Check("a field of this", editor.Evaluate("total") == "0", editor.Evaluate("total"));
        editor.Go("next");
        Check("the field assigned", editor.Evaluate("this.total") == "2", editor.Evaluate("this.total"));
        editor.Go("stepOut");
        At(editor, "a step out", "step", "Main", "i32 factor");
        editor.Go("next");
        At(editor, "a step over a call", "step", "Main", "List<str> words");
        editor.Break(Source, Line("Fail(2)"));
        editor.Go("continue");
        At(editor, "the next breakpoint", "breakpoint", "Main", "Fail(2)");

        var locals = editor.Locals();
        Check("a captured local", locals.GetValueOrDefault("factor").Text == "7", locals.GetValueOrDefault("factor").Text);
        Check("a fraction", locals.GetValueOrDefault("half").Text == "0.5", locals.GetValueOrDefault("half").Text);
        Check("no local of the compiler's", locals.Keys.All(k => !k.Contains('$')), string.Join(" ", locals.Keys));
        string fields = string.Join(" ", editor.Within(locals.GetValueOrDefault("counter").Reference).Select(f => $"{f.Key}={f.Value.Text}"));
        Check("an object's fields", fields.Contains("total=5") && fields.Contains("=\"ñandú\""), fields);
        string elements = string.Join(" ", editor.Within(locals.GetValueOrDefault("numbers").Reference).Select(f => $"{f.Key}={f.Value.Text}"));
        Check("an array's elements", elements == "[0]=3 [1]=4 [2]=5", elements);
        Check("a list's element", editor.Evaluate("words[0]") == "\"uno\"", editor.Evaluate("words[0]"));
        Check("a name that is not there is refused", editor.Evaluate("nothing").StartsWith("refused", StringComparison.Ordinal), editor.Evaluate("nothing"));

        // Over a call that throws: to the catch. Where it is thrown, when asked.
        editor.Go("next");
        At(editor, "a step over a call that throws", "step", "Main", "Console.WriteLine(e.Message)");
        editor.Break(Source, Line("{times(4)}"));
        editor.Go("continue");
        editor.Go("stepIn");
        At(editor, "a step into a lambda", "step", "Main$lambda0", "n => n * factor");
        Check("a lambda's parameter", editor.Evaluate("n") == "4", editor.Evaluate("n"));
        Check("what a lambda captures", editor.Evaluate("factor") == "7", editor.Evaluate("factor"));

        // An async function goes on in another call: its locals are still there.
        editor.Break(Source, Line("sum = sum + i"));
        foreach (string sum in (string[])["0", "0", "1"])
        {
            editor.Go("continue");
            At(editor, "inside an async function", "breakpoint", "Later", "sum = sum + i");
            Check($"a local across an await ({sum})", editor.Evaluate("sum") == sum, editor.Evaluate("sum"));
        }
        editor.Break(Source);
        editor.Go("continue");
        Check("the program ended well", editor.ExitCode == 0, $"{editor.ExitCode}");
        Check("what it wrote", editor.Output.ReplaceLineEndings("\n") == "boom\n28 1 3 0.5\n3\n", editor.Output);
    }

    [Fact]
    public void A_program_stops_where_an_exception_is_thrown_and_when_asked()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "larva's own debugger is for Windows");
        using var editor = new Editor();
        Directory.CreateDirectory(root);
        File.WriteAllText(Source, Program.Replace("Console.WriteLine($\"{Later(3).Result}\");", "loop (true) { Task.Delay(TimeSpan.FromMilliseconds(5)).Wait(); }"));
        editor.Request("initialize");
        editor.Request("launch", new JsonObject { ["program"] = Source });
        editor.Event("initialized");
        editor.Request("setExceptionBreakpoints", new JsonObject { ["filters"] = new JsonArray("thrown") });
        editor.Go("configurationDone");
        At(editor, "where it is thrown", "exception", "Fail", "throw new");
        editor.Go("next");
        At(editor, "from there, where it is caught", "step", "Main", "Console.WriteLine(e.Message)");
        editor.Request("continue", new JsonObject { ["threadId"] = editor.Thread });
        Thread.Sleep(300);
        editor.Go("pause");
        Check("a pause", editor.Reason == "pause", editor.Reason);
        Check("a pause shows the program's stack", editor.Stack.Any(f => f.Name == "Main" && f.Line == Line("Console.WriteLine($\"{Later(3).Result}\")")), string.Join(", ", editor.Stack));
    }

    [Fact]
    public void A_program_that_does_not_build_says_why()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "larva's own debugger is for Windows");
        using var editor = new Editor();
        Directory.CreateDirectory(root);
        File.WriteAllText(Source, "Main() : void\n{\n    Nothing();\n}\n");
        editor.Request("initialize");
        var answer = editor.Request("launch", new JsonObject { ["program"] = Source });
        editor.Event("terminated");
        Check("refused", answer["success"]!.GetValue<bool>() == false, answer.ToJsonString());
        Check("the compiler's error", editor.Said.Contains("App.ant(3,5)"), editor.Said);
    }

    /// <summary>With the machine's debugger (what Linux and macOS use): larva builds, and it stops at the line asked.</summary>
    [Fact]
    public void The_machine_s_debugger_stops_at_a_line()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "larva's own debugger is used on Windows");
        using var editor = new Editor();
        string queen = Project("llvm");
        var started = editor.Request("initialize", new JsonObject { ["adapterID"] = "larva", ["linesStartAt1"] = true, ["columnsStartAt1"] = true, ["pathFormat"] = "path" });
        Assert.SkipUnless(started["success"]!.GetValue<bool>(), $"{started["message"]}");
        editor.Request("launch", new JsonObject { ["program"] = queen }, wait: false);
        editor.Event("initialized");
        int line = Line("total = total + by");
        editor.Break(Source, line);
        editor.Go("configurationDone");
        Check("at the line", editor.Stack is [{ Line: var at }, ..] && at == line, string.Join(", ", editor.Stack));
        Check("a parameter", editor.Evaluate("by") == "2", editor.Evaluate("by"));
    }

    private void At(Editor editor, string what, string reason, string function, string text)
    {
        var top = editor.Stack.FirstOrDefault(f => f.Line > 0);
        Check($"{what}: {function}, `{text}`", editor.Reason == reason && top.Name == function && top.Line == Line(text), $"{editor.Reason} {string.Join(", ", editor.Stack.Take(4))}\n{editor.Said}");
    }

    /// <summary>An editor: what it asks <c>larva dap</c>, and what it is told.</summary>
    private sealed class Editor : IDisposable
    {
        private readonly Process process;
        private readonly BlockingCollection<JsonObject> inbox = [];
        private readonly List<JsonObject> events = [];
        private int sequence, frame;

        public string Output { get; private set; } = "";
        public string Said { get; private set; } = "";
        public int? ExitCode { get; private set; }
        public int Thread { get; private set; }
        public string Reason { get; private set; } = "";
        public List<(string Name, int Line)> Stack { get; private set; } = [];

        public Editor()
        {
            process = Process.Start(new ProcessStartInfo("dotnet", [Repositories.LarvaCli, "dap"]) { RedirectStandardInput = true, RedirectStandardOutput = true })!;
            new Thread(() =>
            {
                while (Read() is { } message)
                    inbox.Add(message);
                inbox.CompleteAdding();
            }) { IsBackground = true }.Start();
        }

        private JsonObject? Read()
        {
            var output = process.StandardOutput.BaseStream;
            var header = new StringBuilder();
            while (!header.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
            {
                int next = output.ReadByte();
                if (next < 0)
                    return null;
                header.Append((char)next);
            }
            var body = new byte[int.Parse(header.ToString().Split(':')[1])];
            output.ReadExactly(body);
            return JsonNode.Parse(body) as JsonObject;
        }

        private JsonObject Next()
        {
            if (!inbox.TryTake(out var message, (int)LarvaCommand.Timeout.TotalMilliseconds))
                throw new InvalidOperationException($"larva dap says nothing more\n{Said}");
            if (message["type"]!.GetValue<string>() == "event")
            {
                var body = message["body"];
                switch (message["event"]!.GetValue<string>())
                {
                    case "output" when body!["category"]?.GetValue<string>() == "stdout":
                        Output += body["output"];
                        break;
                    case "output":
                        Said += body!["output"];
                        break;
                    case "exited":
                        ExitCode = body!["exitCode"]!.GetValue<int>();
                        break;
                }
                events.Add(message);
            }
            return message;
        }

        public JsonObject Request(string command, JsonObject? arguments = null, bool wait = true)
        {
            byte[] body = Encoding.UTF8.GetBytes(new JsonObject { ["seq"] = ++sequence, ["type"] = "request", ["command"] = command, ["arguments"] = arguments ?? [] }.ToJsonString());
            var input = process.StandardInput.BaseStream;
            input.Write(Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n"));
            input.Write(body);
            input.Flush();
            while (wait)
            {
                var message = Next();
                if (message["type"]!.GetValue<string>() == "response" && message["request_seq"]!.GetValue<int>() == sequence)
                    return message;
            }
            return [];
        }

        public JsonObject Event(params string[] names)
        {
            while (true)
            {
                int at = events.FindIndex(e => names.Contains(e["event"]!.GetValue<string>()));
                if (at >= 0)
                {
                    var found = events[at];
                    events.RemoveRange(0, at + 1);
                    return found;
                }
                if (events.Any(e => e["event"]!.GetValue<string>() == "terminated"))
                    throw new InvalidOperationException($"it ended before {string.Join(" or ", names)}\n{Said}");
                Next();
            }
        }

        public List<int?> Break(string file, params int[] lines)
        {
            var answer = Request("setBreakpoints", new JsonObject
            {
                ["source"] = new JsonObject { ["path"] = file },
                ["breakpoints"] = new JsonArray([.. lines.Select(l => (JsonNode)new JsonObject { ["line"] = l })]),
            });
            return [.. answer["body"]!["breakpoints"]!.AsArray().Select(b => b!["verified"]!.GetValue<bool>() ? b["line"]!.GetValue<int>() : (int?)null)];
        }

        /// <summary>Asks for something that lets the program run (or stops it), and waits until it stops or ends.</summary>
        public void Go(string command)
        {
            Request(command, new JsonObject { ["threadId"] = Thread });
            var what = Event("stopped", "terminated");
            Stack = [];
            Reason = "ended";
            if (what["event"]!.GetValue<string>() != "stopped")
                return;
            Reason = what["body"]!["reason"]!.GetValue<string>();
            Thread = what["body"]!["threadId"]!.GetValue<int>();
            var frames = Request("stackTrace", new JsonObject { ["threadId"] = Thread })["body"]!["stackFrames"]!.AsArray();
            Stack = [.. frames.Select(f => (f!["name"]!.GetValue<string>(), f["source"] is null ? 0 : f["line"]!.GetValue<int>()))];
            frame = (frames.FirstOrDefault(f => f!["source"] is not null) ?? frames[0])!["id"]!.GetValue<int>();
        }

        public string Evaluate(string expression)
        {
            var answer = Request("evaluate", new JsonObject { ["frameId"] = frame, ["expression"] = expression, ["context"] = "watch" });
            return answer["success"]!.GetValue<bool>() ? answer["body"]!["result"]!.GetValue<string>() : $"refused: {answer["message"]}";
        }

        public Dictionary<string, (string Text, int Reference)> Locals() =>
            Within(Request("scopes", new JsonObject { ["frameId"] = frame })["body"]!["scopes"]![0]!["variablesReference"]!.GetValue<int>());

        public Dictionary<string, (string Text, int Reference)> Within(int reference)
        {
            var found = new Dictionary<string, (string, int)>();
            if (reference == 0)
                return found;
            foreach (var variable in Request("variables", new JsonObject { ["variablesReference"] = reference })["body"]!["variables"]!.AsArray())
                found[variable!["name"]!.GetValue<string>()] = (variable["value"]!.GetValue<string>(), variable["variablesReference"]!.GetValue<int>());
            return found;
        }

        public void Dispose()
        {
            try
            {
                if (!process.HasExited)
                    Request("disconnect", wait: false);
                process.StandardInput.Close();
            }
            catch (IOException) { }
            if (!process.WaitForExit(10_000))
                process.Kill(entireProcessTree: true);
            process.Dispose();
        }
    }
}
