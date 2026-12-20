// `derive` functions and `static loop (field …)`: an interface in one library, the types that implement it in a program,
// each given its own copy of the interface's code, made over its fields when compiling.
using Antril.Binding;
using Antril.Syntax;
using Larva.Hir.Encoding;
using Larva.Hir.Linking;
using Larva.Hir.Lowering;
using Larva.Runtime.Vm;

namespace Antril.Tests;

/// <summary>Compile-time code per field: derived members across assemblies, field facts, `static if`, generic calls through the interface, and the diagnostics.</summary>
public sealed class DeriveTests : CheckedTest
{
    private const string Library = """
        import System;

        into namespace Shapes
        {
            public attribute KeyAttribute { }

            public attribute WeightAttribute
            {
                public:
                    i32 Value;
                    new(i32 Value);
            }

            public attribute SkipAttribute { }

            public interface IMeasured<TSelf : IMeasured<TSelf>>
            {
                /// How many fields are measured (not skipped).
                derive static Columns() : i32
                {
                    i32 n = 0;
                    static loop (field F f in TSelf)
                    {
                        static if (!f.Has<SkipAttribute>())
                            n++;
                    }
                    return n;
                }

                /// The fields' names (the key's marked), as one text.
                derive static Names() : str
                {
                    str text = "";
                    static loop (field F f in TSelf)
                    {
                        static if (f.Index > 0)
                            text = text + ",";
                        text = text + nameof(f);
                        static if (f.Has<KeyAttribute>())
                            text = text + "*";
                        static if (f.Nullable)
                            text = text + "?";
                        text = text + ":" + f.TypeName;
                    }
                    return text;
                }

                /// Every integer field times its weight (1 without one).
                derive Weighed() : i64
                {
                    i64 sum = 0;
                    static loop (field F f in TSelf)
                    {
                        static if (f.TypeName == "i32" || f.TypeName == "i64")
                            sum += (i64)this.f * f.Argument<WeightAttribute>(0, 1);
                    }
                    return sum;
                }

                /// A copy made field by field (the class has a constructor without parameters).
                derive Copy() : TSelf
                {
                    TSelf made = new TSelf();
                    static loop (field F f in TSelf)
                        made.f = this.f;
                    return made;
                }

                /// The number of fields.
                derive static Count() : i32
                {
                    i32 count = 0;
                    static loop (field F f in TSelf)
                        count = f.Count;
                    return count;
                }
            }

            /// Through the interface, for any measured type.
            public static class Measure
            {
                public:
                    static Describe<T : IMeasured<T>>(T item) : i64 => T.Columns() * 1000 + item.Weighed();
            }
        }
        """;

    private const string Program = """
        import System;
        import Shapes;

        class Box : IMeasured<Box>
        {
            public:
                [Key] i64 Id;
                [Weight(10)] i32 Width;
                i32 Height;
                str? Label;
                [Skip] bool Dirty;

                new() { }
                new(i64 Id, i32 Width, i32 Height) { this.Id = Id; this.Width = Width; this.Height = Height; }
        }

        class Point : IMeasured<Point>
        {
            public:
                i32 X;
                i32 Y;
                new() { }

                // The type's own: kept instead of the interface's.
                static Count() : i32 => 99;
        }

        Main() : i32
        {
            Box box = new Box(7, 3, 4);
            Box copy = box.Copy();
            i32 r = 0;
            r += Box.Columns() == 4 && Point.Columns() == 2 ? 1 : 0;
            r += Box.Names() == "Id*:i64,Width:i32,Height:i32,Label?:str,Dirty:bool" && Point.Names() == "X:i32,Y:i32" ? 10 : 0;
            r += box.Weighed() == 7 + 30 + 4 ? 100 : 0;
            r += copy.Id == 7 && copy.Width == 3 && copy.Height == 4 && copy != box ? 1000 : 0;
            r += Measure.Describe(box) == 4041 && Measure.Describe(copy) == 4041 ? 10000 : 0;
            r += Box.Count() == 5 && Point.Count() == 99 ? 100000 : 0;
            return r;
        }
        """;

