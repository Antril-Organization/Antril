namespace Antril.Tests;

/// <summary>
/// Constants worked out when compiling (every operator on every kind of constant, by name from a type, an enclosing type,
/// a namespace, an import and an alias), and the constraint words of type parameters (value, copy, managed, unmanaged,
/// plain, new(), enum, bitflag enum, uint, fixed(N)) met and not met: what the program prints, and the one diagnostic of
/// each mistake.
/// </summary>
public sealed class ConstantAndConstraintTests : CheckedTest
{
    private void Prints(string what, string source, string expected)
    {
        string printed = ProgramRun.Prints(source);
        Check(what, printed == expected.Replace("\r\n", "\n"), printed);
    }

    /// <summary>One mistake: its code and the words of its message, and no other diagnostic.</summary>
    private void Refused(string what, string source, string code, params string[] says)
    {
        var result = ProgramRun.Compile(source);
        string all = ProgramRun.Said(result);
        Check($"{code}: {what}", !result.Success && result.Diagnostics.Count == 1 && result.Diagnostics[0].Code == code
            && says.All(w => all.Contains(w, StringComparison.Ordinal)), all);
    }

    [Fact]
    public void A_string_to_enum_cast_that_cannot_be_evaluated_reports_a_constant_error() =>
        Refused("a string-to-enum constant cast", "enum Word { Hello } const Word W = (Word)\"missing\";", "AN1091", "`W`");

    [Fact]
    public void Constants_of_every_kind_are_worked_out_when_compiling() => Prints("every operator on constants", """
        public enum Color { Red = 1, Green = 2, Blue = 4 }
        public bitflag enum Bits { A = 1, B = 2, C = 4 }
        const i32 Base = 12;
        const i32 Neg = -Base;
        const i32 Comp = ~Base;
        const bool No = !true;
        const i32 Rem = Base % 5;
        const i32 Ands = (Base & 10) | (Base ^ 3);
        const i32 Shl = Base << 2;
        const i32 Shr = Base >> 2;
        const f64 Fl = 3;
        const f64 FlNeg = -2.5;
        const f64 FlOps = (1.5 * 2.0 - 0.5) / 2.0 + 7.0 % 2.0;
        const f32 Small = 1.5f32;
        const f64 Widened = Small;
        const bool Cmp1 = Base == 12;
        const bool Cmp2 = Base != 12;
        const bool Cmp3 = Base < 3;
        const bool Cmp4 = Base <= 12;
        const bool Cmp5 = Base > 3;
        const bool Cmp6 = Base >= 13;
        const bool FCmp = Fl < 3.5;
        const bool SCmp = "a" == "a";
        const bool BCmp = true == No;
        const bool ECmp = Color.Red == Color.Green;
        const bool Ors = Cmp1 || Cmp2;
        const bool Ands2 = Cmp1 && Cmp2;
        const str Name = nameof(Base);
        const str Joined = "x" + "y";
        const str? Maybe = null;
        const str Pick = Maybe ?? "fallback";
        const u16 Ch = 'A';
        const i32 Chi = 'B';
        const Bits Both = Bits.A | Bits.C;
        const Bits Xor = Bits.A ^ Bits.C;
        const Bits Neither = Bits.A & Bits.B;
        const Color Cast = (Color)2;
        const i32 FromEnum = (i32)Color.Blue;
        const i8 Wrapped = (i8)200;
        const i32 Trunc = (i32)3.75;
        const f32 Narrow = (f32)2.5;
        const i64 Mixed = Base + 10000000000;
        const f64 MixedF = Base + 0.5;
        const i32 Cond = Cmp1 ? -1 : 1;
        const i32 CondOf = (Cmp2 ? 5 : 6) + 0;
        const bool NotOf = !Cmp2;
        const i32 NegOf = -(Base + 1);
        Main() : i32
        {
            Console.WriteLine($"{Neg} {Comp} {No} {Rem} {Ands} {Shl} {Shr}");
            Console.WriteLine($"{Fl} {FlNeg} {FlOps} {Widened}");
            Console.WriteLine($"{Cmp1} {Cmp2} {Cmp3} {Cmp4} {Cmp5} {Cmp6} {FCmp} {SCmp} {BCmp} {ECmp} {Ors} {Ands2}");
            Console.WriteLine($"{Name} {Joined} {Pick} {Ch} {Chi} {(i32)Both} {(i32)Xor} {(i32)Neither} {(i32)Cast} {FromEnum} {Wrapped} {Trunc} {Narrow}");
            Console.WriteLine($"{Mixed} {MixedF} {Cond} {CondOf} {NotOf} {NegOf}");
            return 0;
        }
        """, """
        -12 -13 false 2 15 48 3
        3 -2.5 2.25 1.5
        true false false true true false true true false false true false
        Base xy fallback 65 66 5 5 0 2 4 -56 3 2.5
        10000000012 12.5 -1 6 true -13

        """);

