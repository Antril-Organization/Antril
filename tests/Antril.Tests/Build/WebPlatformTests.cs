using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace Antril.Tests;

/// <summary>
/// What a web site in Antril stands on: hashes, compression, files, JSON, Markdown, mail, the server, and the site
/// <c>larva new Web-Site</c> makes, each in a program built and run; and the two faults of the native back ends that
/// a program running for long met (class tables collected, pins never given back).
/// </summary>
public sealed class WebPlatformTests : CheckedTest
{
    private const string Grammars = """
        import System;
        import System.Text;
        import System.Text.Highlighting;

        Main()
        {
            str found = "";
            loop (Match m in new Regex("(?<=<|,|, )\\s*([A-Z]\\w*)(?=\\s*[,>])").Matches("D<Aa, Bb,Cc>"))
                found = found + m.Index + ":" + m.Value + " ";
            Console.WriteLine(found.Trim());
            str refused = "taken";
            try { new Regex("(?<=a+)b"); } catch (ArgumentException e) { refused = "refused"; }
            found = "";
            loop (Match m in new Regex("'[^']'").Matches("'ñ' '😀'"))
                found = found + " " + m.Value;
            Console.WriteLine(new Regex("(?<!b)a(?!c)").Match("ba ac a").Index - 3 + " " + refused + found);

            Highlighter colors = new Highlighter();
            loop (str folder in (Environment.GetEnvironmentVariable("EXTENSIONS") ?? "").Split(';'))
                colors.AddExtension(folder);
            Theme theme = new Theme().Add("keyword, storage", "k").Add("keyword.operator", "").Add("storage.type.primitive, entity.name.type", "t")
                .Add("string", "s").Add("constant.numeric", "n").Add("comment", "c").Add("entity.name.function", "f").Add("variable.other.property", "y");
            Console.WriteLine(Short(colors.Html("public class Box\nreturn $\"a {Math.Max(1, n)}\"; /* uno\ndos */ str c = '😀';", "ant", theme, "")));
            Console.WriteLine(Short(colors.Html("embed: data/**\noutput: $[name + \".exe\"] // fin", "queen", theme, "")));
        }

        Short(str html) : str => html.Replace("<span class=\"", "<b ").Replace("\">", ">").Replace("</span>", "</b>");
        """;

    private const string LongLived = """
        import System;
        import System.Collections;

        class Odd<T> { public: T v; new(T x) { v = x; } Get() : T { return v; } }

        Once(i32 i) : bool
        {
            any o = new Odd<i32>(i);
            return o is Odd<i32> k && k.Get() == i;
        }

        Vtables() : i32
        {
            i32 bad = 0;
            loop (i32 r = 0..6)
            {
                if (!Once(r))
                    bad++;
                loop (i32 i = 0..20000)
                {
                    List<str> l = new List<str>();
                    l.Add("x" + i);
                    if (l.Count != 1)
                        bad++;
                }
                System.Runtime.GC.Collect();
                loop (i32 i = 0..2000)
                {
                    i64[] a = new i64[i % 60 + 1];
                    a[0] = i;
                    if (a[0] != i)
                        bad++;
                }
            }
            return bad;
        }

        Texts(i32 i) : bool
        {
            str a = "a text of more than a few words, number " + i;
            str b = "a text of more than a few words, number " + i;
            return a == b && (a + b).Length == a.Length * 2;
        }

        Pins() : i64
        {
            i64 before = 0;
            loop (i32 round = 0..4)
            {
                loop (i32 i = 0..5000)
                    if (!Texts(i))
                        return -1;
                System.Runtime.GC.Collect();
                Texts(0);
                if (round == 0)
                    before = System.Runtime.GC.ObjectCount();
            }
            return System.Runtime.GC.ObjectCount() - before;
        }

        Main() : i32
        {
            i64 kept = Pins();
            Console.WriteLine(kept < 2000 ? "pins given back" : $"kept {kept}");
            Console.WriteLine($"vtables {Vtables()}");
            return 0;
        }
        """;

    private const string Tools = """
        import System;
        import System.Collections;
        import System.IO;
        import System.IO.Compression;
        import System.Net;
        import System.Security.Cryptography;
        import System.Text;
        import System.Threading;

        Try(str what, func<> act)
        {
            try
            {
                act();
                Console.WriteLine(what + " ok");
            }
            catch (Exception e)
            {
                Console.WriteLine(what + " refused");
            }
        }

        Main() : i32
        {
            Console.WriteLine(Convert.ToHexString(SHA256.HashData("abc".Units())).ToLower());
            Console.WriteLine(Convert.ToHexString(SHA512.HashData("abc".Units())).Substring(0, 16).ToLower());
            Console.WriteLine(Convert.ToHexString(HMAC.HashSHA256("Jefe".Units(), "what do ya want for nothing?".Units())).ToLower());
            Console.WriteLine(Convert.ToBase64String("antril ñ".Units()) + " " + new String<u8>(Convert.FromBase64String("aG9sYQ==")));

            u8[] text = "una línea que se repite ".Repeat(2000).Units();
            u8[] packed = GZip.Compress(text);
            Console.WriteLine("gzip " + (packed.Length < text.Length / 20) + " " + (new String<u8>(GZip.Decompress(packed, text.Length)) == new String<u8>(text)));
            Try("over the limit", () => GZip.Decompress(packed, 1000));
            packed[packed.Length - 6] = (u8)(packed[packed.Length - 6] ^ 1);
            Try("a wrong checksum", () => GZip.Decompress(packed, text.Length));

            JsonValue numbers = JsonValue.Parse("[9223372036854775807,-9223372036854775808]");
            Console.WriteLine(numbers.At(0).AsInteger + " " + numbers.At(1).AsInteger + " " + numbers.ToString());
            Uri address = Uri.Parse("https://Antril.org:8443/a/b?x=1#f");
            Console.WriteLine(address.Host + " " + address.Port + " " + address.Resolve("../d?y=2"));

            str root = Path.Combine(Environment.ProgramDirectory, "files");
            if (Directory.Exists(root))
                Directory.Delete(root, true);
            Directory.CreateDirectory(root + "/a/ñ");
            File.WriteAllText(root + "/a/1.txt", "uno");
            File.WriteAllText(root + "/a/ñ/2.txt", "dos!");
            Try("copy over", () => File.Copy(root + "/a/1.txt", root + "/a/ñ/2.txt"));
            Try("copy over, asked", () => File.Copy(root + "/a/1.txt", root + "/a/ñ/2.txt", true));
            File.Move(root + "/a/1.txt", root + "/3.txt");
            Console.WriteLine("files " + Directory.GetAllFiles(root).Count + " length " + File.GetLength(root + "/a/ñ/2.txt") + " " + File.Exists(root + "/a/1.txt"));

            // A file replaced while another reads it, and eight threads that open files at once.
            FileStream open = new FileStream(root + "/3.txt", FileMode.Open);
            File.WriteAllText(root + "/new.txt", "nuevo");
            File.Move(root + "/new.txt", root + "/3.txt", true);
            open.Close();
            Console.WriteLine(File.ReadAllText(root + "/3.txt"));
            AtomicI64 wrong = new AtomicI64();
            List<Thread> threads = new List<Thread>();
            loop (i32 t = 0..8)
            {
                i32 me = t;
                File.WriteAllText(root + "/t" + me, (me + "").Repeat(3000));
                Thread thread = new Thread(() =>
                {
                    loop (i32 i = 0..1000)
                    {
                        try
                        {
                            str got = File.ReadAllText(root + "/t" + me);
                            if (got.Length != 3000 || got[0] != '0' + me)
                                wrong.Add(1);
                        }
                        catch (Exception e)
                        {
                            wrong.Add(1);
                        }
                    }
                });
                threads.Add(thread);
            }
            loop (Thread one in threads)
                one.Start();
            loop (Thread one in threads)
                one.Join();
            Console.WriteLine("wrong " + wrong.Load());
            Directory.Delete(root, true);
            Console.WriteLine("left " + Directory.Exists(root));
            return 0;
        }
        """;

    private const string Texts = """
        import System;
        import System.IO;
        import System.Net.Mail;
        import System.Text.Markdown;

        Main() : i32
        {
            Console.WriteLine(MarkdownText.ToHtml("# Hola *ñ*\n\n- [x] a\n- b\n\n| a | b |\n|---|--:|\n| 1 | `2` |\n", MarkdownOptions.ForOwn()));
            Console.WriteLine(MarkdownText.ToHtml("<script>x</script> [a](javascript:x) **b**", MarkdownOptions.ForVisitors()));

            MailMessage mail = new MailMessage("Sitio <no-reply@example.org>", "Íñigo <i@example.com>", "Confirmá", "Hola\n.\nfin");
            str server = Environment.GetEnvironmentVariable("MAIL_PORT") ?? "0";
            SmtpClient client = new SmtpClient("127.0.0.1", Int32.Parse(server));
            client.Security = SmtpSecurity.None;
            client.Timeout = 10000;
            client.Send(mail);
            Console.WriteLine("sent");
            try
            {
                new MailMessage("a@b.c", "d@e.f", "x\r\nBcc: z@z.z", "y").ToString();
                Console.WriteLine("header taken");
            }
            catch (Exception e)
            {
                Console.WriteLine("header refused");
            }
            return 0;
        }
        """;

