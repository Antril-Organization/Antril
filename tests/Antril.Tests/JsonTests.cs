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
}