    [Fact]
    public void Constants_of_floats_of_every_width() => Prints("floats", """
        const f32 A = 1.5f32 + 2;
        const f32 B = -A;
        const f16 H = 1.5f16;
        const f128 Q = 2.0f128 * 3.0f128;
        const bool Lt = 1.5 < 2.5;
        const f64 Wide = A + 1.0;
        const i32 FromF = (i32)-2.5;
        const u8 Bt = (u8)300;
        const f64 Ci = (f64)3;
        Main() : i32 { Console.WriteLine($"{A} {B} {Lt} {Wide} {FromF} {Bt} {Ci} {(f64)H} {(f64)Q}"); return 0; }
        """, "3.5 -3.5 true 4.5 -2 44 3 1.5 6\n");

    [Fact]
    public void Constants_compared_and_cast_across_types() => Prints("comparisons in the wider type, casts of every kind", """
        public enum Color { Red = 1, Green = 2, Blue = 4 }
        const i32 Base = 12;
        const bool Cx = Base < 10000000000;
        const bool Cf = Base < 12.5;
        const i64 Cast2 = (i64)(Base + 1);
        const i32 FromChar = (i32)'c';
        const bool B3 = (bool)true;
        const u8 E8 = (u8)Color.Blue;
        const Color C2 = (Color)Color.Red;
        const i64 Neg2 = (i64)-Base;
        const i64 Cond2 = (i64)(Base > 1 ? 1 : 2);
        const f64 FF = (f64)1.5f32;
        const f32 FD = (f32)(1.0 + 2.0);
        Main() : i32 { Console.WriteLine($"{Cx} {Cf} {Cast2} {FromChar} {B3} {E8} {(i32)C2} {Neg2} {Cond2} {FF} {FD}"); return 0; }
        """, "true true 13 99 true 4 1 -12 1 1.5 3\n");

    [Fact]
    public void A_constant_of_a_nullable_type_with_a_value() => Prints("nullable constants", """
        const str? S = "a";
        const i32? N = 4;
        Main() : i32 { str? s = S; i32? n = N; Console.WriteLine((s ?? "none") + " " + (n ?? 0)); return 0; }
        """, "a 4\n");

    [Fact]
    public void A_comparison_with_NaN_is_a_constant() => Prints("NaN compared", """
        const bool B = (0.0 / 0.0) == 1.0;
        const bool C = (0.0 / 0.0) != 1.0;
        Main() : i32 { Console.WriteLine($"{B} {C}"); return 0; }
        """, "false true\n");

    [Fact]
    public void A_constant_with_an_operator_its_operands_lack_names_that_mistake()
    {
        Refused("a string compared with a number", "const bool X = \"a\" == 1;", "AN2080", "have no type in common");
        Refused("`&` on floats", "const f64 X = 1.0 & 2.0;", "AN2078", "`&`", "`f64`");
        Refused("a float cast to an enum", "public enum Color { Red = 1 } const Color C = (Color)2.5;", "AN2084", "`Color`");
    }

    [Fact]
    public void Constants_are_found_by_name_wherever_they_are_declared()
    {
        Prints("an enum's members from the ones before them", """
            public enum E { A = 1, B = A + 2, C = B * 2, D = ~A & 7, F = C - B, G = C / 2 + C % 4, H = A << 3, I = H >> 1, J = A ^ 3 }
            Main() : i32 { Console.WriteLine($"{(i32)E.C} {(i32)E.D} {(i32)E.F} {(i32)E.G} {(i32)E.H} {(i32)E.I} {(i32)E.J}"); return 0; }
            """, "6 6 3 5 8 4 2\n");
        Prints("a namespace's, by its path, its parent's, an import's and a type's", """
            import App.Util;
            into namespace App.Util { const i32 Limit = 7; public class Holder { public: const i32 Inner = 3; } }
            into namespace App { const i32 Twice = Util.Limit * 2; public class K { public: const i32 Z = Holder2.Q; } public class Holder2 { public: const i32 Q = 9; } }
            const i32 X = App.Util.Limit + Limit + App.Twice + Holder.Inner + App.K.Z;
            Main() : i32 { Console.WriteLine(X); return 0; }
            """, "40\n");
        Prints("an enclosing type's and a base class's", """
            public class Outer { public: const i32 A = 5; public class Inner { public: const i32 B = A + 1; } }
            public class Derived : Outer { public: const i32 C = A * 3; }
            Main() : i32 { Console.WriteLine(Outer.Inner.B + Derived.C); return 0; }
            """, "21\n");
        Prints("one taken by another name and one through a namespace's alias", """
            import Limit from App.Util as Max;
            import App.Util as U;
            into namespace App.Util { const i32 Limit = 7; }
            const i32 X = Max + U.Limit;
            Main() : i32 { Console.WriteLine(X); return 0; }
            """, "14\n");
        Prints("a value made of constants, `?:`, `-` and `~` on them", """
            public value P { public: i32 x; new(i32 x) { this.x = x; } }
            const i32 K = 4;
            const P Made = new P(K > 2 ? -K : ~K);
            const P Made2 = new P(Color.Red == Color.Red ? 1 : 0);
            public enum Color { Red, Green }
            Main() : i32 { Console.WriteLine(Made.x + Made2.x); return 0; }
            """, "-3\n");
    }