    private const string Colors = """
        import System;
        import System.Diagnostics;
        import System.IO;
        import System.Net;
        import System.Text;

        Larva(str arguments) : JsonValue
        {
            ProcessResult answer = Process.Run(new ProcessStartInfo("dotnet", "\"" + (Environment.GetEnvironmentVariable("LARVA_CLI") ?? "") + "\" " + arguments), TimeSpan.FromSeconds((i64)60));
            if (answer.ExitCode != 0)
                throw new InvalidOperationException(answer.Error);
            return JsonValue.Parse(answer.Output);
        }

        Field(JsonValue from, str key) : JsonValue => from.TryGet(key) ?? JsonValue.Parse("null");

        Color(str text) : str
        {
            File.WriteAllText("sample.ant", text);
            JsonValue tokens = Field(Larva("tokens sample.ant").At(0), "tokens");
            StringBuilder html = new StringBuilder();
            i32 at = 0;
            loop (i32 i = 0..tokens.Count)
            {
                JsonValue token = tokens.At(i);
                i32 start = (i32)Field(token, "start").AsInteger;
                i32 length = (i32)Field(token, "length").AsInteger;
                html.Append(WebUtility.HtmlEncode(text.Substring(at, start - at)));
                str part = WebUtility.HtmlEncode(text.Substring(start, length));
                html.Append(Field(token, "class").IsNull ? part : "<span class=\"tk-" + Field(token, "class").AsString + "\">" + part + "</span>");
                at = start + length;
            }
            html.Append(WebUtility.HtmlEncode(text.Substring(at)));
            return html.ToString();
        }

        Main() : i32
        {
            Console.WriteLine(Color("return \"ñ<\" + 1; // fin"));
            JsonValue types = Field(Larva("types --json --public System.Collections"), "types");
            loop (i32 i = 0..types.Count)
                if (Field(types.At(i), "name").AsString == "List")
                    Console.WriteLine(Field(types.At(i), "declaration").AsString + " " + (Field(types.At(i), "members").Count > 10));
            return 0;
        }
        """;

    private const string GitHub = """
        import System;
        import System.Collections;
        import System.Net;
        import System.Security.Cryptography;
        import System.Text;
        import System.Web.Server;

        // GitHub, as far as a site that signs in with it sees: the code exchange and the user.
        GitHub() : WebApp
        {
            WebApp app = new WebApp();
            app.Post("/login/oauth/access_token", c =>
            {
                WebForm form = c.Request.Form;
                if ((form.TryGet("client_secret") ?? "") != "secret" || (form.TryGet("code") ?? "") != "the-code")
                    c.Response.Json("{\"error\":\"bad_verification_code\",\"error_description\":\"The code is wrong.\"}");
                else
                    c.Response.Json("{\"access_token\":\"gho_x\",\"scope\":\"read:user\"}");
            });
            app.Get("/user", c =>
            {
                if ((c.Request.Headers.TryGet("Authorization") ?? "") != "Bearer gho_x")
                    throw new HttpException(401, "who?");
                c.Response.Json("{\"id\":9007199254740993,\"login\":\"ana\",\"name\":\"Ana Ñ\"}");
            });
            return app;
        }

        Field(JsonValue from, str key) : str => from.TryGet(key) is JsonValue found && !found.IsNull ? found.AsString : "";

        // The site: away to GitHub with a state in a protected cookie, and back with it.
        Site(str github, func<str> : str own) : WebApp
        {
            DataProtector keys = DataProtector.Ephemeral();
            DataProtector states = keys.For("github-state");
            SignIn signIn = new SignIn(keys);
            WebApp app = new WebApp();
            app.Use((c, next) => { signIn.Read(c); next(); });
            app.Get("/", c => c.Response.Text(c.User is WebUser user ? user.Id + " " + user.Name : "nobody"));
            app.Get("/github", c =>
            {
                str state = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
                WebCookie cookie = new WebCookie("state", states.Protect(state, 600));
                cookie.MaxAge = 600;
                c.Response.SetCookie(cookie);
                c.Response.Redirect(github + "/login/oauth/authorize?client_id=id&redirect_uri=" + WebUtility.UrlEncode(own("/github/back")) + "&state=" + state);
            });
            app.Get("/github/back", c =>
            {
                str expected = states.Unprotect(c.Request.Cookie("state") ?? "") ?? "";
                c.Response.DeleteCookie("state");
                str state = (c.Request.Query.TryGet("state") ?? "");
                if (expected.Length == 0 || !CryptographicOperations.FixedTimeEquals(expected.Units(), state.Units()))
                    throw new HttpException(400, "not asked here");
                Dictionary<str, str> fields = new Dictionary<str, str>();
                fields.Set("client_id", "id");
                fields.Set("client_secret", "secret");
                fields.Set("code", (c.Request.Query.TryGet("code") ?? ""));
                JsonValue answer = JsonValue.Parse(HttpClient.Send(new HttpRequest("POST", github + "/login/oauth/access_token").Form(fields).With("Accept", "application/json")).Body);
                if (Field(answer, "error").Length > 0)
                    throw new HttpException(502, Field(answer, "error_description"));
                HttpResponse who = HttpClient.Send(new HttpRequest("GET", github + "/user").With("Authorization", "Bearer " + Field(answer, "access_token")));
                JsonValue user = JsonValue.Parse(who.Body);
                signIn.In(c, new WebUser(user.TryGet("id") is JsonValue id ? id.AsInteger + "" : "", Field(user, "name")), true);
                c.Response.Redirect("/");
            });
            return app;
        }

        // A browser's cookies, one `name=value` each.
        Visit(str url, Dictionary<str, str> jar) : HttpResponse
        {
            HttpRequest request = new HttpRequest("GET", url);
            request.MaxRedirects = 0;
            str cookies = "";
            loop (str name in jar.Keys())
                cookies = cookies + (cookies.Length > 0 ? "; " : "") + name + "=" + jar.Get(name);
            if (cookies.Length > 0)
                request.With("Cookie", cookies);
            HttpResponse answer = HttpClient.Send(request);
            loop (i32 i = 0..answer.Headers.Count)
            {
                if (answer.Headers.NameAt(i).ToLower() != "set-cookie")
                    continue;
                str cookie = answer.Headers.ValueAt(i).Split(";")[0];
                i32 at = cookie.IndexOf("=");
                jar.Set(cookie.Substring(0, at), cookie.Substring(at + 1));
            }
            return answer;
        }

        Main() : i32
        {
            WebApp github = GitHub();
            HttpServer far = new HttpServer(c => github.Handle(c));
            str base = "http://127.0.0.1:" + far.Listen("127.0.0.1", 0);
            far.Start();
            i32 port = 0;
            WebApp site = Site(base, path => "http://127.0.0.1:" + port + path);
            HttpServer near = new HttpServer(c => site.Handle(c));
            port = near.Listen("127.0.0.1", 0);
            near.Start();
            str home = "http://127.0.0.1:" + port;

            Dictionary<str, str> jar = new Dictionary<str, str>();
            Console.WriteLine(Visit(home + "/", jar).Body);
            Uri away = Uri.Parse((Visit(home + "/github", jar).Headers.TryGet("Location") ?? ""));
            Console.WriteLine(away.Path + " " + (away.Query.IndexOf("redirect_uri=http%3A%2F%2F127.0.0.1%3A" + port + "%2Fgithub%2Fback") > 0));
            str state = away.Query.Substring(away.Query.IndexOf("&state=") + 7);
            Console.WriteLine("without its cookie " + Visit(home + "/github/back?code=the-code&state=" + state, new Dictionary<str, str>()).Status);
            Dictionary<str, str> other = new Dictionary<str, str>();
            Visit(home + "/github", other);
            Console.WriteLine("another's state " + Visit(home + "/github/back?code=the-code&state=" + state, other).Status);
            Visit(home + "/github", other);
            Console.WriteLine("back " + Visit(home + "/github/back?code=the-code&state=" + state, jar).Status);
            Console.WriteLine(Visit(home + "/", jar).Body);
            Uri again = Uri.Parse((Visit(home + "/github", jar).Headers.TryGet("Location") ?? ""));
            Console.WriteLine("a wrong code " + Visit(home + "/github/back?code=x&state=" + again.Query.Substring(again.Query.IndexOf("&state=") + 7), jar).Status);
            near.Stop(1000);
            far.Stop(1000);
            return 0;
        }
        """;

