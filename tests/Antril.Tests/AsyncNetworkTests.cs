namespace Antril.Tests;

/// <summary>
/// Sockets that take no thread while they wait (<c>AcceptAsync</c>, <c>ReadAsync</c>, <c>WriteAsync</c>): many connections
/// at once on the scheduler's thread, a write larger than the system's buffers, and waits that end by a time limit or
/// because an end, or the listener, was closed. Built and run on each back end.
/// </summary>
public sealed class AsyncNetworkTests : CheckedTest
{
    [Fact]
    public void Connections_wait_without_a_thread_each() => Runs("async sockets", """
            import System;
            import System.Collections;
            import System.IO;
            import System.Net;
            import System.Threading;
            import System.Threading.Tasks;

            async Echo(TcpClient client) : Task
            {
                u8[] buffer = new u8[4096];
                loop (true)
                {
                    i32 n = await client.Stream.ReadAsync(buffer, 0, buffer.Length);
                    if (n == 0)
                        break;
                    await client.Stream.WriteAsync(buffer, 0, n);
                }
                client.Close();
            }

            async Serve(TcpListener listener, i32 count) : Task
            {
                List<Task> all = new List<Task>();
                loop (i32 i = 0..count)
                    all.Add(Echo(await listener.AcceptAsync()));
                await Task.WhenAll(all.ToArray());
            }

            async Ask(i32 port, i32 number) : Task<i32>
            {
                TcpClient client = await TcpClient.ConnectAsync("127.0.0.1", port);
                i32 total = 0;
                loop (i32 i = 0..20)
                {
                    await client.WriteAsync("hello " + number);
                    u8[] back = new u8[9];
                    await client.Stream.ReadExactlyAsync(back, 0, 9);
                    total += back.Length;
                }
                client.ShutdownWrite();
                if ((await client.ReadAsync(10)) != "")
                    total = -1;
                client.Close();
                return total;
            }

            async Big(i32 port) : Task<i64>
            {
                TcpClient client = await TcpClient.ConnectAsync("127.0.0.1", port);
                u8[] data = new u8[8000000];
                loop (i32 i = 0..data.Length)
                    data[i] = (u8)(i * 31 >> 3 & 255);
                Task sent = client.Stream.WriteAsync(data);
                u8[] got = new u8[data.Length];
                await client.Stream.ReadExactlyAsync(got, 0, got.Length);
                await sent;
                client.Close();
                i64 wrong = 0;
                loop (i32 i = 0..data.Length)
                    if (data[i] != got[i])
                        wrong++;
                return wrong;
            }

            async Fails(str name, Task what) : Task
            {
                try { await what; Console.WriteLine(name + ": no error"); }
                catch (IOException e) { Console.WriteLine(name + ": " + e.Message); }
            }

            // Which of the two it says depends on who gets there first.
            async Ended(Task what) : Task
            {
                try { await what; Console.WriteLine("no error"); }
                catch (IOException e) { Console.WriteLine("closed: an error"); }
            }

            Main()
            {
                TcpListener listener = TcpListener.Loopback(0);
                Task served = Serve(listener, 201);
                List<Task<i32>> asked = new List<Task<i32>>();
                loop (i32 i = 0..200)
                    asked.Add(Ask(listener.Port, i + 100));
                i32 total = 0;
                loop (Task<i32> one in asked)
                    total += one.Result;
                Console.WriteLine("echoed " + total);
                Console.WriteLine("wrong " + Big(listener.Port).Result);
                served.Wait();

                // Waits that end otherwise: a time limit, closing this end, the other end, the listener.
                TcpClient mine = TcpClient.Connect("127.0.0.1", listener.Port);
                TcpClient other = listener.AcceptAsync().Result;
                mine.ReceiveTimeout = 50;
                Fails("late", mine.ReadAsync(10)).Wait();
                mine.ReceiveTimeout = 0;
                // After an async read, the ones that wait still work, and so does their limit.
                other.Write("plain");
                Console.WriteLine(mine.Read(10));
                mine.ReceiveTimeout = 50;
                try { mine.Read(10); Console.WriteLine("no error"); }
                catch (IOException e) { Console.WriteLine("read: " + e.Message); }
                mine.ReceiveTimeout = 0;
                Task pending = Ended(mine.ReadAsync(10));
                Task.Run(() => { Thread.Sleep(TimeSpan.FromMilliseconds(30)); mine.Close(); });
                pending.Wait();
                Console.WriteLine("other end: " + other.ReadAsync(10).Result.Length);
                other.Close();
                Task never = Fails("listener", listener.AcceptAsync());
                listener.Close();
                never.Wait();
                // Any stream, and a timer while one waits.
                MemoryStream from = new MemoryStream();
                from.Write("in memory".Units());
                from.Position = 0;
                MemoryStream to = new MemoryStream();
                from.CopyToAsync(to).Wait();
                Console.WriteLine(to.Length);
                TcpListener blocking = TcpListener.Loopback(0);
                Task<TcpClient> first = blocking.AcceptAsync();
                Task.Delay(TimeSpan.FromMilliseconds(20)).Wait();
                TcpClient a = TcpClient.Connect("127.0.0.1", blocking.Port);
                first.Result.Close();
                Thread late = new Thread(() => { Thread.Sleep(TimeSpan.FromMilliseconds(30)); TcpClient.Connect("127.0.0.1", blocking.Port); });
                late.Start();
                blocking.Accept().Close();
                late.Join();
                a.Close();
                // This end shuts the connection down, and the other says nothing: what waits ends, and what is asked after too.
                TcpClient quiet = TcpClient.Connect("127.0.0.1", blocking.Port);
                TcpClient cut = blocking.Accept();
                Task<i32> waits = cut.Stream.ReadAsync(new u8[8], 0, 8);
                Task.Delay(TimeSpan.FromMilliseconds(20)).Wait();
                cut.Shutdown();
                loop (i32 i = 0..2)
                {
                    str how = "ended";
                    try { if (waits.Result != 0) how = "read something"; }
                    catch (Exception e) { }
                    Console.WriteLine("shut down here: " + how);
                    waits = cut.Stream.ReadAsync(new u8[8], 0, 8);
                }
                try { waits.Wait(); }
                catch (Exception e) { }
                quiet.Close();
                cut.Close();
                Console.WriteLine("end");
            }
            """, """
            echoed 36000
            wrong 0
            late: the connection took too long
            plain
            read: cannot read socket
            closed: an error
            other end: 0
            listener: accept failed
            9
            shut down here: ended
            shut down here: ended
            end

            """);

    private readonly string root = TestEnvironment.TempFolder("async-net");

    public override void Dispose()
    {
        if (Directory.Exists(root))
            Directory.Delete(root, true);
        base.Dispose();
    }

    private void Runs(string what, string source, string expected)
    {
        expected = expected.ReplaceLineEndings("\n");
        // With less of everything: in the interpreter the threads take turns, and each wait takes a while.
        string inside = ProgramRun.Prints(source.Replace("8000000", "5000").Replace("0..200", "0..5").Replace("201", "6").Replace("0..20)", "0..3)"));
        Check($"{what} (in the compiler's process)", inside == expected.Replace("36000", "135"), inside);
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "program.ant"), source);
        string program = Path.Combine(root, Platform.Exe("program"));
        foreach (string backend in OperatingSystem.IsWindows() ? (string[])["x64", "llvm"] : ["llvm"])
        {
            var (code, text) = LarvaCommand.RunAsGiven(new Dictionary<string, string>(), root, ["build", "--backend", backend, "-o", program, Path.Combine(root, "program.ant")]);
            string shown = code == 0 ? LarvaCommand.Execute(program).ReplaceLineEndings("\n") : text;
            Check($"{what} ({backend})", shown == expected, shown);
        }
    }
}