    [Fact]
    public void A_constant_that_cannot_be_is_one_diagnostic()
    {
        Refused("a sum that does not fit", "const i8 Big = 100 + 100;", "AN1092", "`100 + 100` is 200", "i8");
        Refused("two constants that need each other", "const i32 A = B; const i32 B = A;", "AN1090", "`A`", "cycle");
        Refused("a call", "F() : i32 => 3; const i32 A = F();", "AN1091", "`A`", "not known when compiling");
        Refused("a value made by a call", "public value P { public: i32 x; new(i32 x) { this.x = x; } } F() : i32 => 3; const P Made = new P(F());", "AN1089", "made of constants");
        Refused("NaN to an integer", "const f64 N = 0.0 / 0.0; const i32 I = (i32)N;", "AN1091", "`I`");
    }

    [Fact]
    public void A_constant_division_by_zero_says_so() =>
        Refused("a division by zero", "const i32 D = 1 / 0;", "AN1091", "zero");

    [Fact]
    public void A_constant_shift_wider_than_its_type_says_so() =>
        Refused("a shift by more bits than the type has", "const i32 S = 1 << 40;", "AN1091", "40", "bits");

    [Fact]
    public void Constraint_words_are_met_by_the_kinds_they_name() => Prints("every word met", """
        public enum Color { Red, Green }
        public bitflag enum Bits { A = 1, B = 2 }
        public value Pair { public: i32 a; i64 b; }
        public class Thing { public: new() { } }
        Val<T : value>(T x) : str => "value";
        Cop<T : copy>(T x) : str => "copy";
        Man<T : managed>(T x) : str => "managed";
        Unm<T : unmanaged>(T x) : str => "unmanaged";
        Pla<T : plain>(T x) : str => "plain";
        Mk<T : new()>() : T => new T();
        En<T : enum>(T x) : str => "enum";
        Bf<T : bitflag enum>(T x) : str => "bitflag";
        Ui<T : uint>(T x) : T => x;
        Sz<T : fixed(12)>(T x) : str => "fixed 12";
        Sz8<T : fixed(8)>(T x) : str => "fixed 8";
        Sz4<T : fixed(4)>(T x) : str => "fixed 4";
        Sz1<T : fixed(1)>(T x) : str => "fixed 1";
        Fwd<T : value>(T x) : str => Val(x);
        FwdE<T : bitflag enum>(T x) : str => En(x);
        FwdU<T : unmanaged>(T x) : str => Cop(x) + Pla(x);
        FwdN<T : new()>() : T => Mk<T>();
        FwdC<T : Thing>(T x) : str => Man(x) + Cop(x);
        FwdL<T : [i32, i64]>(T x) : str => Unm(x);
        FwdF<T : fixed(8)>(T x) : str => Sz8(x);
        Main() : i32
        {
            Console.WriteLine(Val(1) + Val(Color.Red) + Val(new Pair()));
            Console.WriteLine(Cop("s") + Cop(new Thing()) + Man(new Thing()) + Man("s"));
            Console.WriteLine(Unm(new Pair()) + Pla(1.5) + Unm(Color.Green));
            Thing t = Mk<Thing>();
            Pair p = Mk<Pair>();
            Console.WriteLine(En(Color.Red) + En(Bits.A) + Bf(Bits.B));
            Console.WriteLine(Ui(7u32));
            Console.WriteLine(Sz(new Pair()) + Sz8(new Thing()) + Sz4(Color.Red) + Sz1(true) + Sz8("s"));
            Console.WriteLine(Fwd(3) + FwdE(Bits.A) + FwdU(2) + FwdC(new Thing()) + FwdL(5) + FwdF(1i64));
            Thing made = FwdN<Thing>();
            return 0;
        }
        """, """
        valuevaluevalue
        copycopymanagedmanaged
        unmanagedplainunmanaged
        enumenumbitflag
        7
        fixed 12fixed 8fixed 4fixed 1fixed 8
        valueenumcopyplainmanagedcopyunmanagedfixed 8

        """);