    private const string Programs = """
        import System;
        import System.Collections;
        import System.Diagnostics;
        import System.IO;
        import System.Net;
        import System.Threading;

        // What this program does when it starts itself.
        Child(str[] args) : i32
        {
            str what = args[0];
            if (what == "echo")
            {
                HandleStream input = new HandleStream(0, "input", true, false);
                HandleStream output = new HandleStream(1, "output", false, true);
                u8[] buffer = new u8[8192];
                loop (true)
                {
                    i32 n = input.Read(buffer, 0, buffer.Length);
                    if (n <= 0)
                        return 7;
                    output.Write(buffer, 0, n);
                }
            }
            if (what == "args")
            {
                loop (i32 i = 1..args.Length)
                    Console.WriteLine("[" + args[i] + "]");
                return 0;
            }
            if (what == "leave")
            {
                // Ends, and leaves another that holds its output.
                Console.WriteLine("left");
                ProcessStartInfo info = new ProcessStartInfo(Environment.ProcessPath, "sleep");
                info.MergeStandardError = true;
                Process.Start(info);
                return 0;
            }
            if (what == "sleep")
            {
                Console.Error.WriteLine("asleep");
                Thread.Sleep(TimeSpan.FromSeconds((i64)20));
            }
            return what == "end" ? 3 : 0;
        }

        Main(str[] args) : i32
        {
            if (args.Length > 0)
                return Child(args);
            str me = Environment.ProcessPath;

            // More than any pipe holds, both ways at once.
            str text = "0123456789abcdef".Repeat(1 << 17);
            ProcessResult echoed = Process.Run(new ProcessStartInfo(me, "echo"), TimeSpan.FromSeconds((i64)60), text);
            Console.WriteLine("echo " + (echoed.Output == text) + " " + echoed.ExitCode + " " + echoed.TimedOut);

            // One that never reads what it is sent: its time counts all the same.
            i64 since = Environment.TickCount64;
            ProcessStartInfo deaf = new ProcessStartInfo(me, "sleep");
            deaf.RedirectStandardError = true;
            ProcessResult late = Process.Run(deaf, TimeSpan.FromMilliseconds((i64)1500), text);
            Console.WriteLine("deaf " + late.TimedOut + " " + (Environment.TickCount64 - since < 12000) + " " + late.Error.Trim());

            List<str> words = new List<str>();
            words.Add("a b");
            words.Add("it's $HOME; \"x\\");
            words.Add("");
            words.Add("ñ*");
            words.Insert(0, "args");
            Console.WriteLine(Process.Run(me, ProcessStartInfo.Join(words)).Output.Replace("\r", "").Trim());

            // It ended, what it started did not: killed with it, and what was written is there.
            since = Environment.TickCount64;
            ProcessStartInfo tree = new ProcessStartInfo(me, "leave");
            tree.KillTree = true;
            ProcessResult left = Process.Run(tree, TimeSpan.FromMilliseconds((i64)3000));
            Console.WriteLine("tree " + left.Output.Trim() + " " + (Environment.TickCount64 - since < 12000));

            // Eight threads that wait for the same program are told the same.
            Process waited = Process.Start(me, "end");
            AtomicI64 codes = new AtomicI64();
            List<Thread> threads = new List<Thread>();
            loop (i32 i = 0..8)
            {
                Thread thread = new Thread(() => { if (waited.PollExit(TimeSpan.FromMilliseconds(20000))) codes.Add(1); });
                thread.Start();
                threads.Add(thread);
            }
            loop (Thread one in threads)
                one.Join();
            Console.WriteLine("waited " + codes.Load() + " " + waited.WaitForExit());

            // Writing to one that has ended is an error, not this program's end.
            ProcessStartInfo gone = new ProcessStartInfo(me, "end");
            gone.RedirectStandardInput = true;
            Process ended = Process.Start(gone);
            ended.PollExit(TimeSpan.FromMilliseconds(20000));
            str wrote = "written";
            try { ended.StandardInput.Write(text.Units(), 0, text.Length); } catch (IOException e) { wrote = "refused"; }
            Console.WriteLine("to nobody " + wrote);

            // A pipe of a program let go of is not the next one's.
            ProcessStartInfo first = new ProcessStartInfo(me, "end");
            first.RedirectStandardError = true;
            Process old = Process.Start(first);
            HandleStream oldError = old.StandardError;
            old.Close();
            first.Arguments = "sleep";
            Process next = Process.Start(first);
            str read = "read";
            try { read = "read " + oldError.Read(new u8[10], 0, 10); } catch (IOException e) { read = "refused"; }
            Console.WriteLine("an old pipe " + read);

            // Closed by one thread while another reads it: the reader is told.
            AtomicI64 told = new AtomicI64();
            Thread reader = new Thread(() =>
            {
                try { next.Output.Read(new u8[10], 0, 10); told.Add(1); } catch (IOException e) { told.Add(1); }
            });
            reader.Start();
            Thread.Sleep(TimeSpan.FromMilliseconds(200));
            next.Kill();
            next.Close();
            Console.WriteLine("told " + reader.Join(TimeSpan.FromMilliseconds(10000)) + " " + told.Load());

            try { new TcpListener("127.0.0.1\0", 0); Console.WriteLine("listens"); } catch (Exception e) { Console.WriteLine("no address"); }
            File.WriteAllText("from.txt", "1");
            File.WriteAllText("to.txt", "2");
            str moved = "moved";
            try { File.Move("from.txt", "to.txt"); } catch (IOException e) { moved = "kept"; }
            Console.WriteLine("over another " + moved + " " + File.ReadAllText("to.txt"));
            File.Move("from.txt", "new.txt");
            Console.WriteLine("to nothing " + File.Exists("from.txt") + " " + File.ReadAllText("new.txt"));
            File.Delete("new.txt");
            File.Delete("to.txt");
            return 0;
        }
        """;

    private const string Edges = """
        import System;
        import System.IO;
        import System.IO.Compression;
        import System.Net;
        import System.Text;
        import System.Text.Markdown;
        import System.Web.Server;

        Refused(func<> act) : str
        {
            try { act(); } catch (Exception e) { return "refused"; }
            return "taken";
        }

        Main() : i32
        {
            // A whole number is one however it is written; a fraction an f64 does not show is none.
            JsonValue numbers = JsonValue.Parse("[9007199254740993.0, 1e18, 25.50e2, -9223372036854775808.0]");
            Console.WriteLine(numbers.At(0).AsInteger + " " + numbers.At(1).AsInteger + " " + numbers.At(2).AsInteger + " " + numbers.At(3).AsInteger);
            Console.WriteLine("fraction " + Refused(() => { i64 n = JsonValue.Parse("1.00000000000000000001").AsInteger; }));

            // Time that grows with the square of the text would take minutes here.
            i64 since = Environment.TickCount64;
            Console.WriteLine(WebUtility.HtmlDecode("&".Repeat(300000)).Length + " " + WebUtility.HtmlDecode("&lt;&amp;&#241;"));
            MarkdownText.ToHtml("http://a" + ")".Repeat(60000), MarkdownOptions.ForVisitors());
            str wide = MarkdownText.ToHtml("|a".Repeat(3000) + "|\n" + "|-".Repeat(3000) + "|\n" + "|x|\n".Repeat(3000), MarkdownOptions.ForVisitors());
            Console.WriteLine("quick " + (Environment.TickCount64 - since < 20000) + " small " + (wide.Length < 5000000));
            MarkdownText.ToHtml("> [!NOTE\n> ] x", MarkdownOptions.ForVisitors());

            // A name that leads out of the folder.
            ZipWriter zip = new ZipWriter();
            zip.Add("a/b.txt", "uno".Units());
            u8[] packed = zip.ToArray();
            u8[] commented = new u8[packed.Length + 4];
            loop (i32 i = 0..packed.Length)
                commented[i] = packed[i];
            commented[packed.Length - 2] = 4;
            commented[packed.Length] = 0x50;
            commented[packed.Length + 1] = 0x4B;
            commented[packed.Length + 2] = 5;
            commented[packed.Length + 3] = 6;
            Console.WriteLine("zip " + new ZipArchive(commented).Entries.Count);

            // What signs in here is not sent to whom this one sends to.
            HttpServer other = new HttpServer(c => c.Response.Text("[" + (c.Request.Headers.TryGet("Authorization") ?? "") + (c.Request.Headers.TryGet("X-Key") ?? "") + "] " + (c.Request.Headers.TryGet("Accept") ?? "")));
            str far = "http://127.0.0.1:" + other.Listen("127.0.0.1", 0);
            other.Start();
            HttpServer server = new HttpServer(c =>
            {
                if (c.Request.Path == "/away")
                    c.Response.Redirect(far + "/");
                else if (c.Request.Path == "/here")
                    c.Response.Redirect("/");
                else
                    c.Response.Text("[" + (c.Request.Headers.TryGet("Authorization") ?? "") + "]");
            });
            str near = "http://127.0.0.1:" + server.Listen("127.0.0.1", 0);
            server.Start();
            Console.WriteLine(HttpClient.Send(new HttpRequest("GET", near + "/away").With("Authorization", "secret").With("X-Key", "k").With("Accept", "text/plain")).Body);
            Console.WriteLine(HttpClient.Send(new HttpRequest("GET", near + "/here").With("Authorization", "secret")).Body);
            server.Stop(1000);
            other.Stop(1000);
            return 0;
        }
        """;

