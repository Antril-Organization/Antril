// JSON: numbers with all their digits, values asked for without throwing, indented text, and types to and from it (IJson).

namespace Antril.Tests;

/// <summary><c>JsonValue</c>'s exact numbers and <c>IJson</c>'s members made per type, on each back end.</summary>
public sealed class JsonTests : CheckedTest
{
    private static readonly Dictionary<string, string> NoExtras = [];

    private readonly string root = TestEnvironment.TempFolder("json");

    public override void Dispose()
    {
        if (Directory.Exists(root))
            Directory.Delete(root, true);
        base.Dispose();
    }

    private (int Code, string Text) Build(string source, params string[] options)
    {
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "json.ant"), source);
        return LarvaCommand.RunAsGiven(NoExtras, root, ["build", .. options, "-o", Path.Combine(root, Platform.Exe("json")), Path.Combine(root, "json.ant")]);
    }

    private void Prints(string what, string source, string expected)
    {
        foreach (string backend in OperatingSystem.IsWindows() ? (string[])["x64", "llvm"] : ["llvm"])
        {
            var (code, text) = Build(source, "--backend", backend);
            string shown = code == 0 ? LarvaCommand.Execute(Path.Combine(root, Platform.Exe("json"))).ReplaceLineEndings("\n") : text;
            Check($"{what} ({backend})", shown == expected.ReplaceLineEndings("\n") + "\n", shown);
        }
    }

    [Fact]
    public void Numbers_keep_their_digits() => Prints("exact numbers", """
        import System;
        import System.Text;

        Show(str text)
        {
        	JsonValue v = JsonValue.Parse(text);
        	str whole = v.TryAsInteger is i64 n ? n.ToString() : "-";
        	str positive = v.TryAsUnsigned is u64 u ? u.ToString() : "-";
        	Console.WriteLine($"{v} {whole} {positive}");
        }
        Main()
        {
        	loop (str text in ["9223372036854775807", "9223372036854775808", "18446744073709551615", "18446744073709551616", "-9223372036854775808", "-1",
        		"1.50", "1.0", "25e2", "1e19", "9223372036854775808.0", "1844674407370955161.5e1", "2e19", "-1e19", "1e400", "0.1000000000000000055511151231257827", "123456789012345678901234567890"])
        		Show(text);
        	Console.WriteLine(JsonValue.Of(18446744073709551615u64).ToString() + " " + JsonValue.Parse("1.50").NumberText + " " + JsonValue.Parse("1.50").AsNumber);
        	JsonValue text = JsonValue.Of("a");
        	Console.WriteLine((text.TryAsNumber == null) + " " + (text.TryAsInteger == null) + " " + (text.TryAsBool == null) + " " + (text.TryAsString ?? "") + " " + (JsonValue.Null().TryAsString == null));
        	try { i64 n = JsonValue.Parse("1.5").AsInteger; Console.WriteLine(n); }
        	catch (FormatException e) { Console.WriteLine(e.Message); }
        	Console.WriteLine(JsonValue.Parse("{\"a\":[1,{\"b\":[]}],\"c\":{}}").ToString(2));
        }
        """, """
        9223372036854775807 9223372036854775807 9223372036854775807
        9223372036854775808 - 9223372036854775808
        18446744073709551615 - 18446744073709551615
        18446744073709551616 - -
        -9223372036854775808 -9223372036854775808 -
        -1 -1 -
        1.50 - -
        1 1 1
        2500 2500 2500
        1e19 - 10000000000000000000
        9223372036854775808.0 - 9223372036854775808
        1844674407370955161.5e1 - 18446744073709551615
        2e19 - -
        -1e19 - -
        1e400 - -
        0.1000000000000000055511151231257827 - -
        123456789012345678901234567890 - -
        18446744073709551615 1.50 1.5
        true true true a true
        the JSON number is not an integer of an i64
        {
          "a": [
            1,
            {
              "b": []
            }
          ],
          "c": {}
        }
        """);

    [Fact]
    public void Types_go_to_JSON_and_back() => Prints("types", """
        import System;
        import System.Collections;
        import System.Text;

        class Address : IJson<Address>
        {
        	public:
        		str Street = "";
        		[JsonName("zip")] i32? Zip;
        }
        value Point : IJson<Point> { public: i32 X; i32 Y; }
        class User : IJson<User>
        {
        	public:
        		[JsonName("id")] u64 Id;
        		str Name = "";
        		bool Active;
        		f64 Score;
        		u8 Level = 3;
        		str? Note;
        		List<str> Tags = new List<str>();
        		List<Address> Homes = new List<Address>();
        		Address? Work;
        		Point At;
        		i32[] Codes = [];
        		Dictionary<str, f64> Rates = new Dictionary<str, f64>();
        		[JsonIgnore] i32 Secret = 7;
        }
        /// Its own way to be written, instead of the one made from its fields.
        class Day : IJson<Day>
        {
        	public:
        		i32 Number;
        		ToJson() : JsonValue => JsonValue.Of("day " + Number);
        		static FromJson(JsonValue json) : Day { Day d = new Day(); d.Number = i32.Parse(json.AsString.Substring(4)); return d; }
        }
        class Twice : IJson<Twice> { public: i32 Id; [JsonName("Id")] i32 Other; }
        Wrong(str text)
        {
        	try { Json.Deserialize<User>(text); Console.WriteLine("read"); }
        	catch (FormatException e) { Console.WriteLine(e.Message); }
        }
        class Small : IJson<Small> { public: i8 A; i16 B; f16 C; u16 D; u32 E; f32 F; }
        Main()
        {
        	Console.WriteLine(Json.Serialize(Json.Deserialize<Small>("{\"A\":-128,\"B\":-32768,\"C\":0.5,\"D\":65535,\"E\":4294967295,\"F\":2.5}")));
        	str text = "{\"id\":18446744073709551615,\"Name\":\"Ana\",\"Active\":true,\"Score\":1.5,\"Level\":9,\"Note\":null,\"Tags\":[\"a\",\"b\"],\"Homes\":[{\"Street\":\"S\",\"zip\":null}],\"Work\":{\"Street\":\"W\",\"zip\":9},\"At\":{\"X\":1,\"Y\":2},\"Codes\":[1,2],\"Rates\":{\"x\":0.5}}";
        	User user = Json.Deserialize<User>(text);
        	Console.WriteLine((Json.Serialize(user) == text) + " " + user.Secret + " " + user.At.Y);
        	User few = Json.Deserialize<User>("{\"Name\":\"Eva\",\"Unknown\":[1]}");
        	Console.WriteLine(few.Name + " " + few.Level + " " + few.Tags.Count + " " + (few.Work == null));
        	List<Day> days = Json.DeserializeList<Day>("[\"day 1\",\"day 20\"]");
        	Console.WriteLine(days[1].Number + " " + Json.Serialize(days) + " " + Json.Serialize([1, 2]));
        	Wrong("{\"Homes\":[{},{\"zip\":\"no\"}]}");
        	Wrong("{\"Level\":300}");
        	Wrong("{\"Rates\":{\"x\":true}}");
        	Wrong("{\"Rates\":{\"[0]\":true}}");
        	Wrong("{\"Rates\":{\"a.b\":true}}");
        	Wrong("{\"Name\":null}");
        	Wrong("[]");
        	try { Json.Serialize(new Twice()); Console.WriteLine("written"); }
        	catch (InvalidOperationException e) { Console.WriteLine(e.Message); }
        }
        """, """
        {"A":-128,"B":-32768,"C":0.5,"D":65535,"E":4294967295,"F":2.5}
        true 7 2
        Eva 3 0 true
        20 ["day 1","day 20"] [1,2]
        Homes[1].zip: the JSON value is not a number
        Level: the JSON number 300 is not between 0 and 255
        Rates.x: the JSON value is not a number
        Rates["[0]"]: the JSON value is not a number
        Rates["a.b"]: the JSON value is not a number
        Name: the JSON value is not a string
        the JSON value is not an object
        two fields are written as the JSON member `Id`
        """);

    /// <summary>A number in an <c>any</c> has its interfaces in its table: their methods come with it only when something looks them up.</summary>
    [Theory]
    [InlineData("any x = 5; Console.WriteLine(x);", false)]
    [InlineData("IJson<i32> x = 5; Console.WriteLine(x.ToJson().ToString());", true)]
    public void JSON_is_left_out_of_programs_that_do_not_use_it(string body, bool used)
    {
        var program = CoreLibrary.CompileAgainst([new Antril.Syntax.SourceText($"import System;\nimport System.Text;\nMain() {{ {body} }}\n", "program.ant")], "Program");
        Assert.True(program.Success, string.Join("\n", program.Diagnostics));
        var (lowered, error) = CoreLibrary.LinkAndLower(program, "Program");
        Assert.True(lowered is { Success: true }, error ?? string.Join("\n", lowered!.Errors));
        var thunks = lowered.Module!.Functions.Where(f => f.Name.Contains("Int32$box.$itable.") && f.Name.Contains("ToJson")).ToList();
        Assert.NotEmpty(thunks);
        Assert.All(thunks, f => Assert.Equal(!used, f.Blocks is [{ Terminator: Larva.IR.UnreachableTerminator }]));
    }

    [Fact]
    public void A_field_JSON_has_no_way_to_write_is_an_error_of_the_compiler()
    {
        var (code, text) = Build("import System.Text;\nclass Plain { }\nclass Holds : IJson<Holds> { public: Plain P = new Plain(); }\nMain() { }\n", "--check");
        Check("a type that is no IJson", code == 1 && text.Contains("json.ant(3,") && text.Contains("the field `P`: `Plain` does not implement") && !text.Contains("JsonTypes.ant"), text);
    }

    [Fact]
    public void Enums_and_collections_inside_collections_go_to_JSON_and_back() => Prints("enums and nested collections", """
        import System;
        import System.Collections;
        import System.Text;

        public enum Level : u8 { Low = 1, Mid, High = 200 }
        public enum Word : str { Hello = "hola", World }
        public enum Signed : i64 { Less = -5, More = 5 }
        public bitflag enum Access { Read, Write, Run }

        class Sheet : IJson<Sheet>
        {
        	public:
        		Level Lvl = Level.Low;
        		Word Wrd = Word.World;
        		Signed Sign = Signed.More;
        		Access Acc = Access.Read;
        		Level? Maybe = null;
        		List<Level> Levels = new List<Level>();
        		Dictionary<str, Level> ByName = new Dictionary<str, Level>();
        		List<List<i32>> Rows = new List<List<i32>>();
        		f64[][] Grid = [];
        		Dictionary<str, List<str>> Tags = new Dictionary<str, List<str>>();
        		List<i32?> Holes = new List<i32?>();
        		List<str>? Names = null;
        		List<List<Level>> Deep = new List<List<Level>>();
        }

        Try(str text)
        {
        	try { Console.WriteLine(Json.Serialize(Json.Deserialize<Sheet>(text))); }
        	catch (FormatException e) { Console.WriteLine("! " + e.Message); }
        }

        Main()
        {
        	str all = "{\"Lvl\":\"High\",\"Wrd\":\"hola\",\"Sign\":\"Less\",\"Acc\":\"Read | Run\",\"Maybe\":\"Mid\",\"Levels\":[\"Low\",\"Mid\"],\"ByName\":{\"a\":\"High\"},\"Rows\":[[1,2],[],[3]],\"Grid\":[[0.5,1.5],[2.5]],\"Tags\":{\"x\":[\"p\",\"q\"]},\"Holes\":[1,null,3],\"Names\":[\"n\"],\"Deep\":[[\"Low\"],[\"High\",\"Mid\"]]}";
        	str back = Json.Serialize(Json.Deserialize<Sheet>(all));
        	Console.WriteLine(back == all);
        	Console.WriteLine(back);
        	Console.WriteLine(Json.Serialize(new Sheet()));
        	Try("{\"Lvl\":2,\"Sign\":-5,\"Acc\":3}");
        	Try("{\"Lvl\":77,\"Sign\":-6}");
        	Try("{\"Lvl\":300}");
        	Try("{\"Lvl\":\"low\"}");
        	Try("{\"Levels\":[\"Low\",true]}");
        	Try("{\"Rows\":[[1,2],[3,\"x\"]]}");
        	Try("{\"Deep\":[[\"Low\"],[\"High\",\"No\"]]}");
        	Try("{\"Tags\":{\"a.b\":[1]}}");
        }
        """, """
        true
        {"Lvl":"High","Wrd":"hola","Sign":"Less","Acc":"Read | Run","Maybe":"Mid","Levels":["Low","Mid"],"ByName":{"a":"High"},"Rows":[[1,2],[],[3]],"Grid":[[0.5,1.5],[2.5]],"Tags":{"x":["p","q"]},"Holes":[1,null,3],"Names":["n"],"Deep":[["Low"],["High","Mid"]]}
        {"Lvl":"Low","Wrd":"World","Sign":"More","Acc":"Read","Maybe":null,"Levels":[],"ByName":{},"Rows":[],"Grid":[],"Tags":{},"Holes":[],"Names":null,"Deep":[]}
        {"Lvl":"Mid","Wrd":"World","Sign":"Less","Acc":"Read | Write","Maybe":null,"Levels":[],"ByName":{},"Rows":[],"Grid":[],"Tags":{},"Holes":[],"Names":null,"Deep":[]}
        {"Lvl":77,"Wrd":"World","Sign":-6,"Acc":"Read","Maybe":null,"Levels":[],"ByName":{},"Rows":[],"Grid":[],"Tags":{},"Holes":[],"Names":null,"Deep":[]}
        ! Lvl: the number 300 does not fit in the enum
        ! Lvl: "low" is none of Low, Mid, High
        ! Levels[1]: the JSON value is not a string
        ! Rows[1][1]: the JSON value is not a number
        ! Deep[1][1]: "No" is none of Low, Mid, High
        ! Tags["a.b"][0]: the JSON value is not a string
        """);

    [Fact]
    public void A_function_for_any_enum_is_given_its_members() => Prints("members of an enum", """
        import System;
        public enum Level : u8 { Low = 1, Mid, High = 200 }
        public bitflag enum Access { Read, Write, Run, All = 7 }
        Show<T : enum>(T value, EnumMembers<T> members) => Console.WriteLine((members.TextOf(value) ?? "?") + " of " + members.Count);
        Twice<T : enum>(T value, EnumMembers<T> members)
        {
        	Show(value);
        	func<T> : void f = x => Show(x);
        	f(value);
        }
        Main()
        {
        	Show(Level.High);
        	Show(Access.Read | Access.Run);
        	Show(Access.All);
        	Show((Access)9);
        	Twice(Level.Mid);
        }
        """, """
        High of 3
        Read | Run of 4
        All of 4
        ? of 4
        Mid of 3
        Mid of 3
        """);

    [Fact]
    public void The_number_of_an_enums_value_is_read_whatever_its_integer() => Prints("numbers of enums", """
        import System;
        public enum Tiny : i8 { Min = -128, Low = -1, Max = 127 }
        public enum Byte : u8 { Zero, Max = 255 }
        public enum Long : i64 { Min = -9223372036854775808, Ten = 10 }
        public enum Big : u64 { Zero, Max = 18446744073709551615 }
        public enum Huge : u128 { Zero, Max = 340282366920938463463374607431768211455 }
        public enum Plain { Less = -5, More = 1000000 }
        Show<T : enum>(str what, i64 number, EnumMembers<T> members)
        {
        	str line = what;
        	loop (i32 i = 0..members.Count)
        		line = line + " " + members.NumberOf(members.ValueAt(i));
        	T? made = members.OfNumber(number);
        	Console.WriteLine(line + " / " + number + " " + (made is T value ? members.NumberOf(value) : "no"));
        }
        Main()
        {
        	Show<Tiny>("i8", -128);
        	Show<Tiny>("i8", 128);
        	Show<Byte>("u8", -1);
        	Show<Byte>("u8", 200);
        	Show<Long>("i64", -10);
        	Show<Big>("u64", -1);
        	Show<Huge>("u128", 7);
        	Show<Plain>("i32", 2147483648);
        }
        """, """
        i8 -128 -1 127 / -128 -128
        i8 -128 -1 127 / 128 no
        u8 0 255 / -1 no
        u8 0 255 / 200 200
        i64 -9223372036854775808 10 / -10 -10
        u64 0 18446744073709551615 / -1 no
        u128 0 340282366920938463463374607431768211455 / 7 7
        i32 -5 1000000 / 2147483648 no
        """);

    [Fact]
    public void A_list_is_read_and_written_an_item_at_a_time_as_if_it_were_whole() => Prints("lists of JSON", """
        import System;
        import System.Collections;
        import System.Text;
        public class Point : IJson<Point> { public: i32 x; List<i32> more = new List<i32>(); }
        Try(str text)
        {
        	try { Console.WriteLine("" + Json.DeserializeList<Point>(text).Count); }
        	catch (FormatException e) { Console.WriteLine(e.Message); }
        }
        Main()
        {
        	List<Point> points = Json.DeserializeList<Point>(" [ {\"x\": 1, \"more\": [4, 5]} , {\"x\":2,\"more\":[]} ] ");
        	Console.WriteLine(points.Count + " " + points[0].more[1] + " " + points[1].x);
        	Console.WriteLine(Json.Serialize(points));
        	Console.WriteLine(Json.Serialize(points, 2) == Json.Write(points).ToString(2));
        	Console.WriteLine(Json.Serialize(points.ToArray(), 2) == Json.Serialize(points, 2));
        	Console.WriteLine(Json.Serialize(new List<Point>()) + Json.Serialize(new List<Point>(), 2));
        	Try("[]");
        	Try("[ ] x");
        	Try("{}");
        	Try("");
        	Try("[{\"x\":1,\"more\":[]},{\"x\":\"a\",\"more\":[]}]");
        	Try("[{\"x\":\"a\",\"more\":[]},{]");
        	Try("[{\"x\":1,\"more\":[]},]");
        	Try("[{\"x\":1,\"more\":[]}");
        	JsonValue large = JsonValue.Parse("[18446744073709551615, 1.5, -0.0, 12345678901234567890123, 9007199254740993]");
        	Console.WriteLine(large.ToString());
        	Console.WriteLine((large.At(0).AsNumber == 18446744073709551616.0) + " " + large.At(0).AsUnsigned + " " + large.At(1).AsNumber + " " + large.At(4).AsInteger + " " + (large.At(1).TryAsInteger == null));
        	Console.WriteLine(JsonValue.Of(3.0).AsInteger + " " + JsonValue.Of(0.25).ToString() + " " + JsonValue.Of(-7).AsNumber);
        }
        """, """
        2 5 2
        [{"x":1,"more":[4,5]},{"x":2,"more":[]}]
        true
        true
        [][]
        0
        JSON: text after the value at 4
        the JSON value is not an array
        JSON: unexpected end at 0
        [1].x: the JSON value is not a number
        JSON: expected a key at 22
        JSON: unexpected character at 19
        JSON: unterminated array at 18
        [18446744073709551615,1.5,0,12345678901234567890123,9007199254740993]
        true 18446744073709551615 1.5 9007199254740993 true
        3 0.25 -7
        """);

    [Fact]
    public void Enums_alone_and_in_lists_go_to_JSON_and_back() => Prints("enums alone", """
        import System;
        import System.Collections;
        import System.Text;
        public enum Level : u8 { Low, Mid, High }
        public enum Serial : u64 { Zero, First = 18446744073709551615 }
        Main()
        {
        	List<Level> levels = new List<Level>(); levels.Add(Level.Low); levels.Add(Level.High);
        	Console.WriteLine(Json.Serialize(Level.Mid) + " " + Json.Serialize(levels) + " " + Json.Serialize(levels.ToArray()));
        	Console.WriteLine(Json.Serialize(Level.Mid, 2) + " " + Json.Serialize(levels, 1).Replace("\n", "/") + " " + Json.Serialize(levels.ToArray(), 1).Replace("\n", "/"));
        	Console.WriteLine(Json.Deserialize<Level>("\"High\"") == Level.High);
        	List<Level> read = Json.DeserializeList<Level>("[\"Mid\", 2]");
        	Console.WriteLine(read.Count + " " + (read[0] == Level.Mid) + " " + (read[1] == Level.High));
        	Console.WriteLine(Json.Deserialize<Serial>("18446744073709551615") == Serial.First);
        	Console.WriteLine(Json.Serialize(Json.Deserialize<Serial>("18446744073709551614")));
        	try { Json.Deserialize<Level>("18446744073709551615"); }
        	catch (FormatException e) { Console.WriteLine(e.Message); }
        }
        """, """
        "Mid" ["Low","High"] ["Low","High"]
        "Mid" [/ "Low",/ "High"/] [/ "Low",/ "High"/]
        true
        2 true true
        true
        18446744073709551614
        the number 18446744073709551615 does not fit in the enum
        """);

    [Fact]
    public void The_function_for_enums_is_chosen_beside_others() => Prints("overloads with members", """
        import System;
        import System.Collections;
        public enum Level : u8 { Low, Mid, High }
        Some<T : enum>(T value, EnumMembers<T> members) : str => "an enum";
        Some<T>(variadic T[] values) : str => "many";
        Any<T>(T value) : str => "anything";
        Any<T : enum, U>(T value, EnumMembers<T> members) : str => "not found";
        Pair<T : enum, U>(List<T> all, U value, EnumMembers<T> members) : str => "a list";
        Pair<T, U : enum>(T all, U value, EnumMembers<U> members) : str => "any";
        Apply<T>(T value, func<T> : T change) : T => change(value);
        Same<U>(U value) : U => Apply<U>(value, x => x);
        Main()
        {
        	Console.WriteLine(Some(Level.Low) + ", " + Some(Level.Low, Level.Mid) + ", " + Some(1));
        	Console.WriteLine(Any(Level.High));
        	Console.WriteLine(Pair(new List<Level>(), Level.High) + ", " + Pair(3, Level.High));
        	Console.WriteLine(Same(7));
        }
        """, """
        an enum, many, many
        anything
        a list, any
        7
        """);

    [Fact]
    public void A_function_that_does_not_know_the_members_cannot_give_them()
    {
        var (code, text) = Build("import System;\nShow<T : enum>(T value, EnumMembers<T> members) { }\nBad<T : enum>(T value) => Show(value);\nMain()\n{\n\tShow(3);\n}\n", "--check");
        Check("no members to give", code == 1 && text.Contains("json.ant(3,27): error AN2155") && text.Contains("json.ant(6,2): error AN2102"), text);
    }

    /// <summary>The called function's T and the caller's are two: `x` takes its type from the caller's.</summary>
    [Fact]
    public void A_lambda_in_a_generic_function_takes_its_type_from_the_callers_parameter() => Prints("lambda in a generic function", """
        import System;
        import System.Collections;

        Map<T, R>(List<T> values, func<T> : R f) : List<R>
        {
        	List<R> made = new List<R>();
        	loop (T x in values)
        		made.Add(f(x));
        	return made;
        }

        Firsts<T>(List<List<T>> rows) : List<T> => Map(rows, row => row[0]);

        Wrap<A, T>(List<T> values, A other) : List<List<T>> => Map(values, x => Alone(x));

        Alone<T>(T x) : List<T>
        {
        	List<T> made = new List<T>();
        	made.Add(x);
        	return made;
        }

        Main()
        {
        	List<List<i32>> rows = Wrap(Alone(3), "a");
        	loop (i32 x in Firsts(rows))
        		Console.WriteLine(x);
        }
        """, """
        3
        """);
}