    [Fact]
    public void A_type_argument_that_does_not_meet_its_constraint_is_named()
    {
        Refused("a class is not a value", "public class Thing { } Val<T : value>(T x) : i32 => 1; F() : i32 => Val(new Thing());", "AN2102", "`Thing` is not `value`");
        Refused("an interface is not a value", "public interface I { } Val<T : value>(T x) : i32 => 1; G(I i) : i32 => Val(i);", "AN2102", "`I` is not `value`");
        Refused("a function pointer is not a value", "Val<T : value>(T x) : i32 => 1; H(i32 a) : i32 => a; G() : i32 => Val(&H);", "AN2102", "is not `value`");
        Refused("a value holding a string is not unmanaged", "public value Held { public: str s; } Unm<T : unmanaged>(T x) : i32 => 1; F() : i32 => Unm(new Held());", "AN2102", "`Held` is not `unmanaged`");
        Refused("an array is not copied freely", "Cop<T : copy>(T x) : i32 => 1; F() : i32 => Cop(new i32[3]);", "AN2102", "`i32[]` is not `copy`");
        Refused("a number is not managed", "Man<T : managed>(T x) : i32 => 1; F() : i32 => Man(3);", "AN2102", "`i32` is not `managed`");
        Refused("a plain parameter is not managed", "Man<T : managed>(T x) : i32 => 1; G<T : plain>(T x) : i32 => Man(x);", "AN2102", "`T` is not `managed`");
        Refused("a class with a private constructor is not new()", "public class Shut { private: new() { } } Mk<T : new()>() : i32 => 1; F() : i32 => Mk<Shut>();", "AN2102", "`Shut` is not `new()`");
        Refused("a base class is not new()", "public base class Abs { } Mk<T : new()>() : i32 => 1; F() : i32 => Mk<Abs>();", "AN2102", "`Abs` is not `new()`");
        Refused("a value whose constructor takes arguments is not new()", "public value V { public: i32 x; new(i32 x) { this.x = x; } } Mk<T : new()>() : i32 => 1; F() : i32 => Mk<V>();", "AN2102", "`V` is not `new()`");
        Refused("a number is not an enum", "En<T : enum>(T x) : i32 => 1; F() : i32 => En(3);", "AN2102", "`i32` is not `enum`");
        Refused("an enum is not a bitflag enum", "public enum Color { Red } Bf<T : bitflag enum>(T x) : i32 => 1; F() : i32 => Bf(Color.Red);", "AN2102", "`Color` is not `bitflag enum`");
        Refused("an enum parameter is not a bitflag enum", "Bf<T : bitflag enum>(T x) : i32 => 1; G<T : enum>(T x) : i32 => Bf(x);", "AN2102", "`T` is not `bitflag enum`");
        Refused("a value holding a string in a declared type", "public value Held { public: str s; } public class Box<T : unmanaged> { } G(Box<Held> b) : i32 => 1;", "AN2102", "`Held` is not `unmanaged`");
        Refused("a signed number is not uint", "Ui<T : uint>(T x) : T => x; G() : i32 => Ui(-1);", "AN2101", "`i32` is not one of u8");
        Refused("a number of another size", "Sz<T : fixed(8)>(T x) : i32 => 1; F() : i32 => Sz(1i32);", "AN2126", "`i32` is 4 bytes, not 8");
        Refused("a parameter of no fixed size", "Sz<T : fixed(8)>(T x) : i32 => 1; G<T>(T x) : i32 => Sz(x);", "AN2126", "not of a fixed size");
        Refused("a value is the sum of its fields", "public value R { public: R* next; i16 a; } Sz<T : fixed(8)>(T x) : i32 => 1; F() : i32 => Sz(new R());", "AN2126", "`R` is 10 bytes");
    }

    [Fact]
    public void A_type_parameter_outside_a_list_is_named() =>
        Refused("a parameter with more numbers than the list", "public class Box<T : [i32, i64]> { } public class Use<U : [i32, i16]> { public: Box<U>? b; }", "AN2101", "`U` is not one of i32, i64");
}
