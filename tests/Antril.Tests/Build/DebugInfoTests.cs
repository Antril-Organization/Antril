using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Larva.Testing;

namespace Antril.Tests;

/// <summary>What a program built to be tried tells a debugger: the source line of its code and its functions, read back with the system's own tools.</summary>
public sealed partial class DebugInfoTests : CheckedTest
{
    private readonly string root = TestEnvironment.TempFolder("debug-info");

    private const string Program = """
        import System;
        import System.Threading.Tasks;

        Largest<T : IComparable<T>>(T left, T right) : T
        {
            T best = left;
            if (right.CompareTo(left) > 0)
            {
                best = right;
            }
            return best;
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
            Console.WriteLine($"{Largest(3, 5)} {Later(4).Result}");
        }
        """;

    /// <summary>The lines of <see cref="Program"/> with something to run: a generic function, an async one (before, at and after its await) and Main.</summary>
    private static readonly int[] Expected = [6, 7, 9, 11, 16, 17, 19, 20, 22, 27];

    public override void Dispose()
    {
        if (Directory.Exists(root))
            Directory.Delete(root, true);
        base.Dispose();
    }

    [Fact]
    public void A_debugger_finds_the_source_lines()
    {
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "Lines.ant"), Program);
        foreach (string backend in OperatingSystem.IsWindows() ? (string[])["x64", "llvm"] : ["llvm"])
        {
            string exe = Path.Combine(root, Platform.Exe("Lines-" + backend));
            var (code, text) = LarvaCommand.RunAsGiven(null, root, "build", "--backend", backend, "-O0", "-o", exe, "Lines.ant");
            Check($"{backend}: built", code == 0, text);
            string shown = LarvaCommand.Execute(exe).Trim();
            Check($"{backend}: the program", shown == "5 6", shown);
            var lines = OperatingSystem.IsWindows() ? FromPdb(exe) : FromDwarf(exe);
            Check($"{backend}: every line with code, and no other", lines.SetEquals(Expected), string.Join(" ", lines.Order()));
        }
    }

    [Fact]
    public void An_optimized_program_carries_none()
    {
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "Lines.ant"), Program);
        string exe = Path.Combine(root, Platform.Exe("Lines"));
        var (code, text) = LarvaCommand.RunAsGiven(null, root, "build", "--release", "-o", exe, "Lines.ant");
        Check("built", code == 0, text);
        if (OperatingSystem.IsLinux())
        {
            var lines = FromDwarf(exe);
            Check("no source lines in it", lines.Count == 0, string.Join(" ", lines.Order()));
        }
        Check("nothing next to it", !File.Exists(Path.ChangeExtension(exe, ".pdb")) && !Directory.Exists(exe + ".dSYM"), string.Join(" ", Directory.GetFileSystemEntries(root)));
    }

    // ── Linux and macOS: what the system's tool prints ──

    /// <summary>The same project optimized and not, one after the other: each build is its own, with its debug information or without any.</summary>
    [Fact]
    public void A_project_built_to_be_tried_and_optimized_in_turns()
    {
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "Lines.ant"), Program);
        File.WriteAllText(Path.Combine(root, "project.queen"), "queen 1.0;\n\nchunk PROJ:\n   name: Lines,\n   type: exe\n\nchunk BUILD:\n   backend: llvm,\n   optimization: 0\n");
        string exe = Path.Combine(root, "bin", Platform.Exe("Lines"));
        bool Kept() => OperatingSystem.IsWindows() ? File.Exists(Path.ChangeExtension(exe, ".pdb")) : OperatingSystem.IsMacOS() ? Directory.Exists(exe + ".dSYM") : FromDwarf(exe).Count > 0;
        foreach (bool release in (bool[])[false, true, false])
        {
            var (code, text) = LarvaCommand.RunAsGiven(null, root, release ? ["build", "--release"] : ["build"]);
            Check($"release {release}: built, not taken for the other", code == 0 && !text.Contains("unchanged"), text);
            Check($"release {release}: debug information", Kept() != release);
            (code, text) = LarvaCommand.RunAsGiven(null, root, release ? ["build", "--release"] : ["build"]);
            Check($"release {release}: the same again has nothing to do", code == 0 && text.Contains("unchanged"), text);
        }
    }

    private static HashSet<int> FromDwarf(string exe)
    {
        var (tool, arguments) = OperatingSystem.IsMacOS()
            ? ("dwarfdump", new[] { "--debug-line", Path.Combine(exe + ".dSYM", "Contents", "Resources", "DWARF", Path.GetFileName(exe)) })
            : ("objdump", ["--dwarf=decodedline", exe]);
        var start = new ProcessStartInfo(tool) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var errors = process.StandardError.ReadToEndAsync();
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"{tool} ended with {process.ExitCode}\n{errors.Result}");
        var lines = new HashSet<int>();
        if (!OperatingSystem.IsMacOS())
        {
            foreach (Match row in LinuxRow().Matches(output))
                lines.Add(int.Parse(row.Groups[1].Value));
        }
        else
        {
            // Rows name a file by its number: the one the table gives Lines.ant.
            foreach (string table in output.Split("debug_line[").Where(t => t.Contains("\"Lines.ant\"")))
            {
                string file = MacFile().Matches(table).First(m => m.Groups[2].Value == "Lines.ant").Groups[1].Value;
                foreach (Match row in MacRow().Matches(table))
                {
                    if (row.Groups[2].Value == file)
                        lines.Add(int.Parse(row.Groups[1].Value));
                }
            }
        }
        lines.Remove(0);
        if (lines.Count == 0)
            Console.Error.WriteLine($"{tool}: {errors.Result}\n{output[..Math.Min(output.Length, 2000)]}");
        return lines;
    }

    [GeneratedRegex(@"^Lines\.ant\s+(\d+)\s+0x", RegexOptions.Multiline)]
    private static partial Regex LinuxRow();

    [GeneratedRegex(@"file_names\[\s*(\d+)\]:\s+name: ""([^""]*)""")]
    private static partial Regex MacFile();

    [GeneratedRegex(@"^0x[0-9a-f]+\s+(\d+)\s+\d+\s+(\d+)\s", RegexOptions.Multiline)]
    private static partial Regex MacRow();

    // ── Windows: its library of symbols (what WinDbg and others read PDBs with) ──

    private static HashSet<int> FromPdb(string exe)
    {
        var lines = new HashSet<int>();
        nint session = 0x4C52; // any number that is not a process's handle
        SymSetOptions(0x10); // SYMOPT_LOAD_LINES
        if (!SymInitialize(session, Path.GetDirectoryName(exe)!, false))
            return lines;
        try
        {
            ulong module = SymLoadModuleEx(session, 0, exe, null, 0x140000000, 0, 0, 0);
            bool Each(nint info, nint context)
            {
                // SRCCODEINFO: size, key, module, object file [261], source file [261], line, address.
                string file = Marshal.PtrToStringAnsi(info + 24 + 261)!;
                int line = Marshal.ReadInt32(info + 24 + 261 + 261 + 2);
                if (Path.GetFileName(file).Equals("Lines.ant", StringComparison.OrdinalIgnoreCase) && line is > 0 and < 0xF00000) // not the hidden one
                    lines.Add(line);
                return true;
            }
            LineCallback each = Each;
            SymEnumLines(session, module, null, null, each, 0);
            GC.KeepAlive(each);
        }
        finally
        {
            SymCleanup(session);
        }
        return lines;
    }

    private delegate bool LineCallback(nint info, nint context);

    [DllImport("dbghelp")] private static extern uint SymSetOptions(uint options);
    [DllImport("dbghelp", CharSet = CharSet.Ansi)] private static extern bool SymInitialize(nint process, string searchPath, bool invade);
    [DllImport("dbghelp", CharSet = CharSet.Ansi)] private static extern ulong SymLoadModuleEx(nint process, nint file, string image, string? module, ulong address, uint size, nint data, uint flags);
    [DllImport("dbghelp", CharSet = CharSet.Ansi)] private static extern bool SymEnumLines(nint process, ulong module, string? obj, string? file, LineCallback each, nint context);
    [DllImport("dbghelp")] private static extern bool SymCleanup(nint process);
}