    [Fact]
    public void Derived_members_are_made_per_type_across_assemblies_and_run()
    {
        var core = AntrilCompiler.Compile(Repositories.LibrarySources("System.Core"), "System.Core");
        Check("System.Core compiles", core.Success, string.Join("; ", core.Diagnostics.Take(4)));
        if (!core.Success)
            return;
        byte[] coreBytes = LvaFormat.Write(core.Assembly!);
        var shapes = AntrilCompiler.Compile([new SourceText(Library, "shapes.ant")], [LvaFormat.Read(coreBytes)], "Shapes");
        Check("the library with the interface compiles", shapes.Success, string.Join("\n    ", shapes.Diagnostics.Take(8)));
        if (!shapes.Success)
            return;
        Check("it carries the interface's text for the programs that implement it",
            shapes.Assembly!.LanguageData.Any(d => d.Name.StartsWith(Derive.DataPrefix, StringComparison.Ordinal)));
        byte[] shapesBytes = LvaFormat.Write(shapes.Assembly!);
        var program = AntrilCompiler.Compile([new SourceText(Program, "boxes.ant")], [LvaFormat.Read(coreBytes), LvaFormat.Read(shapesBytes)], "Boxes");
        Check("a program whose types implement it compiles (their copies made over their fields)", program.Success, string.Join("\n    ", program.Diagnostics.Take(8)));
        if (!program.Success)
            return;
        var linked = HirLinker.Link("Boxes", [coreBytes, shapesBytes, LvaFormat.Write(program.Assembly!)]);
        Check("they link", linked.Success, string.Join("; ", linked.Errors.Take(4)));
        if (!linked.Success)
            return;
        var lowered = HirLowerer.Lower(linked.Assembly!, new LoweringOptions { StaticConstructorsFromEntry = true });
        var vm = lowered.Success ? Larva.IR.Compiler.Compile(lowered.Module!) : null;
        Check("they lower and pass the IR checks", vm is { Success: true }, string.Join("; ", lowered.Errors.Take(4)) + string.Join("; ", vm?.TypeErrors.Take(4) ?? []));
        if (vm is not { Success: true })
            return;
        object? result;
        try
        {
            result = new Interpreter(vm.Il!).Run(lowered.FunctionName(linked.Assembly!.EntryPoint!.Value));
        }
        catch (Exception e)
        {
            result = e.Message;
        }
        Check("Main() = 111111: counts with a skip, names and facts, weights from attributes, a copy, generic calls through the interface, the type's own member kept",
            Equals(result, 111111L) || Equals(result, 111111), $"{result}");
    }

    /// <summary>A variable the library's loop declares, of a type the field's type cannot be given to: told at the field too.</summary>
    [Fact]
    public void A_type_written_in_a_library_s_loop_is_wrong_at_the_field()
    {
        const string library = """
            into namespace Cells
            {
                public value Cell<T : unmanaged> { public: T Item; }
                public interface ICells<TSelf>
                {
                    derive Fill() { static loop (field F f in TSelf) { Cell<F> cell; cell.Item = this.f; } }
                }
            }
            """;
        var cells = AntrilCompiler.Compile([new SourceText(library, "cells.ant")], [CoreLibrary.Read()], "Cells");
        Assert.True(cells.Success, string.Join("\n", cells.Diagnostics));
        var program = AntrilCompiler.Compile([new SourceText("import Cells;\nclass Plain { }\nclass Holds : ICells<Holds> { public: i32 N; Plain P = new Plain(); }\nMain() { }\n", "holds.ant")],
            [CoreLibrary.Read(), LvaFormat.Read(LvaFormat.Write(cells.Assembly!))], "Holds");
        var wrong = program.Diagnostics.Where(d => d.Code == "AN2102").ToList();
        Assert.True(wrong.Count == 1 && wrong[0].Source.Path.EndsWith("holds.ant") && wrong[0].Message.StartsWith("the field `P`: "), string.Join("\n", program.Diagnostics));
    }

