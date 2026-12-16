using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Antril.Tests;

/// <summary>
/// One version number for Larva, Antril, the editor extensions and Nest: Larva's VERSION file. The projects read it
/// (Directory.Build.props); what is text (the extension's package.json, the language pack's manifest, Nest's
/// project.queen) is checked against it here.
/// </summary>
public sealed class VersionTests
{
    private static readonly string Version = File.ReadAllText(Path.Combine(Repositories.Larva, "VERSION")).Trim();

    /// <summary>The version without a pre-release suffix (a release writes 0.8.0-beta.4; the files say 0.8.0).</summary>
    private static string Core => Version.Split('-')[0];

    [Fact]
    public void The_language_pack_says_the_version()
    {
        var manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(Repositories.Antril, "src", "Antril", "language.json")))!;
        Assert.Equal(Core, (string?)manifest["version"]);
        Assert.Equal(Core, (string?)manifest["larva"]);
        Assert.Equal(Version, typeof(Antril.Binding.AntrilCompiler).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .Cast<System.Reflection.AssemblyInformationalVersionAttribute>().Single().InformationalVersion.Split('+')[0]);
    }

    [Fact]
    public void The_editor_extension_has_the_same_version()
    {
        string folder = Path.Combine(Repositories.Antril, "vscode-antril");
        Assert.Equal(Core, (string?)JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "package.json")))!["version"]);
        var locked = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "package-lock.json")))!;
        Assert.Equal(Core, (string?)locked["version"]);
        Assert.Equal(Core, (string?)locked["packages"]?[""]?["version"]);
        Assert.DoesNotMatch(new Regex(@"antril-\d+\.\d+\.\d+\.vsix"), File.ReadAllText(Path.Combine(folder, "README.md")).Replace($"antril-{Core}.vsix", ""));
    }

    [Fact]
    public void No_project_writes_its_own_version()
    {
        var own = Directory.EnumerateFiles(Repositories.Antril, "*.csproj", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Where(p => Regex.IsMatch(File.ReadAllText(p), @"<(Version|VersionPrefix|AssemblyVersion|FileVersion)>"))
            .Select(p => Path.GetRelativePath(Repositories.Antril, p))
            .ToList();
        Assert.True(own.Count == 0, "these projects write a version of their own instead of reading Larva's VERSION: " + string.Join(", ", own));
    }

    /// <summary>Nest (the repository next to this one, when it is there): the library and its tool.</summary>
    [Fact]
    public void Nest_has_the_same_version()
    {
        string nest = Path.GetFullPath(Path.Combine(Repositories.Antril, "..", "Nest"));
        Assert.SkipUnless(Directory.Exists(nest), $"Nest is not next to this repository ({nest})");
        foreach (string project in new[] { "project.queen", Path.Combine("tool", "project.queen") })
        {
            var version = Regex.Match(File.ReadAllText(Path.Combine(nest, project)), @"^\s*version:\s*v?([^,\s]+)", RegexOptions.Multiline);
            Assert.True(version.Success && version.Groups[1].Value == Core, $"Nest's {project} says {(version.Success ? version.Groups[1].Value : "no version")}, not {Core}");
        }
    }
}
