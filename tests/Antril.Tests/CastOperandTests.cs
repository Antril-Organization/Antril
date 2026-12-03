namespace Antril.Tests;

/// <summary>
/// A cast's operand is computed in its own type and what it gives is converted, in a body as in a constant; a literal
/// takes the cast's type, and an assignment, an argument or a result (no cast) still has its arithmetic in the type it goes to.
/// </summary>
public sealed class CastOperandTests
{
    [Fact]
    public void A_computed_operand_keeps_its_own_type()
    {
        Assert.Equal("""
            -2147483648
            -2
            -2147483648
            144 4294967295 55
            3 3.5
            -2147483648
            -2147483648
            -2147483648
            -2147483648

            """.ReplaceLineEndings("\n"), ProgramRun.Prints("""
            Main()
            {
                i32 a = i32.MaxValue;
                i32 b = 1;
                i32? none = null;
                Console.WriteLine((i64)(a + b));
                Console.WriteLine((i64)(a * 2));
                Console.WriteLine((i64)(-(a + b)));
                u8 c = 200;
                Console.WriteLine((u32)(c + c) + " " + (u32)(i32)(c - c - b) + " " + (i32)~c);
                i32 seven = 7;
                Console.WriteLine((f64)(seven / 2) + " " + (f64)seven / 2);
                Console.WriteLine((i64)(b == 1 ? a + b : 0));
                Console.WriteLine((i64)(b switch { 1 => a + b, _ => 0 }));
                Console.WriteLine((i64)unchecked(a + b));
                Console.WriteLine((i64)(none ?? a + b));
            }
            """));
    }

    [Fact]
    public void A_literal_takes_the_casts_type()
    {
        Assert.Equal("255 3000000000 -9223372036854775808 1.5 200\n", ProgramRun.Prints("""
            Main()
            {
                Console.WriteLine((u8)-1 + " " + (i64)3000000000 + " " + (i64)-9223372036854775808 + " " + (f32)1.5 + " " + (u8)200);
            }
            """));
    }

    [Fact]
    public void Without_a_cast_the_arithmetic_is_in_the_type_it_goes_to()
    {
        Assert.Equal("2147483648\n2147483648\n2147483648\n", ProgramRun.Prints("""
            Take(i64 x) : i64 => x;
            Sum(i32 a, i32 b) : i64 => a + b;
            Main()
            {
                i32 a = i32.MaxValue;
                i32 b = 1;
                i64 x = a + b;
                Console.WriteLine(x);
                Console.WriteLine(Take(a + b));
                Console.WriteLine(Sum(a, b));
            }
            """));
    }

    [Fact]
    public void A_body_and_a_constant_say_the_same()
    {
        Assert.Equal("0 0\n44 44\n3.5 3.5\n", ProgramRun.Prints("""
            class K
            {
                public const f64 Half = (f64)(1 / 2);
                public const u8 Low = (u8)(100 + 200);
                public const f64 Seven = (f64)7 / 2;
            }
            Main()
            {
                Console.WriteLine(K.Half + " " + (f64)(1 / 2));
                Console.WriteLine(K.Low + " " + (u8)(100 + 200));
                Console.WriteLine(K.Seven + " " + (f64)7 / 2);
            }
            """));
    }

    [Theory]
    [InlineData("i64 x = (i64)(2000000000 + 2000000000);")] // i32 literals: their sum does not fit one
    [InlineData("u32 u = 1; i64 x = (i64)(-u);")]           // an unsigned number is not negated, whatever it is cast to
    public void What_the_own_type_cannot_hold_or_do_is_an_error(string body)
    {
        var result = ProgramRun.Compile("Main() { " + body + " }");
        Assert.False(result.Success, "it compiles");
        Assert.NotEmpty(ProgramRun.Said(result));
        Xunit.TestContext.Current.TestOutputHelper?.WriteLine(ProgramRun.Said(result));
    }
}
