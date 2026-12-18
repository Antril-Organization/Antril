namespace Antril.Tests;

/// <summary>
/// D5 and D7: the collections are IIterable (and lists and dictionaries IMutableIndexable); `Where`, `Select`, `Take`…
/// are lazy extensions of IIterable written once with `yield`, and `ToList()`/`ToArray()` materialize.
/// </summary>
public sealed class SequenceTests : CheckedTest
{
    [Fact]
    public void Sequences_are_lazy_and_written_once_for_every_collection()
    {
        string printed = ProgramRun.Prints("""
            import System.Collections;
            Main()
            {
                List<i32> numbers = new List<i32>();
                loop (i32 i = 1..7)
                    numbers.Add(i);
                i32 asked = 0;
                // Lazy: First stops at the first match, so the predicate runs for 1, 2 and 3 only.
                i32 first = numbers.Where(n => { asked++; return n > 2; }).First();
                Console.WriteLine(first + " " + asked);
                List<str> words = numbers.Where(n => n % 2 == 0).Select(n => "#" + n).ToList();
                Console.WriteLine(words.Count + " " + words[0] + " " + words[2]);
                Console.WriteLine(numbers.Skip(1).Take(3).Aggregate(0, (sum, n) => sum + n));
                Console.WriteLine(numbers.TakeWhile(n => n < 4).Count() + " " + numbers.SkipWhile(n => n < 4).Count() + " " + numbers.Count(n => n > 4));
                Console.WriteLine(numbers.Any() + " " + numbers.Any(n => n > 5) + " " + numbers.All(n => n > 0));
                HashSet<str> set = new HashSet<str>();
                set.Add("a"); set.Add("bb");
                Console.WriteLine(set.Select(s => s.Length).Aggregate(0, (sum, n) => sum + n));
                Dictionary<str, i32> ages = new Dictionary<str, i32>();
                ages["ana"] = 30; ages["bo"] = 12;
                Console.WriteLine(ages.Where(p => p.Value > 18).First().Key);
                Console.WriteLine("hello".Where(c => c != 'l').ToArray().Length);
                i32[] joined = numbers.Take(2).Concat(numbers.Skip(5)).ToArray();
                Console.WriteLine(joined.Length + " " + joined[2]);
                List<List<i32>> nested = new List<List<i32>>();
                nested.Add(numbers.Take(2).ToList());
                nested.Add(numbers.Skip(5).ToList());
                Console.WriteLine(nested.SelectMany(l => l).Count());
            }
            """);
        Check("each sequence method, on a list, a set, a dictionary and a string", printed == "3 3\n3 #2 #6\n9\n3 3 2\ntrue true true\n3\nana\n3\n3 6\n3\n", printed);
    }

    [Fact]
    public void Collections_are_iterable_and_indexable_through_their_interfaces()
    {
        string printed = ProgramRun.Prints("""
            import System.Collections;
            Sum(IIterable<i32> values) : i32 { i32 total = 0; loop (i32 v in values) total += v; return total; }
            Bump(IMutableIndexable<i32, i32> at) { at.SetAt(0, at.At(0) + 100); }
            Main()
            {
                List<i32> list = new List<i32>();
                list.Add(1); list.Add(2); list.Add(3);
                Bump(list);
                LinkedList<i32> linked = new LinkedList<i32>();
                linked.AddLast(4); linked.AddLast(5);
                SortedSet<i32> sorted = new SortedSet<i32>();
                sorted.Add(9); sorted.Add(7);
                Console.WriteLine(Sum(list) + " " + Sum(linked) + " " + Sum(sorted) + " " + Sum(list.Where(n => n < 100)));
            }
            """);
        Check("a list, a linked list, a sorted set and an iterator as IIterable; a list as IMutableIndexable", printed == "106 9 16 5\n", printed);
    }
}
