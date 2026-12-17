namespace Antril.Tests;

/// <summary>
/// D8, the rules of the standard library's API: the LINQ words (`Any`, `All`, `Count`), `Get` throws and `TryGet` gives
/// `T?`, waits take a TimeSpan, a list finds and removes its items, a dictionary gives its values, and what a type keeps
/// for itself is not public.
/// </summary>
public sealed class ApiRuleTests : CheckedTest
{
    [Fact]
    public void The_library_follows_its_rules()
    {
        string printed = ProgramRun.Prints("""
            import System.Collections;
            import System.Threading;
            import System.Text;
            Main()
            {
                List<str> names = new List<str>();
                names.Add("ana"); names.Add("bo"); names.Add("cy");
                Console.WriteLine(names.IndexOf("bo") + " " + names.Contains("cy") + " " + names.Remove("ana") + " " + names.Remove("zed") + " " + names.Count);
                Dictionary<str, i32> ages = new Dictionary<str, i32>();
                ages["ana"] = 30; ages["bo"] = 12;
                Console.WriteLine((ages.TryGet("ana") ?? -1) + " " + (ages.TryGet("zed") ?? -1) + " " + ages.Values().Count(a => a > 18));
                str missing = "";
                try { ages.Get("zed"); } catch (KeyNotFoundException e) { missing = "thrown"; }
                Console.WriteLine(missing);
                i32[] numbers = [1, 2, 3];
                Console.WriteLine(Array.Any(numbers, n => n > 2) + " " + Array.All(numbers, n => n > 1));
                Thread.Sleep(TimeSpan.FromMilliseconds((i64)1));
                JsonValue json = JsonValue.Parse("{\"a\": 1}");
                Console.WriteLine((json.TryGet("b") == null) + " " + json.Get("a").AsInteger);
            }
            """);
        Check("IndexOf, Contains, Remove; TryGet, Get, Values; Array.Any and All; a TimeSpan wait; JSON's Get and TryGet",
            printed == "1 true true false 2\n30 -1 1\nthrown\ntrue false\ntrue 1\n", printed);
    }

    [Fact]
    public void The_old_words_are_gone()
    {
        var compiled = ProgramRun.Compile("""
            import System.Collections;
            Main()
            {
                Dictionary<str, i32> ages = new Dictionary<str, i32>();
                i32 a = ages.TryGet("x", 0);
                bool b = Array.Exists([1], n => n > 0);
                i32 slots = ages.Slots;
            }
            """);
        string said = ProgramRun.Said(compiled);
        Check("TryGet with a fallback, Exists and a dictionary's slots are not there", !compiled.Success
            && said.Contains("`TryGet` takes 1 argument, not 2") && said.Contains("Exists") && said.Contains("Slots"), said);
    }

    [Fact]
    public void An_infinite_wait_does_not_end_by_itself()
    {
        string printed = ProgramRun.Prints("""
            import System.Threading;
            import System.Threading.Tasks;
            Main()
            {
                ManualResetEvent manual = new ManualResetEvent(false);
                AutoResetEvent auto = new AutoResetEvent(false);
                SemaphoreSlim permits = new SemaphoreSlim(0);
                AtomicI32 step = new AtomicI32(0);
                Thread waiter = new Thread(() =>
                {
                    if (manual.WaitOne(TimeSpan.Infinite)) step.Increment();
                    if (auto.WaitOne(TimeSpan.Infinite)) step.Increment();
                    if (permits.Wait(TimeSpan.Infinite)) step.Increment();
                });
                waiter.Start();
                TimeSpan little = TimeSpan.FromMilliseconds((i64)30);
                Thread.Sleep(little); str seen = "" + step.Load();
                manual.Set(); Thread.Sleep(little); seen = seen + step.Load();
                auto.Set(); Thread.Sleep(little); seen = seen + step.Load();
                permits.Release(1); bool ended = waiter.Join(TimeSpan.Infinite); seen = seen + step.Load();
                Console.WriteLine(seen + " " + ended);
                Task never = Task.Delay(TimeSpan.Infinite);
                Task.Delay(little).Wait();
                Console.WriteLine(never.IsCompleted);
            }
            """);
        Check("events, semaphores and Join wait for what they wait for; Task.Delay(TimeSpan.Infinite) is never done", printed == "0123 true\nfalse\n", printed);
    }
}
