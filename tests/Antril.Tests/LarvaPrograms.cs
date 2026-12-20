using System.Diagnostics;

namespace Antril.Tests;

/// <summary>A program built by the larva of this repository for every target this machine can run.</summary>
internal static class LarvaPrograms
{
    /// <summary>What a program prints with each native back end and (with Node) as WebAssembly, or its build's errors. Built at once.</summary>
    /// <param name="build">Keys of the project's BUILD chunk.</param>
    /// <param name="web">The program for WebAssembly, when it is not the same one.</param>
    public static (string Name, string Output)[] Run(string source, string[] build, string? web = null)
    {
        string root = TestEnvironment.TempFolder("programs");
        try
        {
            List<(string Name, string[] Options)> targets = [.. Platform.NativeBackends.Select(b => (b, new[] { "--backend", b }))];
            string? node = FindNode();
            if (node is not null)
                targets.Add(("wasm", ["--target", "wasm"]));
            var results = new (string, string)[targets.Count];
            Parallel.For(0, targets.Count, i =>
            {
                var (name, options) = targets[i];
                bool wasm = name == "wasm";
                string folder = Path.Combine(root, name);
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "Program.ant"), wasm ? web ?? source : source);
                File.WriteAllText(Path.Combine(folder, "project.queen"),
                    $"queen 1.0;\n\nchunk PROJ:\n   name: Program,\n   type: exe\n\nchunk BUILD:\n{string.Join(",\n", build.Append("borrowcheck: off").Select(k => "   " + k))}\n");
                string output = Path.Combine(folder, wasm ? "program.js" : Platform.Exe("program"));
                var (code, text) = LarvaCommand.RunAsGiven(null, folder, ["build", "project.queen", .. options, "-o", output]);
                results[i] = (name, code != 0 ? text : wasm ? RunNode(node!, output) : LarvaCommand.Execute(output));
            });
            return results;
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private static string RunNode(string node, string script)
    {
        var start = new ProcessStartInfo(node) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        start.ArgumentList.Add(script);
        using var process = Process.Start(start)!;
        var errors = process.StandardError.ReadToEndAsync();
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return output + errors.Result;
    }

    private static string? FindNode() =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Where(d => d.Length > 0)
            .Select(d => Path.Combine(d, Platform.Exe("node"))).FirstOrDefault(File.Exists);
}
