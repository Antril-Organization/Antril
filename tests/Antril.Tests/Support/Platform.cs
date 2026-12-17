namespace Antril.Tests;

/// <summary>What a test's programs can do on the system the tests run on (Windows, Linux or macOS).</summary>
internal static class Platform
{
    /// <summary>
    /// Programs compiled by x64 or LLVM run inside the test process on Windows only: the native runtime raises exceptions
    /// and walks the stack with Windows' own functions. Elsewhere a test stops here as skipped, after the checks made
    /// before it (the frontend's, the VM's); larva builds such programs as executables there.
    /// </summary>
    public static void RequireInProcessNative() =>
        Assert.SkipUnless(OperatingSystem.IsWindows(), "programs run inside the test process on Windows only (the native runtime raises and walks the stack with Windows' functions)");

    /// <summary>The back ends larva builds executables with here: LLVM, and x64 on Windows (it makes Windows code).</summary>
    public static string[] NativeBackends { get; } = OperatingSystem.IsWindows() ? ["llvm", "x64"] : ["llvm"];

    /// <summary>The back end a test builds one executable with: x64 on Windows, else LLVM.</summary>
    public static string Backend { get; } = OperatingSystem.IsWindows() ? "x64" : "llvm";

    /// <summary>An executable's file name here (`.exe` on Windows).</summary>
    public static string Exe(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;
}
