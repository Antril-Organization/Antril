// Temporary files, a file's date, and the system's cryptography (CNG on Windows, OpenSSL elsewhere), built and run.

namespace Antril.Tests;

/// <summary>What <c>System.IO</c> and <c>System.Security.Cryptography</c> ask of the system, on each back end.</summary>
public sealed class FilesAndCryptographyTests : CheckedTest
{
    private static readonly Dictionary<string, string> NoExtras = [];

    private readonly string root = TestEnvironment.TempFolder("files");

    public override void Dispose()
    {
        if (Directory.Exists(root))
            Directory.Delete(root, true);
        base.Dispose();
    }

    private void Prints(string what, string source, string expected)
    {
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "program.ant"), source);
        string program = Path.Combine(root, Platform.Exe("program"));
        foreach (string backend in OperatingSystem.IsWindows() ? (string[])["x64", "llvm"] : ["llvm"])
        {
            var (code, text) = LarvaCommand.RunAsGiven(NoExtras, root, ["build", "--backend", backend, "-o", program, Path.Combine(root, "program.ant")]);
            string shown = code == 0 ? LarvaCommand.Execute(program).ReplaceLineEndings("\n") : text;
            Check($"{what} ({backend})", shown == expected.ReplaceLineEndings("\n") + "\n", shown);
        }
    }

    [Fact]
    public void Temporary_files_and_dates() => Prints("files", """
        import System;
        import System.IO;

        Main()
        {
        	str file = File.CreateTemporary();
        	str other = File.CreateTemporary();
        	str folder = Directory.CreateTemporary();
        	Console.WriteLine(File.Exists(file) + " " + File.GetLength(file) + " " + (file != other) + " " + Directory.Exists(folder) + " " + Directory.GetEntries(folder).Count);
        	File.SetLastWriteTime(file, (i64)1000000000000);
        	Console.WriteLine(File.GetLastWriteTime(file));
        	File.SetLastWriteTime(file, DateTime.FromUnixTimeSeconds(-86400));
        	Console.WriteLine(File.GetLastWriteTime(file));
        	File.SetLastWriteTime(folder, (i64)1500000000000);
        	Console.WriteLine(File.GetLastWriteTime(folder));
        	File.Delete(file);
        	File.Delete(other);
        	File.WriteAllText(Path.Combine(folder, "a.txt"), "a");
        	Directory.Delete(folder, true);
        	Console.WriteLine(File.Exists(file) + " " + Directory.Exists(folder));
        	try { File.SetLastWriteTime(file, (i64)0); }
        	catch (IOException e) { Console.WriteLine("no file"); }
        }
        """, """
        true 0 true true 0
        1000000000000
        -86400000
        1500000000000
        false false
        no file
        """);

    /// <summary>The GCM specification's test cases 4, 10 and 16, and RFC 6979's P-256 signature of "sample".</summary>
    [Fact]
    public void AES_GCM_and_ECDSA()
    {
        // macOS has no libcrypto a program may load: only where OpenSSL was installed.
        if (OperatingSystem.IsMacOS() && !File.Exists("/opt/homebrew/opt/openssl@3/lib/libcrypto.3.dylib") && !File.Exists("/usr/local/opt/openssl@3/lib/libcrypto.3.dylib"))
            return;
        Prints("cryptography", """
            import System;
            import System.Security.Cryptography;

            Main()
            {
            	u8[] nonce = Convert.FromHexString("cafebabefacedbaddecaf888");
            	u8[] plain = Convert.FromHexString("d9313225f88406e5a55909c5aff5269a86a7a9531534f7da2e4c303d8a318a721c3c0c95956809532fcf0e2449a6b525b16aedf5aa0de657ba637b39");
            	u8[] extra = Convert.FromHexString("feedfacedeadbeeffeedfacedeadbeefabaddad2");
            	str key = "feffe9928665731c6d6a8f9467308308";
            	loop (str secret in [key, key + "feffe9928665731c", key + key])
            	{
            		AesGcm aes = new AesGcm(Convert.FromHexString(secret));
            		u8[] hidden = new u8[plain.Length];
            		u8[] tag = new u8[AesGcm.TagSize];
            		aes.Encrypt(nonce, plain, hidden, tag, extra);
            		u8[] back = new u8[plain.Length];
            		aes.Decrypt(nonce, hidden, tag, back, extra);
            		Console.WriteLine(Convert.ToHexStringLower(tag) + " " + Convert.ToHexString(back).Equals(Convert.ToHexString(plain)));
            		tag[0] ^= 1;
            		try { aes.Decrypt(nonce, hidden, tag, back, extra); Console.WriteLine("read"); }
            		catch (CryptographicException e) { Console.WriteLine("changed " + back[0]); }
            		aes.Dispose();
            	}
            	ECDsa known = ECDsa.FromSubjectPublicKeyInfo(Convert.FromHexString("3059301306072A8648CE3D020106082A8648CE3D03010703420004"
            		+ "60FED4BA255A9D31C961EB74C6356D68C049B8923B61FA6CE669622E60F29FB67903FE1008B8BC99A41AE9E95628BC64F2F1B20C2D7E9F5177A3C294D4462299"));
            	u8[] signature = Convert.FromHexString("3046022100EFD48B2AACB6A8FD1140DD9CD45E81D69D2C877B56AAF991C34D0EA84EAF3716022100F7CB1C942D657C41D436C7A1B6E29F65F3E900DBB9AFF4064DC4AB2F843ACDA8");
            	Console.WriteLine(known.VerifyData("sample".Units(), signature) + " " + known.VerifyData("simple".Units(), signature) + " " + known.VerifyData("sample".Units(), []));
            	ECDsa made = ECDsa.Create();
            	ECDsa read = ECDsa.FromPem(made.ExportECPrivateKeyPem());
            	ECDsa shown = ECDsa.FromPem(made.ExportSubjectPublicKeyInfoPem());
            	u8[] data = "data".Units();
            	Console.WriteLine(shown.VerifyData(data, read.SignData(data)) + " " + known.VerifyData(data, read.SignData(data)) + " " + read.HasPrivateKey + " " + shown.HasPrivateKey);
            	try { shown.SignData(data); }
            	catch (CryptographicException e) { Console.WriteLine(e.Message); }
            	made.Dispose();
            	// The tag and the output in one array: the tag is read before it is written over.
            	AesGcm small = new AesGcm(new u8[16]);
            	u8[] block = new u8[16];
            	u8[] both = new u8[16];
            	small.Encrypt(nonce, new u8[16], block, both, []);
            	small.Decrypt(nonce, block, both, both, []);
            	Console.WriteLine(Convert.ToHexString(both));
            	small.Dispose();
            	Console.WriteLine("end");
            }
            """, """
            5bc94fbc3221a5db94fae95ae7121a47 true
            changed 0
            2519498e80f1478f37ba55bd6d27618c true
            changed 0
            76fc6ece0f4e1768cddf8853bb2d551b true
            changed 0
            true false false
            true false true false
            ECDSA: a public key cannot sign
            00000000000000000000000000000000
            end
            """);
    }
}