    private const string Limits = """
        import System;
        import System.Collections;
        import System.Data;
        import System.Data.Sqlite;
        import System.IO;
        import System.IO.Compression;
        import System.Net;
        import System.Text;
        import System.Text.Markdown;
        import System.Threading;
        import System.Web.Server;

        Refused(func<> act) : str
        {
            try { act(); } catch (Exception e) { return "refused"; }
            return "taken";
        }

        Main() : i32
        {
            str folder = "limits-" + Environment.TickCount64;
            Directory.CreateDirectory(folder + "/in/deep/");
            File.WriteAllText(folder + "/in/deep/a.txt", "a");
            Directory.Delete(folder + "/in/", true);
            Console.WriteLine("in " + Directory.Exists(folder + "/in"));

            // A pool: no room, closed, and a connection that comes back in a transaction, with a statement halfway.
            str path = folder + "/a.db";
            Console.WriteLine("no room " + Refused(() => { ConnectionPool none = new ConnectionPool(() => SqliteConnection.Open(path), 0); }));
            ConnectionPool pool = new ConnectionPool(() => SqliteConnection.Open(path), 2);
            List<Command> kept = new List<Command>();
            pool.Use(db =>
            {
                db.Execute("CREATE TABLE t (n INTEGER)");
                db.Execute("INSERT INTO t VALUES (1), (2)");
                db.Execute("BEGIN IMMEDIATE");
                db.Execute("INSERT INTO t VALUES (3)");
                Command half = db.Prepare("SELECT n FROM t");
                half.Step();
                kept.Add(half);
            });
            pool.Use(db =>
            {
                db.Execute("INSERT INTO t VALUES (4)");
                Console.WriteLine("rows " + db.QueryI64("SELECT count(*) FROM t", 0));
            });
            kept[0].Close();
            Console.WriteLine("its error " + Refused(() => pool.Use(db => { db.Execute("nothing"); })));
            pool.Close();
            Console.WriteLine("closed " + Refused(() => pool.Use(db => { })));
            Directory.Delete(folder, true);

            // Time and room that grow with the square of the text, or with what the text says of itself.
            i64 since = Environment.TickCount64;
            StringBuilder ticks = new StringBuilder();
            loop (i32 i = 1..900)
                ticks.Append("`".Repeat(i)).Append(" ");
            ticks.Append("x".Repeat(500000));
            MarkdownText.ToHtml(ticks.ToString(), MarkdownOptions.ForVisitors());
            MarkdownText.ToHtml("[a]: b\n".Repeat(40000), MarkdownOptions.ForVisitors());
            MarkdownText.ToHtml("a | b\n:-\n".Repeat(20000), MarkdownOptions.ForVisitors());
            Console.WriteLine("quick " + (Environment.TickCount64 - since < 20000));
            Console.Write(MarkdownText.ToHtml("[a]: /x\n[b]: /y 'z'\nx [a] [b] ``c`` ```d\n\n| p | `q\\|r` |\n| - | - |\n| ``s | t |\n", MarkdownOptions.ForVisitors()));
            Console.WriteLine("fields " + Refused(() => { WebFields.Parse("&".Repeat(3000000) + "a=1"); }) + " " + WebFields.Parse("&&a=1&&b=2&").Count + " " + Refused(() => { WebFields.Parse("a&".Repeat(5000)); }));
            Console.WriteLine("limit " + Refused(() => { Deflate.Decompress(Deflate.Compress("a".Repeat(100000).Units()), 1000); }) + " " + Deflate.Decompress(Deflate.Compress("a".Repeat(100000).Units()), 100000).Length);

            // An answer longer or shorter than it said; many connections, one after another.
            HttpServer server = new HttpServer(c =>
            {
                if (c.Request.Path == "/ok")
                {
                    c.Response.Text("ok");
                    return;
                }
                c.Response.Start(5);
                c.Response.Write(c.Request.Path == "/long" ? "1234567" : c.Request.Path == "/short" ? "12" : "12345");
            });
            server.Log = s => { };
            str near = "http://127.0.0.1:" + server.Listen("127.0.0.1", 0);
            server.Start();
            Console.WriteLine("said " + HttpClient.Send(new HttpRequest("GET", near + "/exact")).Body + " " + Refused(() => { HttpClient.Send(new HttpRequest("GET", near + "/long")); })
                + " " + Refused(() => { HttpClient.Send(new HttpRequest("GET", near + "/short")); }));
            i32 good = 0;
            loop (i32 i = 0..300)
                if (HttpClient.Send(new HttpRequest("GET", near + "/ok")).Body == "ok")
                    good++;
            Console.WriteLine("good " + good);
            server.Stop(1000);

            // Emphasis inside emphasis, many times.
            str deep = MarkdownText.ToHtml("*a ".Repeat(20000) + "b*".Repeat(20000) + "\n\n" + "![".Repeat(10000) + "x" + "](y)".Repeat(10000) + "\n\n*a **b** c*\n", MarkdownOptions.ForVisitors());
            Console.WriteLine("deep " + deep.Contains("<em>a <em>a ") + " " + deep.EndsWith("<p><em>a <strong>b</strong> c</em></p>\n") + " " + (Environment.TickCount64 - since < 30000));
            return 0;
        }
        """;

    private const string Secure = """
        import System;
        import System.IO;
        import System.Net;
        import System.Net.Security;
        import System.Threading;
        import System.Web.Server;

        // Takes what one end says to the other until it ends.
        Pump(Stream from, Stream to)
        {
            u8[] buffer = new u8[8192];
            try
            {
                loop (true)
                {
                    i32 n = from.Read(buffer, 0, buffer.Length);
                    if (n <= 0)
                        return;
                    to.Write(buffer, 0, n);
                    to.Flush();
                }
            }
            catch (IOException e) { }
        }

        // A way to the server that sends the client's first message in records of 100 bytes, each on its own.
        Splitting(i32 port) : i32
        {
            TcpListener listener = new TcpListener("127.0.0.1", 0);
            Thread thread = new Thread(() =>
            {
                TcpClient client = listener.Accept();
                TcpClient server = TcpClient.Connect("127.0.0.1", port);
                u8[] head = new u8[5];
                client.Stream.ReadExactly(head, 0, 5);
                u8[] message = new u8[(i32)head[3] << 8 | (i32)head[4]];
                client.Stream.ReadExactly(message, 0, message.Length);
                loop (i32 at = 0; at < message.Length; at += 100)
                {
                    i32 size = message.Length - at < 100 ? message.Length - at : 100;
                    u8[] record = new u8[5 + size];
                    Array.Copy(head, 0, record, 0, 3);
                    record[4] = (u8)size;
                    Array.Copy(message, at, record, 5, size);
                    server.Stream.Write(record, 0, record.Length);
                    server.Stream.Flush();
                }
                Thread back = new Thread(() => Pump(server.Stream, client.Stream));
                back.Start();
                Pump(client.Stream, server.Stream);
                server.Close();
                back.Join();
                client.Close();
            });
            thread.Start();
            return listener.Port;
        }

        Ask(str url, TlsCertificate? trusted) : str
        {
            try
            {
                HttpRequest request = new HttpRequest("GET", url);
                request.Trusted = trusted;
                return HttpClient.Send(request).Body;
            }
            catch (Exception e) { return "refused"; }
        }

        Main() : i32
        {
            str pem = TlsCertificate.SelfSigned("localhost", 30);
            str otherPem = TlsCertificate.SelfSigned("localhost", 30);
            TlsCertificate first = TlsCertificate.FromPem(pem, pem);
            TlsCertificate again = TlsCertificate.FromPem(pem, pem);
            TlsCertificate other = TlsCertificate.FromPem(otherPem, otherPem);
            TlsCertificate trusted = TlsCertificate.Public(pem);
            HttpServer server = new HttpServer(c => c.Response.Text((c.Request.IsHttps ? "over TLS " : "in the clear ") + "ñ".Repeat(20000).Length));
            i32 one = server.ListenTls("127.0.0.1", 0, again);
            i32 two = server.ListenTls("127.0.0.1", 0, other);
            server.Start();
            str at = "https://localhost:" + one + "/";
            Console.WriteLine(Ask(at, trusted));
            Console.WriteLine("nobody vouches for it " + Ask(at, null));
            Console.WriteLine("another's " + Ask(at, TlsCertificate.Public(otherPem)));
            Console.WriteLine("each address its own " + Ask("https://localhost:" + two + "/", TlsCertificate.Public(otherPem)));
            Console.WriteLine("in pieces " + Ask("https://localhost:" + Splitting(one) + "/", trusted));
            first.Dispose();
            Console.WriteLine("the same key still in use " + Ask(at, trusted));
            Console.WriteLine("in the clear " + Ask("http://localhost:" + one + "/", trusted));
            server.Stop(1000);
            return 0;
        }
        """;

