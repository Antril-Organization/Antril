using System.Diagnostics;
using Antril.Binding;
using Antril.Syntax;
using Larva.Hir;

namespace Antril.Tests;

/// <summary>
/// System.Core (Larva's standard library, written in Antril), read and compiled once for the whole run: its sources, the
/// library compiled on its own (and how long that took), and its <c>.lva</c> as an editor loads it.
/// </summary>
internal static class CoreLibrary
{
    private static readonly Lazy<List<SourceText>> sources = new(() => Repositories.LibrarySources());
    private static readonly Lazy<(AntrilResult Result, long Ms)> compiled = new(() =>
    {
        var watch = Stopwatch.StartNew();
        var result = AntrilCompiler.Compile(Sources, "System.Core");
        return (result, watch.ElapsedMilliseconds);
    });
    private static readonly Lazy<byte[]> lva = new(() => Larva.Hir.Encoding.LvaFormat.Write(Compiled.Assembly!));

    /// <summary>System.Core's source files.</summary>
    public static List<SourceText> Sources => sources.Value;

    /// <summary>System.Core compiled on its own.</summary>
    public static AntrilResult Compiled => compiled.Value.Result;

    /// <summary>How long compiling System.Core on its own took (the first time: with the JIT).</summary>
    public static long CompileMs => compiled.Value.Ms;

    /// <summary>System.Core's <c>.lva</c> (written once).</summary>
    public static byte[] Lva => lva.Value;

    /// <summary>System.Core as an editor loads it: its <c>.lva</c> read back (a new assembly each time).</summary>
    public static HirAssembly Read() => Larva.Hir.Encoding.LvaFormat.Read(Lva);

    /// <summary>
    /// A program compiled against System.Core as larva builds one: the library read from its <c>.lva</c> (compiled once
    /// for the run), not its 16,000 lines compiled again with each program.
    /// </summary>
    public static AntrilResult CompileAgainst(IEnumerable<SourceText> program, string name) => AntrilCompiler.Compile([.. program], [Read()], name);

    /// <summary>
    /// <paramref name="compiled"/> (compiled with <see cref="CompileAgainst"/>) linked with System.Core and lowered as larva
    /// build lowers it: of the library, only what the program reaches. Null, and the reason, when it does not link.
    /// </summary>
    public static (Larva.Hir.Lowering.LoweringResult? Lowered, string? Error) LinkAndLower(AntrilResult compiled, string name)
    {
        var linked = Larva.Hir.Linking.HirLinker.Link(name, [Lva, Larva.Hir.Encoding.LvaFormat.Write(compiled.Assembly!)]);
        if (!linked.Success)
            return (null, "does not link: " + string.Join("; ", linked.Errors.Take(6)));
        return (Larva.Hir.Lowering.HirLowerer.Lower(linked.Assembly!, new Larva.Hir.Lowering.LoweringOptions { ReachedOnly = new HashSet<string> { "System.Core" } }), null);
    }
}
