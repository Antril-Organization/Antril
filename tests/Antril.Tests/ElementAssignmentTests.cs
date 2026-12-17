namespace Antril.Tests;

/// <summary>`x[i] op= v` on an object or value with <c>At</c>/<c>SetAt</c> (D3: no more "later phase").</summary>
public sealed class ElementAssignmentTests : CheckedTest
{
    private void Prints(string what, string source, string expected)
    {
        string printed = ProgramRun.Prints(source);
        Check(what, printed == expected.Replace("\r\n", "\n"), printed);
    }

    /// <summary>
    /// `x[i] op= v` on an object (a List, a Dictionary): `x.SetAt(i, x.At(i) op v)`, with the object and the index worked
    /// out once. It was AN2096, "comes in a later phase".
    /// </summary>
    [Fact]
    public void A_compound_assignment_to_an_element_of_an_object() => Prints("x[i] op= v", """
        import System.Collections;
        static class Calls { public: static i32 count = 0; }
        Pick(List<i32> l) : List<i32> { Calls.count++; return l; }
        At(i32 i) : i32 { Calls.count++; return i; }
        Main() : i32
        {
            List<i32> l = new List<i32>();
            l.Add(1);
            l.Add(2);
            l[0] += 5;
            l[1] *= 10;
            Pick(l)[At(1)] -= 3;
            Dictionary<str, i32> d = new Dictionary<str, i32>();
            d["a"] = 1;
            d["a"] += 41;
            Console.WriteLine(l[0]);
            Console.WriteLine(l[1]);
            Console.WriteLine(Calls.count);
            Console.WriteLine(d["a"]);
            return 0;
        }
        """, "6\n17\n2\n42\n");
}