    private const string BothWays = """
        import System;
        import System.IO;
        import System.Net;
        import System.Net.Security;
        import System.Threading;

        const i32 Size = 6000000;

        // Writes Size bytes in pieces of many sizes.
        Say(Stream to, u8 first)
        {
            u8[] piece = new u8[40000];
            i32 sent = 0;
            i32 turn = 0;
            loop (sent < Size)
            {
                i32 n = 1 + turn * 7919 % 40000;
                if (n > Size - sent)
                    n = Size - sent;
                loop (i32 i = 0..n)
                    piece[i] = (u8)(first + (sent + i) % 251);
                to.Write(piece, 0, n);
                sent += n;
                turn++;
            }
            to.Flush();
        }

        // Reads Size bytes: whether they are the ones Say writes.
        Heard(Stream from, u8 first) : bool
        {
            u8[] piece = new u8[30000];
            i32 read = 0;
            loop (read < Size)
            {
                i32 n = from.Read(piece, 0, piece.Length < Size - read ? piece.Length : Size - read);
                if (n <= 0)
                    return false;
                loop (i32 i = 0..n)
                    if (piece[i] != (u8)(first + (read + i) % 251))
                        return false;
                read += n;
            }
            return true;
        }

        // Both write before they read: each end's writes wait for the other's reads.
        Talk(TlsStream stream, u8 mine, u8 theirs) : bool
        {
            bool heard = false;
            Thread reader = new Thread(() => { heard = Heard(stream, theirs); });
            reader.Start();
            Say(stream, mine);
            reader.Join();
            return heard;
        }

        Why(func what) : str
        {
            try { what(); }
            catch (TlsException e) { return "refused"; }
            return "taken";
        }

        Main(str[] args) : i32
        {
            if (args.Length > 1)
            {
                // With the certificate among the system's authorities: its own name is right, and another is not.
                str ours = File.ReadAllText(args[0]);
                TlsCertificate own = TlsCertificate.FromPem(ours, ours);
                loop (str host in ["localhost", "example.org", "127.0.0.1", "db1", ".localhost", ""])
                {
                    TcpListener at = new TcpListener("127.0.0.1", 0);
                    Thread answering = new Thread(() => { Why(() => { TlsStream.Server(at.Accept().Stream, own).Close(); }); });
                    answering.Start();
                    Console.WriteLine(host + " " + Why(() => { TlsStream.Client(TcpClient.Connect("127.0.0.1", at.Port).Stream, host).Close(); }));
                    answering.Join();
                }
                return 0;
            }
            str pem = TlsCertificate.SelfSigned("localhost", 30);
            if (args.Length == 1)
            {
                File.WriteAllText(args[0], pem);
                return 0;
            }
            TlsCertificate certificate = TlsCertificate.FromPem(pem, pem);
            TcpListener listener = new TcpListener("127.0.0.1", 0);
            Thread server = new Thread(() =>
            {
                TlsStream stream = TlsStream.Server(listener.Accept().Stream, name => name == "localhost" ? certificate : null);
                Console.WriteLine("the server heard " + Talk(stream, 1, 2));
                u8[] one = new u8[1];
                i32 more = stream.Read(one, 0, 1);
                Console.WriteLine("then " + more + " and a goodbye " + stream.Finished);
                stream.Close();
                // A client that leaves without a word.
                TlsStream second = TlsStream.Server(listener.Accept().Stream, certificate);
                try { Console.WriteLine("cut " + second.Read(one, 0, 1) + " " + second.Finished); }
                catch (IOException e) { Console.WriteLine("cut 0 " + second.Finished); }
                second.Close();
                // One that leaves after the header of a record.
                TlsStream third = TlsStream.Server(listener.Accept().Stream, certificate);
                third.Write(one, 0, 1);
                third.Flush();
                try { Console.WriteLine("half a record " + third.Read(one, 0, 1)); }
                catch (TlsException e) { Console.WriteLine("half a record " + e.Message); }
                third.Close();
            });
            server.Start();
            TlsStream client = TlsStream.Client(TcpClient.Connect("127.0.0.1", listener.Port).Stream, "localhost", TlsCertificate.Public(pem));
            bool heard = Talk(client, 2, 1);
            Thread.Sleep(TimeSpan.FromMilliseconds(100));
            Console.WriteLine("the client heard " + heard + " over " + (client.Protocol == "TLS 1.2" || client.Protocol == "TLS 1.3"));
            client.Close();
            TcpClient raw = TcpClient.Connect("127.0.0.1", listener.Port);
            TlsStream.Client(raw.Stream, "localhost", TlsCertificate.Public(pem));
            raw.Close();
            raw = TcpClient.Connect("127.0.0.1", listener.Port);
            TlsStream.Client(raw.Stream, "localhost", TlsCertificate.Public(pem)).Read(new u8[1], 0, 1);
            u8[] header = [23, 3, 3, 0, 50];
            raw.Stream.Write(header, 0, 5);
            raw.Stream.Flush();
            raw.Close();
            server.Join();
            Console.WriteLine("done");
            return 0;
        }
        """;