    /// <summary>`T?` of a `class` T: an optional handle, the same value as the nullable of the class T stands for.</summary>
    [Fact]
    public void A_class_type_parameter_s_nullable_is_the_class_s_nullable()
    {
        const string source = """
            import System;

            class Box { public: i32 N; new(i32 N); }

            final class Holder<T : class>
            {
                T item;
                public:
                    new(T item) { this.item = item; }
                    Find(bool here) : T?
                    {
                        T? found = null;
                        if (here)
                            found = item;
                        return found;
                    }
                    Or(T? maybe) : T => maybe ?? item;
            }

            Main() : i32
            {
                Holder<Box> h = new Holder<Box>(new Box(7));
                i32 r = 0;
                Box? some = h.Find(true);
                if (some is Box b)
                    r += b.N == 7 ? 1 : 0;
                r += h.Find(false) == null ? 10 : 0;
                r += (h.Find(false) ?? new Box(3)).N == 3 ? 100 : 0;
                r += h.Or(null).N == 7 && h.Or(new Box(5)).N == 5 ? 1000 : 0;
                return r;
            }
            """;
        var core = AntrilCompiler.Compile(Repositories.LibrarySources("System.Core"), "System.Core");
        byte[] coreBytes = core.Success ? LvaFormat.Write(core.Assembly!) : [];
        var program = core.Success ? AntrilCompiler.Compile([new SourceText(source, "holder.ant")], [LvaFormat.Read(coreBytes)], "Holder") : core;
        Check("it compiles", program.Success, string.Join("\n    ", program.Diagnostics.Take(6)));
        if (!program.Success)
            return;
        var linked = HirLinker.Link("Holder", [coreBytes, LvaFormat.Write(program.Assembly!)]);
        var lowered = HirLowerer.Lower(linked.Assembly!, new LoweringOptions { StaticConstructorsFromEntry = true });
        var vm = lowered.Success ? Larva.IR.Compiler.Compile(lowered.Module!) : null;
        Check("it lowers and passes the IR checks", vm is { Success: true }, string.Join("; ", lowered.Errors.Take(4)) + string.Join("; ", vm?.TypeErrors.Take(4) ?? []));
        if (vm is not { Success: true })
            return;
        object? result = new Interpreter(vm.Il!).Run(lowered.FunctionName(linked.Assembly!.EntryPoint!.Value));
        Check("Main() = 1111: a found value, none, `??` on it, a nullable argument", Equals(result, 1111L) || Equals(result, 1111), $"{result}");
    }

    [Fact]
    public void Wrong_derive_code_gets_its_diagnostics()
    {
        (string Source, string Code, string What)[] wrong =
        [
            ("public interface I<TSelf : I<TSelf>> { derive static N() : i32 { i32 n = 0; static loop (field F f in TSelf) n++; return n; } } public class A : I<A> { public: i32 x; }",
                "", "a derive function and a type that gets it"),
            ("public interface I<T> { derive static N() : i32 { i32 n = 0; static loop (field F f in T) n++; return n; } } public class A : I<i32> { public: i32 x; }",
                "AN1423", "a field loop over a type parameter that is not the implementing type"),
            ("F() : i32 { i32 n = 0; static loop (field F f in T) n++; return n; }", "AN1423", "a field loop outside a derive function"),
            ("public interface I<TSelf : I<TSelf>> { derive static N(i32 k) : i32 { static if (k > 0) return 1; return 0; } } public class A : I<A> { }",
                "AN1424", "a static if on something not known when the copy is made"),
            ("F() : i32 { static if (true) return 1; return 0; }", "AN1424", "a static if outside a derive function"),
            ("public class A { public: derive N() : i32 => 1; }", "AN1425", "derive outside an interface"),
            ("public interface I<TSelf : I<TSelf>> { derive N() : i32; } public class A : I<A> { }", "AN1425", "a derive function without a body"),
        ];
        var core = AntrilCompiler.Compile(Repositories.LibrarySources("System.Core"), "System.Core");
        if (!core.Success)
        {
            Check("System.Core compiles", false, string.Join("; ", core.Diagnostics.Take(4)));
            return;
        }
        var reference = LvaFormat.Read(LvaFormat.Write(core.Assembly!));
        foreach (var (source, code, what) in wrong)
        {
            var result = AntrilCompiler.Compile([new SourceText(source, "wrong.ant")], [reference], "Wrong");
            var codes = result.Diagnostics.Where(d => d.IsError).Select(d => d.Code).ToList();
            Check($"{what}: {(code.Length == 0 ? "no error" : code)}", code.Length == 0 ? codes.Count == 0 : codes.Contains(code), string.Join("; ", result.Diagnostics.Take(4)));
        }
    }

    [Fact]
    public void A_field_loop_inside_another_has_its_own_names_even_when_they_are_the_same()
    {
        string printed = ProgramRun.Prints("""
            interface INamed<TSelf>
            {
                derive Pairs() : str
                {
                    str all = "";
                    static loop (field F f in TSelf)
                    {
                        all = all + nameof(f) + ":" + f.TypeName + "[";
                        static loop (field F f in TSelf)
                        {
                            F copy = this.f;
                            all = all + nameof(f) + "=" + copy + " ";
                        }
                        static loop (field G g in TSelf)
                            all = all + nameof(f) + nameof(g) + " ";
                        all = all + "]";
                    }
                    return all;
                }
                derive Cleared() : TSelf
                {
                    TSelf made = this;
                    static loop (field F f in TSelf)
                    {
                        static loop (field F f in TSelf)
                            made = made with { f = default(F) };
                    }
                    return made;
                }
            }
            record class Pair : INamed<Pair> { public: i32 A; bool B; new(i32 A, bool B); }
            Main()
            {
                Pair pair = new Pair(7, true);
                Console.WriteLine(pair.Pairs());
                Console.WriteLine(pair.Cleared().Pairs());
            }
            """);
        Assert.True("A:i32[A=7 B=true AA AB ]B:bool[A=7 B=true BA BB ]\nA:i32[A=0 B=false AA AB ]B:bool[A=0 B=false BA BB ]\n" == printed, printed);
    }

