using Antril.Syntax;

namespace Antril.Tests;

/// <summary>
/// The formatter writes Antril's one style (tabs, `public:` one level inside its braces and the members after it one
/// more, no trailing spaces, at most one blank line) and changes nothing else: the tokens of every file of System.Core
/// are the same after it, and a formatted file formatted again is the same file.
/// </summary>
public sealed class FormatterTests : CheckedTest
{
    private static List<(TokenKind, string)> Tokens(string text) =>
        [.. Lexer.Tokenize(new SourceText(text, "f.ant"), []).Select(t => (t.Kind, t.Text))];

    [Fact]
    public void A_messy_file_is_written_in_the_one_style()
    {
        const string messy = "import System;   \n\n\n\ninto namespace Shop\n{\n  public class Cart\n  {\n  public:\n      i32 count;   \n    Add(i32 n)\n    {\n        count += n;\n    }\n    Total(i32 a,\n    i32 b) : i32 => a + b;\n  }\n  /* a note\n       kept as written */\n  Main()\n  {\n  Console.WriteLine($\"{1} }}\");\n  }\n}\n\n\n";
        const string expected = "import System;\n\ninto namespace Shop\n{\n\tpublic class Cart\n\t{\n\t\tpublic:\n\t\t\ti32 count;\n\t\t\tAdd(i32 n)\n\t\t\t{\n\t\t\t\tcount += n;\n\t\t\t}\n\t\t\tTotal(i32 a,\n\t\t\t\ti32 b) : i32 => a + b;\n\t}\n\t/* a note\n       kept as written */\n\tMain()\n\t{\n\t\tConsole.WriteLine($\"{1} }}\");\n\t}\n}\n";
        string formatted = Formatter.Format(messy);
        Check("the one style: tabs, `public:` inside its braces, members inside it, one blank line, a comment's lines kept", formatted == expected,
            formatted.Replace("\t", "→").Replace("\n", "¶\n"));
        Check("formatting again changes nothing", Formatter.Format(formatted) == formatted);
        Check("the line ends of a file are kept", Formatter.Format(messy.Replace("\n", "\r\n")) == expected.Replace("\n", "\r\n"));
        Check("an empty file stays empty", Formatter.Format("") == "" && Formatter.Format("\n\n") == "");
    }

    [Fact]
    public void System_Core_keeps_its_tokens_and_formats_once()
    {
        var changed = new List<string>();
        var unstable = new List<string>();
        foreach (var source in CoreLibrary.Sources)
        {
            string once = Formatter.Format(source.Text);
            if (!Tokens(once).SequenceEqual(Tokens(source.Text)))
                changed.Add(source.Path);
            if (Formatter.Format(once) != once)
                unstable.Add(source.Path);
        }
        Check($"every file of System.Core ({CoreLibrary.Sources.Count}) has the same tokens after formatting", changed.Count == 0, string.Join(", ", changed.Take(10)));
        Check("and formatting it again changes nothing", unstable.Count == 0, string.Join(", ", unstable.Take(10)));
    }
}