    private const string Connections = """
        import System;
        import System.Collections;
        import System.IO;
        import System.Net;
        import System.Text;
        import System.Threading;
        import System.Threading.Tasks;
        import System.Web.Server;

        // A server that says which connection and which of its requests each one is, and closes when asked to.
        class Counting
        {
            public:
                i32 Connections;
                TcpListener Listener;

                new() { Listener = TcpListener.Loopback(0); }

                One(TcpClient client, i32 number)
                {
                    try
                    {
                        StreamReader reader = new StreamReader(client.Stream);
                        i32 request = 0;
                        loop (true)
                        {
                            if (reader.ReadLine() is not str line)
                                break;
                            loop (reader.ReadLine() is str header && header.Length > 0) { }
                            request++;
                            str body = number + "." + request;
                            bool cut = line.Contains("/cut");
                            client.Write("HTTP/1.1 200 OK\r\nContent-Length: " + body.Length + (line.Contains("/close") ? "\r\nConnection: close" : "") + "\r\n\r\n" + body);
                            if (cut)
                                break; // without a word, after answering
                        }
                    }
                    catch (IOException e) { }
                    client.Close();
                }

                Serve(i32 count)
                {
                    loop (i32 i = 0..count)
                    {
                        TcpClient client = Listener.Accept();
                        i32 number = ++Connections;
                        new Thread(() => One(client, number)).Start();
                    }
                }
        }

        // A stream that does not know its length.
        class Drip : Stream
        {
            i32 left;
            public:
                new(i32 size) { left = size; }
                override bool CanRead { get => true; }
                override Read(u8[] buffer, i32 offset, i32 count) : i32
                {
                    i32 n = Math.Min(Math.Min(count, left), 777);
                    loop (i32 i = 0..n)
                        buffer[offset + i] = (u8)(65 + (left - i) % 26);
                    left -= n;
                    return n;
                }
        }

        Main()
        {
            Counting counting = new Counting();
            new Thread(() => counting.Serve(4)).Start();
            str raw = "http://127.0.0.1:" + counting.Listener.Port;
            Console.WriteLine("kept " + HttpClient.Get(raw + "/a").Body + " " + HttpClient.Get(raw + "/b").Body + " " + HttpClient.Get(raw + "/cut").Body);
            Thread.Sleep(TimeSpan.FromMilliseconds(50));
            Console.WriteLine("closed by the server " + HttpClient.Get(raw + "/c").Body + " " + HttpClient.Get(raw + "/close").Body + " " + HttpClient.Get(raw + "/d").Body);
            Console.WriteLine("asked to close " + HttpClient.Send(new HttpRequest("GET", raw + "/e").With("Connection", "close")).Body);

            HttpServer server = new HttpServer(c =>
            {
                if (c.Request.Path == "/thread")
                    c.Response.Text("" + Thread.CurrentId);
                else if (c.Request.Path == "/slow")
                {
                    Thread.Sleep(TimeSpan.FromMilliseconds(200));
                    c.Response.Text("slow");
                }
                else if (c.Request.Path == "/away")
                    c.Response.Redirect("/size", 307);
                else if (c.Request.Path == "/size")
                {
                    u8[] body = c.Request.ReadBytes();
                    i64 sum = 0;
                    loop (u8 b in body)
                        sum += b;
                    c.Response.Text(body.Length + " " + sum + " " + (c.Request.Headers.TryGet("Content-Length") ?? "chunked"));
                }
                else
                {
                    StringBuilder all = new StringBuilder();
                    all.Append(c.Request.Form.Get("name"));
                    loop (WebFile file in c.Request.Form.Files)
                        all.Append(" [" + file.Name + " " + file.FileName + " " + file.ContentType + " " + file.Content.Length + "]");
                    c.Response.Text(all.ToString());
                }
            });
            server.Log = s => Console.WriteLine(s);
            i32 port = server.Listen("127.0.0.1", 0);
            server.Start();
            str near = "http://127.0.0.1:" + port;

            u8[] picture = new u8[100000];
            HttpForm form = new HttpForm().Add("name", "Ana \"ñ\"\r\n2").AddFile("photo", "a \"b\".png", "image/png", picture).AddFile("empty", "", "text/plain", new u8[0]);
            Console.WriteLine("form " + HttpClient.Send(new HttpRequest("POST", near + "/form").Form(form)).Body.Replace("\r\n", "|"));
            Console.WriteLine("chunks " + HttpClient.Send(new HttpRequest("POST", near + "/size").Content("text/plain", new Drip(50000))).Body);
            MemoryStream known = new MemoryStream();
            known.Write("skip this".Units());
            known.Position = 5;
            Console.WriteLine("known " + HttpClient.Send(new HttpRequest("POST", near + "/size").Content("text/plain", known)).Body);
            known.Position = 5;
            Console.WriteLine("sent again " + HttpClient.Send(new HttpRequest("POST", near + "/away").Content("text/plain", known)).Body);
            // With both, the one read as it is sent is the body.
            known.Position = 5;
            HttpRequest two = new HttpRequest("POST", near + "/size").Content("text/plain", known);
            two.Body = "another one".Units();
            Console.WriteLine("read as sent " + HttpClient.Send(two).Body);
            Console.WriteLine("not twice " + HttpClient.Send(new HttpRequest("POST", near + "/away").Content("text/plain", new Drip(10))).Status);

            // Many connections with nothing to say take no thread: a few answer them all, and the slow ones do not hold the rest.
            List<TcpClient> idle = new List<TcpClient>();
            List<str> threads = new List<str>();
            loop (i32 turn = 0..2)
                loop (i32 i = 0..300)
                {
                    if (turn == 0)
                        idle.Add(TcpClient.Connect("127.0.0.1", port));
                    idle[i].Write("GET /thread HTTP/1.1\r\nHost: x\r\n\r\n");
                    StreamReader reader = new StreamReader(idle[i].Stream);
                    i32 length = 0;
                    loop (reader.ReadLine() is str header && header.Length > 0)
                        if (header.ToLower().StartsWith("content-length:"))
                            length = Int32.Parse(header.Substring(15).Trim());
                    str who = "";
                    loop (i32 k = 0..length)
                        who = who + reader.Read();
                    if (!threads.Contains(who))
                        threads.Add(who);
                }
            Console.WriteLine("few threads " + (threads.Count < 20));
            i64 since = Environment.TickCount64;
            List<Task<HttpResponse>> slow = new List<Task<HttpResponse>>();
            loop (i32 i = 0..4)
                slow.Add(HttpClient.SendAsync(new HttpRequest("GET", near + "/slow")));
            i32 good = 0;
            loop (Task<HttpResponse> one in slow)
                if (one.Result.Body == "slow")
                    good++;
            Console.WriteLine("at once " + good + " " + (Environment.TickCount64 - since < 3000));
            // Two requests in one go, and half of one.
            TcpClient pipelined = TcpClient.Connect("127.0.0.1", port);
            pipelined.Write("GET /slow HTTP/1.1\r\nHost: x\r\n\r\nGET /slow HTTP/1.1\r\nHost: x\r\nConnection: close\r\n\r\n");
            str both = new StreamReader(pipelined.Stream).ReadToEnd();
            Console.WriteLine("in one go " + (both.Split("HTTP/1.1 200").Count - 1));
            // The idle ones are cut though their clients do not answer: it does not wait for the time it gives to the others.
            since = Environment.TickCount64;
            server.Stop(8000);
            Console.WriteLine("idle ones cut " + (Environment.TickCount64 - since < 4000));
            i32 ended = 0;
            loop (TcpClient one in idle)
            {
                try { if (one.Read(10).Length == 0) ended++; }
                catch (IOException e) { ended++; }
            }
            Console.WriteLine("stopped " + ended);
        }
        """;

    private static readonly string[] Backends = OperatingSystem.IsWindows() ? ["llvm", "x64"] : ["llvm"];