    /// <summary>
    /// A tree rebuilt with some nodes replaced, written once: each node's copy goes over its own fields (nodes, lists of them
    /// and the rest) and makes a new node only when one changed, with <c>made with { f = … }</c>.
    /// </summary>
    [Fact]
    public void A_tree_of_records_is_rewritten_by_one_derived_member()
    {
        string printed = ProgramRun.Prints("""
            import System.Collections;

            /// What a node of a syntax tree does with what it holds: written once, made for each node over its own fields.
            interface IHolds<TSelf : IHolds<TSelf>>
            {
                derive Held(Rewriting on) : Node
                {
                    TSelf made = this;
                    bool changed = false;
                    static loop (field F f in TSelf)
                    {
                        static if (f.Name != "At")
                        {
                            F now = on.Of(this.f);
                            if (on.Last)
                            {
                                made = made with { f = now };
                                changed = true;
                            }
                        }
                    }
                    on.Last = changed;
                    return made;
                }
            }

            /// What replaces the nodes of a tree: `Map` gives a node's replacement, or null to keep it and go into it.
            class Rewriting
            {
                public:
                    func<Node> : Node? Map;
                    /// Whether the last `Of` changed what it was given.
                    bool Last;
                    new(func<Node> : Node? Map);

                    One(Node node) : Node
                    {
                        Node? other = Map(node);
                        if (other is Node replaced)
                        {
                            Last = true;
                            return replaced;
                        }
                        return node.Held(this);
                    }

                    Of<T>(T value) : T
                    {
                        Last = false;
                        if ((any?)value is Node node)
                        {
                            Node now = One(node);
                            return Last ? (T)(any)now : value;
                        }
                        return value;
                    }

                    Of<T>(T[] values) : T[]
                    {
                        bool changed = false;
                        T[] made = values;
                        loop (i32 i = 0..values.Length)
                        {
                            T now = Of(values[i]);
                            if (!Last)
                                continue;
                            if (!changed)
                                made = Array.ConvertAll(values, v => v);
                            changed = true;
                            made[i] = now;
                        }
                        Last = changed;
                        return made;
                    }
            }

            interface Node { ToString() : str; Held(Rewriting on) : Node; Hash() : u64; }
            record class Number : Node, IHolds<Number> { public: i32 At; i32 Value; new(i32 At, i32 Value); }
            record class Name : Node, IHolds<Name> { public: i32 At; str Text; new(i32 At, str Text); }
            record class Add : Node, IHolds<Add> { public: i32 At; Node Left; Name Right; new(i32 At, Node Left, Name Right); }
            record class Call : Node, IHolds<Call> { public: i32 At; Name Target; Node[] Arguments; Node? Last; new(i32 At, Name Target, Node[] Arguments, Node? Last); }

            Main()
            {
                Node tree = new Call(0, new Name(1, "f"), [new Number(2, 7), new Add(3, new Number(4, 5), new Name(5, "x"))], null);
                Rewriting rename = new Rewriting(n => n is Name name && name.Text == "x" ? new Name(name.At, "y") : null);
                Node made = rename.One(tree);
                Console.WriteLine(made);
                Console.WriteLine(rename.Last);
                Rewriting none = new Rewriting(n => null);
                none.One(tree);
                Console.WriteLine(none.Last);
                i32 count = 0;
                Rewriting counting = new Rewriting(n => { count++; return null; });
                counting.One(tree);
                Console.WriteLine(count);
            }
            """);
        Check("one name replaced inside a list, nothing changed, and every node seen", printed ==
            "Call { At = 0, Target = Name { At = 1, Text = f }, Arguments = [Number { At = 2, Value = 7 }, Add { At = 3, Left = Number { At = 4, Value = 5 }, Right = Name { At = 5, Text = y } }], Last = null }\ntrue\nfalse\n6\n", printed);
    }
}