    /// <summary>Builds <paramref name="source"/> with a back end: the program, or null (a failed check).</summary>
    private string? Build(string name, string source, string backend, bool diagnostics = false)
    {
        string folder = TestEnvironment.TempFolder("web-" + name + "-" + backend);
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, name + ".ant"), exe = Path.Combine(folder, name + (OperatingSystem.IsWindows() ? ".exe" : ""));
        File.WriteAllText(file, source);
        var (code, text) = LarvaCommand.Run(diagnostics ? new Dictionary<string, string> { ["LARVA_DIAGNOSTICS"] = "1" } : null, folder, "build", "--borrowcheck", "enforce", "--backend", backend, "-o", exe, file);
        Check($"{backend}: {name} builds", code == 0 && File.Exists(exe), text.Trim());
        return code == 0 ? exe : null;
    }

    private void Same(string what, string printed, string expected) =>
        Check(what, printed.Replace("\r\n", "\n").TrimEnd() == expected.Replace("\r\n", "\n").TrimEnd(), printed);

    /// <summary>Freed memory is kept aside and filled (quarantine): a class's table collected while the program holds it ends the program.</summary>
    [Fact]
    public void A_long_lived_program_keeps_its_class_tables_and_gives_its_pins_back()
    {
        foreach (string backend in Backends)
        {
            if (Build("LongLived", LongLived, backend, diagnostics: true) is { } exe)
                Same($"{backend}: no class table freed, no object held by a pin", LarvaCommand.Execute(exe, new Dictionary<string, string> { ["LARVA_GC_QUARANTINE"] = "1" }), "pins given back\nvtables 0");
        }
    }

    /// <summary>The client keeps its connections, sends forms with files and bodies as they are read; the server's idle connections take no thread.</summary>
    [Fact]
    public void Http_connections_are_kept_and_wait_without_a_thread()
    {
        foreach (string backend in Backends)
        {
            if (Build("Connections", Connections, backend) is { } exe)
                Same($"{backend}: connections and bodies", LarvaCommand.Execute(exe), """
                    kept 1.1 1.2 1.3
                    closed by the server 2.1 2.2 3.1
                    asked to close 4.1
                    form Ana "ñ"|2 [photo a "b".png image/png 100000]
                    chunks 50000 3874978 chunked
                    known 4 440 4
                    sent again 4 440 4
                    read as sent 4 440 4
                    not twice 307
                    few threads true
                    at once 4 true
                    in one go 2
                    idle ones cut true
                    stopped 300
                    """);
        }
    }

    private const string PendingTimer = """
        import System;
        import System.Threading;
        import System.Threading.Tasks;
        Main()
        {
            Task pending = Task.Delay(TimeSpan.FromSeconds((i64)60));
            loop (i32 n = 0..2000)
            {
                i32 spins = n % 400;
                Task.Run(() => { Thread.SpinWait(spins); }).Wait();
            }
            Console.WriteLine("waited " + pending.IsCompleted);
        }
        """;

    /// <summary>A task that completes on another thread just before the scheduler goes to sleep until a timer: its wait ends, not the timer's.</summary>
    [Fact]
    public void A_pending_timer_does_not_hold_the_wait_for_another_task()
    {
        foreach (string backend in Backends)
        {
            if (Build("PendingTimer", PendingTimer, backend) is { } exe)
                Same($"{backend}: 2000 tasks waited for while a delay is pending", LarvaCommand.Execute(exe), "waited false");
        }
    }

    [Fact]
    public void Hashes_compression_JSON_addresses_and_files()
    {
        foreach (string backend in Backends)
        {
            if (Build("Tools", Tools, backend) is { } exe)
                Same($"{backend}: known answers", LarvaCommand.Execute(exe), """
                    ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad
                    ddaf35a193617aba
                    5bdcc146bf60754e6a042426089575c75a003f089d2739839dec58b964ec3843
                    YW50cmlsIMOx hola
                    gzip true true
                    over the limit refused
                    a wrong checksum refused
                    9223372036854775807 -9223372036854775808 [9223372036854775807,-9223372036854775808]
                    antril.org 8443 https://antril.org:8443/d?y=2
                    copy over refused
                    copy over, asked ok
                    files 2 length 3 false
                    nuevo
                    wrong 0
                    left false
                    """);
        }
    }

    /// <summary>Other programs run: their pipes all read and written at once, their time kept, what they started ended with them, a handle that was given back never another's.</summary>
    [Fact]
    public void Programs_that_run_others()
    {
        foreach (string backend in Backends)
        {
            if (Build("Programs", Programs, backend) is { } exe)
                Same($"{backend}: each one as it was asked", LarvaCommand.Execute(exe), """
                    echo true 7 false
                    deaf true true asleep
                    [a b]
                    [it's $HOME; "x\]
                    []
                    [ñ*]
                    tree left true
                    waited 8 3
                    to nobody refused
                    an old pipe refused
                    told true 1
                    no address
                    over another kept 2
                    to nothing false 1
                    """);
        }
    }

    /// <summary>Whole numbers however JSON writes them, hostile text that takes no longer than any other, and what a redirect to another site does not carry.</summary>
    [Fact]
    public void The_edges_of_what_comes_from_outside()
    {
        foreach (string backend in Backends)
        {
            if (Build("Edges", Edges, backend) is { } exe)
                Same($"{backend}: each one held", LarvaCommand.Execute(exe), """
                    9007199254740993 1000000000000000000 2550 -9223372036854775808
                    fraction refused
                    300000 <&ñ
                    quick true small true
                    zip 1
                    [] text/plain
                    [secret]
                    """);
        }
    }

    /// <summary>A folder named with its separator, a pool's connections, texts made to take long or to nest without end, answers of another length than they said, many connections.</summary>
    [Fact]
    public void Limits_hold()
    {
        foreach (string backend in Backends)
        {
            if (Build("Limits", Limits, backend) is { } exe)
                Same($"{backend}: each one held", LarvaCommand.Execute(exe), """
                    in false
                    no room refused
                    rows 3
                    its error refused
                    closed refused
                    quick true
                    <p>x <a href="/x" rel="nofollow ugc">a</a> <a href="/y" title="z" rel="nofollow ugc">b</a> <code>c</code> ```d</p>
                    <table>
                    <thead>
                    <tr>
                    <th>p</th>
                    <th><code>q|r</code></th>
                    </tr>
                    </thead>
                    <tbody>
                    <tr>
                    <td>``s</td>
                    <td>t</td>
                    </tr>
                    </tbody>
                    </table>
                    fields taken 2 refused
                    limit refused 100000
                    said 12345 refused refused
                    good 300
                    deep true true true
                    """);
        }
    }

    /// <summary>TLS between a server and a client of Antril: whom the client trusts, a certificate for each address, a first message in pieces, a key two certificates share.</summary>
    [Fact]
    public void A_server_and_a_client_over_TLS()
    {
        foreach (string backend in Backends)
        {
            if (Build("Secure", Secure, backend) is { } exe)
                Same($"{backend}: each one as it should", LarvaCommand.Execute(exe), """
                    over TLS 40000
                    nobody vouches for it refused
                    another's refused
                    each address its own over TLS 40000
                    in pieces over TLS 40000
                    the same key still in use over TLS 40000
                    in the clear refused
                    """);
        }
    }

    /// <summary>Both ends of a TLS connection write much at once; a goodbye and a cut are told apart; and, with OpenSSL, the system's authorities and the certificate's name are checked.</summary>
    [Fact]
    public void Both_ends_of_TLS_write_at_once()
    {
        foreach (string backend in Backends)
        {
            if (Build("BothWays", BothWays, backend) is not { } exe)
                continue;
            string[] printed = [.. LarvaCommand.Execute(exe).ReplaceLineEndings("\n").TrimEnd().Split('\n').Order(StringComparer.Ordinal)];
            Same($"{backend}: each hears the other", string.Join('\n', printed), """
                cut 0 false
                done
                half a record TLS: the connection closed in the middle of a record
                the client heard true over true
                the server heard true
                then 0 and a goodbye true
                """);
            if (OperatingSystem.IsWindows())
                continue; // there the authorities are the user's: a test does not add one
            string pem = Path.Combine(Path.GetDirectoryName(exe)!, "own.pem");
            LarvaCommand.Execute(exe, null, pem);
            Same($"{backend}: an authority of the system's, and the name", LarvaCommand.Execute(exe, new Dictionary<string, string> { ["SSL_CERT_FILE"] = pem }, pem, "check"), """
                localhost taken
                example.org refused
                127.0.0.1 refused
                db1 refused
                .localhost refused
                 refused
                """);
        }
    }

    /// <summary>A program colors code and lists types by asking larva (<c>tokens</c>, <c>types --json</c>), without the compiler in it.</summary>
    [Fact]
    public void A_program_colors_code_and_reads_the_catalog_through_larva()
    {
        foreach (string backend in Backends)
        {
            if (Build("Colors", Colors, backend) is { } exe)
                Same($"{backend}: colored, and List<T> with its members", LarvaCommand.Execute(exe, new Dictionary<string, string> { ["LARVA_CLI"] = Repositories.LarvaCli }),
                    "<span class=\"tk-keyword\">return</span> <span class=\"tk-string\">&quot;ñ&lt;&quot;</span> + <span class=\"tk-number\">1</span>; <span class=\"tk-comment\">// fin</span>\npublic class List<T> : IIterable<T>, IMutableIndexable<i32, T> true");
        }
    }

    /// <summary>What a pattern looks for around a place, and code colored by the grammars of the editor's extensions, as the editor reads them.</summary>
    [Fact]
    public void Code_is_colored_by_the_grammars_of_the_editor()
    {
        foreach (string backend in Backends)
        {
            if (Build("Grammars", Grammars, backend) is { } exe)
                Same($"{backend}: looks, captures, holes, an injection and a comment over lines", LarvaCommand.Execute(exe, new Dictionary<string, string>
                {
                    ["EXTENSIONS"] = Path.Combine(Repositories.Antril, "vscode-antril") + ";" + Path.Combine(Repositories.Larva, "vscode-larva"),
                }), """
                    2:Aa 5: Bb 9:Cc
                    3 refused 'ñ' '😀'
                    <b k>public</b> <b k>class</b> <b t>Box</b>
                    <b k>return</b> <b s>$&quot;a </b>{<b t>Math</b>.<b f>Max</b>(<b n>1</b>, n)}<b s>&quot;</b>; <b c>/* uno</b>
                    <b c>dos */</b> <b t>str</b> c = <b s>&#39;😀&#39;</b>;
                    <b y>embed</b>: data/**
                    <b y>output</b>: $[name + <b s>&quot;.exe&quot;</b>] <b c>// fin</b>
                    """);
        }
    }

    /// <summary>Signing in with GitHub (a stand-in one): the state kept in a protected cookie, the code exchanged, the user read, the session; forged returns refused.</summary>
    [Fact]
    public void A_site_signs_in_with_GitHub()
    {
        foreach (string backend in Backends)
        {
            if (Build("GitHubSignIn", GitHub, backend) is { } exe)
                Same($"{backend}: there and back", LarvaCommand.Execute(exe, new Dictionary<string, string>()), """
                    nobody
                    /login/oauth/authorize true
                    without its cookie 400
                    another's state 400
                    back 303
                    9007199254740993 Ana Ñ
                    a wrong code 502
                    """);
        }
    }

    [Fact]
    public async Task Markdown_and_mail()
    {
        foreach (string backend in Backends)
        {
            if (Build("Texts", Texts, backend) is not { } exe)
                continue;
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var received = Task.Run(() => TakeMail(listener));
            string printed = LarvaCommand.Execute(exe, new Dictionary<string, string> { ["MAIL_PORT"] = ((IPEndPoint)listener.LocalEndpoint).Port.ToString() }).Replace("\r\n", "\n");
            Check($"{backend}: a heading, a task list, a table", printed.Contains("<em>ñ</em></h1>") && printed.Contains("type=\"checkbox\"") && printed.Contains("<code>2</code></td>"), printed);
            Check($"{backend}: what a visitor writes runs nothing", !printed.Contains("<script") && !printed.Contains("href=\"javascript") && printed.Contains("<strong>b</strong>"), printed);
            Check($"{backend}: the mail is sent, a header's line end refused", printed.Contains("sent\nheader refused"), printed);
            string mail = printed.Contains("sent") ? await received : "";
            Check($"{backend}: the server got it whole", mail.Contains("MAIL FROM:<no-reply@example.org>") && mail.Contains("RCPT TO:<i@example.com>") && mail.Contains("Subject: =?utf-8?", StringComparison.OrdinalIgnoreCase), mail);
        }
    }

    /// <summary>One visit to a stand-in SMTP server: all the client said.</summary>
    private static string TakeMail(TcpListener listener)
    {
        using var client = listener.AcceptTcpClient();
        client.ReceiveTimeout = 10_000;
        using var reader = new StreamReader(client.GetStream(), Encoding.UTF8);
        using var writer = new StreamWriter(client.GetStream(), new UTF8Encoding(false)) { NewLine = "\r\n", AutoFlush = true };
        var said = new StringBuilder();
        writer.WriteLine("220 here");
        bool data = false;
        while (reader.ReadLine() is { } line)
        {
            said.AppendLine(line);
            if (data)
            {
                data = line != ".";
                if (!data)
                    writer.WriteLine("250 taken");
            }
            else if (line.StartsWith("DATA", StringComparison.OrdinalIgnoreCase))
            {
                data = true;
                writer.WriteLine("354 go on");
            }
            else if (line.StartsWith("QUIT", StringComparison.OrdinalIgnoreCase))
            {
                writer.WriteLine("221 bye");
                break;
            }
            else
                writer.WriteLine("250 ok");
        }
        return said.ToString();
    }

    /// <summary><c>larva new Web-Site</c>: the site builds, shows its pages, takes an account and a note, and refuses a form without its token.</summary>
    [Fact]
    public async Task The_web_site_template_makes_a_site_that_runs()
    {
        string folder = TestEnvironment.TempFolder("web-site");
        Directory.CreateDirectory(folder);
        var templates = new Dictionary<string, string> { ["LARVA_TEMPLATES"] = Path.Combine(Repositories.Larva, "Templates") };
        var (made, text) = LarvaCommand.Run(templates, folder, "new", "Web-Site", "Shop");
        string site = Path.Combine(folder, "Shop");
        Check("larva new makes it", made == 0 && File.Exists(Path.Combine(site, "project.queen")), text);
        var (built, output) = LarvaCommand.Run(new Dictionary<string, string>(), site, "build", "--borrowcheck", "enforce", "project.queen");
        string exe = Path.Combine(site, "bin", Platform.Exe("Shop"));
        Check("it builds", built == 0 && File.Exists(exe), output);
        Require();

        int port;
        using (var free = new TcpListener(IPAddress.Loopback, 0))
        {
            free.Start();
            port = ((IPEndPoint)free.LocalEndpoint).Port;
        }
        var start = new ProcessStartInfo(exe) { WorkingDirectory = site, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        start.Environment["SITE_HTTP"] = $"127.0.0.1:{port}";
        using var process = Process.Start(start)!;
        try
        {
            using var http = new HttpClient(new HttpClientHandler { CookieContainer = new CookieContainer() }) { BaseAddress = new Uri($"http://127.0.0.1:{port}"), Timeout = TimeSpan.FromSeconds(20) };
            string home = "";
            for (int i = 0; i < 50 && home.Length == 0; i++)
            {
                try
                {
                    home = await http.GetStringAsync("/");
                }
                catch (HttpRequestException)
                {
                    await Task.Delay(100);
                }
            }
            Check("the home page", home.StartsWith("<!DOCTYPE html>") && home.Contains("<title>Home · Shop</title>"), home);
            string document = await http.GetStringAsync("/docs/start");
            Check("a document", document.Contains("<table>"), document);
            Check("an address with nothing", (await http.GetAsync("/nope")).StatusCode == HttpStatusCode.NotFound);
            Check("the settings are not served", (await http.GetAsync("/settings.json")).StatusCode == HttpStatusCode.NotFound);

            async Task<(HttpStatusCode Code, string Page)> Send(string to, params (string, string)[] fields)
            {
                using var answer = await http.PostAsync(to, new FormUrlEncodedContent(fields.Select(f => KeyValuePair.Create(f.Item1, f.Item2))));
                return (answer.StatusCode, await answer.Content.ReadAsStringAsync());
            }
            string Token(string page) => Regex.Match(page, "name=\"_token\" value=\"([^\"]+)\"").Groups[1].Value;

            Check("a form without its token", (await Send("/join", ("name", "x"), ("email", "x@example.com"), ("password", "1234567890"))).Code == HttpStatusCode.BadRequest);
            string token = Token(await http.GetStringAsync("/join"));
            await Send("/join", ("_token", token), ("name", "Ana <i>"), ("email", "ana@example.com"), ("password", "una clave larga"));
            token = Token(await http.GetStringAsync("/enter"));
            var entered = await Send("/enter", ("_token", token), ("email", "ana@example.com"), ("password", "una clave larga"), ("to", "/"));
            Check("the account made enters, its name escaped", entered.Page.Contains("Ana &lt;i&gt;"), entered.Page);
            token = Token(await http.GetStringAsync("/board"));
            var board = await Send("/board", ("_token", token), ("text", "**hola** <script>alert(1)</script>"));
            Check("a note is kept, and runs nothing", board.Page.Contains("<strong>hola</strong>") && !board.Page.Contains("<script"), board.Page);
        }
        finally
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
            process.WaitForExit();
        }

        // With mail: nothing is kept until the link is opened, and who opens it chooses the password.
        using var post = new TcpListener(IPAddress.Loopback, 0);
        post.Start();
        start.Environment["SITE_DATA"] = "data-mail";
        start.Environment["SITE_ADDRESS"] = $"http://127.0.0.1:{port}";
        start.Environment["SITE_MAIL_HOST"] = "127.0.0.1";
        start.Environment["SITE_MAIL_PORT"] = ((IPEndPoint)post.LocalEndpoint).Port.ToString();
        start.Environment["SITE_MAIL_SECURITY"] = "none";
        using var mailing = Process.Start(start)!;
        try
        {
            using var http = new HttpClient(new HttpClientHandler { CookieContainer = new CookieContainer() }) { BaseAddress = new Uri($"http://127.0.0.1:{port}"), Timeout = TimeSpan.FromSeconds(20) };
            string page = "";
            for (int i = 0; i < 50 && page.Length == 0; i++)
            {
                try
                {
                    page = await http.GetStringAsync("/join");
                }
                catch (HttpRequestException)
                {
                    await Task.Delay(100);
                }
            }
            Check("with mail, signing up asks for the address only", page.Contains("name=\"email\"") && !page.Contains("name=\"password\"") && !page.Contains("name=\"name\""), page);

            async Task<(HttpStatusCode Code, string Page)> Send(string form, string to, params (string, string)[] fields)
            {
                string token = Regex.Match(await http.GetStringAsync(form), "name=\"_token\" value=\"([^\"]+)\"").Groups[1].Value;
                using var answer = await http.PostAsync(to, new FormUrlEncodedContent(fields.Append(("_token", token)).Select(f => KeyValuePair.Create(f.Item1, f.Item2))));
                return (answer.StatusCode, await answer.Content.ReadAsStringAsync());
            }

            var taken = Task.Run(() => TakeMail(post));
            // What somebody else sends for the same mail, a password too, is worth nothing.
            await Send("/join", "/join", ("name", "Otro"), ("email", "Ana@example.com"), ("password", "la clave de otro"));
            string mail = await taken.WaitAsync(TimeSpan.FromSeconds(20));
            string code = Regex.Match(Body(mail), @"/confirm\?code=(\S+)").Groups[1].Value;
            Check("the link comes by mail", code.Length > 0, mail);
            Require();
            // true: in, with the menu of who has an account; false: told it is not right; anything else fails.
            async Task<bool> Enters(string password)
            {
                var (status, answer) = await Send("/join", "/enter", ("email", "ana@example.com"), ("password", password), ("to", "/"));
                bool refused = answer.Contains("The mail or the password is not right."), entered = answer.Contains("action=\"/leave\"");
                Check("signing in answers one or the other", refused != entered && (refused || status == HttpStatusCode.OK), answer);
                return entered;
            }

            string finish = await http.GetStringAsync("/confirm?code=" + code);
            Check("the link opens a page to choose them", finish.Contains("ana@example.com") && finish.Contains("name=\"password\""), finish);
            Check("opening it makes no account", !await Enters("la clave de otro"));
            string plain = Uri.UnescapeDataString(code);
            Check("a short password is refused", (await Send("/join", "/confirm", ("code", plain), ("name", "Ana"), ("password", "corta"))).Page.Contains("10 letters"));
            Check("another code is refused", (await Send("/join", "/confirm", ("code", plain[..^3] + "AAA"), ("name", "Ana"), ("password", "una clave larga"))).Code == HttpStatusCode.BadRequest);
            Check("the account is made", (await Send("/join", "/confirm", ("code", plain), ("name", "Ana"), ("password", "una clave larga"))).Page.Contains("Your account is ready"));
            Check("the link makes it once", (await Send("/join", "/confirm", ("code", plain), ("name", "Otro"), ("password", "la clave de otro"))).Page.Contains("There is an account"));
            Check("the other's password does not enter", !await Enters("la clave de otro"));
            Check("the chosen one does", await Enters("una clave larga"));
        }
        finally
        {
            if (!mailing.HasExited)
                mailing.Kill(entireProcessTree: true);
            mailing.WaitForExit();
        }
    }

    /// <summary>A mail's text, out of the form it travels in.</summary>
    private static string Body(string mail)
    {
        string[] parts = mail.Replace("\r\n", "\n").Split("\n\n", 2);
        string body = parts.Length > 1 ? parts[1] : "";
        if (parts[0].Contains("base64", StringComparison.OrdinalIgnoreCase))
            return Encoding.UTF8.GetString(Convert.FromBase64String(Regex.Match(body.Replace("\n", ""), "^[A-Za-z0-9+/=]*").Value));
        return parts[0].Contains("quoted-printable", StringComparison.OrdinalIgnoreCase)
            ? Regex.Replace(body.Replace("=\n", ""), "=([0-9A-F]{2})", m => ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString())
            : body;
    }
}
