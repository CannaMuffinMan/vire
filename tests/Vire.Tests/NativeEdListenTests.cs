using System;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Text;
using Xunit;

public class NativeEdListenTests
{
    const int Gen1Cap = 999424;

    [Fact]
    public void ListenVerifiesManySignedPostsWithoutRunningOutOfMemory()
    {
        if (!OperatingSystem.IsLinux())
            return;
        string root = DualMode.FindRoot();
        string work = Path.Combine(root, "data", "ed-listen", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            string guest = ConcatEd(root);
            File.WriteAllText(Path.Combine(work, "ed-listen.vire"), guest);
            string dir = Path.GetRelativePath(root, work).Replace('\\', '/');
            DualMode.Proc elfc = DualMode.RunVire(root, new string[] { "compile-native.vire", dir + "/ed-listen.vire", dir + "/ed-listen.hex" }, root);
            Assert.True(elfc.Code == 0, DualMode.Norm(elfc.Out + elfc.Err));
            byte[] elf = Hex(Path.Combine(work, "ed-listen.hex"));
            Assert.True(elf.Length <= Gen1Cap, "elf " + elf.Length);
            Assert.Equal(0x7F, elf[0]);
            string elfPath = Path.Combine(work, "ed-listen.elf");
            File.WriteAllBytes(elfPath, elf);
            Process chmod = Process.Start(new ProcessStartInfo("chmod", "+x \"" + elfPath + "\"") { UseShellExecute = false });
            chmod.WaitForExit();

            DualMode.Proc pec = DualMode.RunVire(root, new string[] { "compile-native.vire", dir + "/ed-listen.vire", dir + "/ed-listen-pe.hex", "pe" }, root);
            Assert.True(pec.Code == 0, DualMode.Norm(pec.Out + pec.Err));
            byte[] pe = Hex(Path.Combine(work, "ed-listen-pe.hex"));
            Assert.Equal(0x4D, pe[0]);
            Assert.Equal(0x5A, pe[1]);
            Assert.True(pe.Length <= Gen1Cap, "pe " + pe.Length);

            using (NatProc nat = NatProc.Start(elfPath))
            {
                for (int i = 0; i < 12; i++)
                {
                    bool bad = i % 3 == 2;
                    string path = bad ? "/bad" : "/verify";
                    string raw = Post(nat.Port, path);
                    Assert.False(nat.HasExited, "listener died on " + path + " after " + i);
                    if (bad)
                    {
                        Assert.StartsWith("HTTP/1.1 401", raw);
                        Assert.Contains("\"ok\":false", raw);
                    }
                    else
                    {
                        Assert.StartsWith("HTTP/1.1 200", raw);
                        Assert.Contains("{\"ok\":true}", raw);
                    }
                }
                Assert.DoesNotContain("out of memory", nat.Output);
            }
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (Exception) { }
        }
    }

    [Fact]
    public void ListenEmits429AndAllowlistedCorsPreflight()
    {
        if (!OperatingSystem.IsLinux())
            return;
        string root = DualMode.FindRoot();
        string contract = File.ReadAllText(Path.Combine(root, "tests", "rebuild", "contracts", "listen-reply-extra.txt"));
        Assert.Contains("name Access-Control-Allow-Origin", contract);
        Assert.Contains("name Access-Control-Allow-Methods", contract);
        Assert.Contains("name Access-Control-Allow-Headers", contract);
        Assert.Contains("route OPTIONS /cors Access-Control-Allow-Origin https://app.example", contract);
        Assert.DoesNotContain("Access-Control-Allow-Origin *", contract);
        string packer = File.ReadAllText(Path.Combine(root, "tools", "pack-listen-reply-extra.py"));
        Assert.Contains("cannot be a wildcard", packer);
        Assert.Contains("credentials need a specific", packer);
        Assert.Contains("def cors_name", packer);
        Assert.Contains("text.lower()", packer);
        string blob = File.ReadAllText(Path.Combine(root, "src", "rt-net-r4-blob.txt"));
        Assert.Equal(blob, File.ReadAllText(Path.Combine(root, "data", "src", "rt-net-r4-blob.txt")));
        Assert.Contains(ToHex("https://app.example"), blob);
        Assert.DoesNotContain(ToHex("Access-Control-Allow-Origin: *"), blob);

        string work = Path.Combine(root, "data", "cors-listen", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            File.Copy(Path.Combine(root, "tests", "native", "cors-listen.vire"), Path.Combine(work, "cors-listen.vire"));
            string dir = Path.GetRelativePath(root, work).Replace('\\', '/');
            DualMode.Proc elfc = DualMode.RunVire(root, new string[] { "compile-native.vire", dir + "/cors-listen.vire", dir + "/cors-listen.hex" }, root);
            Assert.True(elfc.Code == 0, DualMode.Norm(elfc.Out + elfc.Err));
            byte[] elf = Hex(Path.Combine(work, "cors-listen.hex"));
            Assert.True(elf.Length <= Gen1Cap);
            string elfPath = Path.Combine(work, "cors-listen.elf");
            File.WriteAllBytes(elfPath, elf);
            Process chmod = Process.Start(new ProcessStartInfo("chmod", "+x \"" + elfPath + "\"") { UseShellExecute = false });
            chmod.WaitForExit();
            DualMode.Proc pec = DualMode.RunVire(root, new string[] { "compile-native.vire", dir + "/cors-listen.vire", dir + "/cors-listen-pe.hex", "pe" }, root);
            Assert.True(pec.Code == 0, DualMode.Norm(pec.Out + pec.Err));
            byte[] pe = Hex(Path.Combine(work, "cors-listen-pe.hex"));
            Assert.Equal(0x4D, pe[0]);
            Assert.Equal(0x5A, pe[1]);
            Assert.True(pe.Length <= Gen1Cap);

            using (NatProc nat = NatProc.Start(elfPath))
            {
                string health = Get(nat.Port, "/health");
                Assert.StartsWith("HTTP/1.1 200", health);
                string pre = Exchange(nat.Port, "OPTIONS /cors HTTP/1.1\r\nHost: 127.0.0.1\r\nOrigin: https://evil.example\r\nAccess-Control-Request-Method: POST\r\nConnection: close\r\n\r\n");
                Assert.StartsWith("HTTP/1.1 204 No Content", pre);
                Assert.Contains("Access-Control-Allow-Origin: https://app.example\r\n", pre);
                Assert.Contains("Access-Control-Allow-Methods: GET, POST, OPTIONS\r\n", pre);
                Assert.Contains("Access-Control-Allow-Headers: Content-Type\r\n", pre);
                Assert.DoesNotContain("Access-Control-Allow-Origin: *", pre);
                Assert.DoesNotContain("https://evil.example", pre);
                Assert.DoesNotContain("Access-Control-Allow-Credentials", pre);
                string limited = Post(nat.Port, "/limited");
                Assert.StartsWith("HTTP/1.1 429 Too Many Requests", limited);
                Assert.False(nat.HasExited);
                Assert.DoesNotContain("out of memory", nat.Output);
            }
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (Exception) { }
        }
    }

    [Fact]
    public void ListenResetsWhileTripsPerRequestAndKeepsTheCap()
    {
        if (!OperatingSystem.IsLinux())
            return;
        string root = DualMode.FindRoot();
        string work = Path.Combine(root, "data", "loop-listen", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            File.Copy(Path.Combine(root, "tests", "native", "loop-listen.vire"), Path.Combine(work, "loop-listen.vire"));
            string dir = Path.GetRelativePath(root, work).Replace('\\', '/');
            DualMode.Proc elfc = DualMode.RunVire(root, new string[] { "compile-native.vire", dir + "/loop-listen.vire", dir + "/loop-listen.hex" }, root);
            Assert.True(elfc.Code == 0, DualMode.Norm(elfc.Out + elfc.Err));
            byte[] elf = Hex(Path.Combine(work, "loop-listen.hex"));
            Assert.True(elf.Length <= Gen1Cap, "elf " + elf.Length);
            string elfPath = Path.Combine(work, "loop-listen.elf");
            File.WriteAllBytes(elfPath, elf);
            Process chmod = Process.Start(new ProcessStartInfo("chmod", "+x \"" + elfPath + "\"") { UseShellExecute = false });
            chmod.WaitForExit();
            DualMode.Proc pec = DualMode.RunVire(root, new string[] { "compile-native.vire", dir + "/loop-listen.vire", dir + "/loop-listen-pe.hex", "pe" }, root);
            Assert.True(pec.Code == 0, DualMode.Norm(pec.Out + pec.Err));
            byte[] pe = Hex(Path.Combine(work, "loop-listen-pe.hex"));
            Assert.Equal(0x4D, pe[0]);
            Assert.Equal(0x5A, pe[1]);
            Assert.True(pe.Length <= Gen1Cap, "pe " + pe.Length);

            using (NatProc nat = NatProc.Start(elfPath))
            {
                for (int i = 0; i < 6; i++)
                {
                    string raw = Get(nat.Port, "/spin");
                    Assert.False(nat.HasExited, "listener died on spin " + i + " " + nat.SoFar);
                    Assert.StartsWith("HTTP/1.1 200", raw);
                    Assert.Contains("\"n\":400000", raw);
                }
                string small = PostBody(nat.Port, "/echo", new string('a', 100));
                Assert.StartsWith("HTTP/1.1 200", small);
                Assert.Contains("\"n\":100", small);
                string wide = PostBody(nat.Port, "/echo", new string('b', 20000));
                Assert.False(nat.HasExited, nat.SoFar);
                Assert.StartsWith("HTTP/1.1 200", wide);
                Assert.Contains("\"n\":20000", wide);
                string larger = PostBody(nat.Port, "/echo", new string('b', 90000));
                Assert.False(nat.HasExited, nat.SoFar);
                Assert.StartsWith("HTTP/1.1 200", larger);
                Assert.Contains("\"n\":90000", larger);
                string over = Exchange(nat.Port, "POST /echo HTTP/1.1\r\nHost: 127.0.0.1\r\nContent-Length: 1000001\r\nConnection: close\r\n\r\n");
                Assert.StartsWith("HTTP/1.1 413", over);
                string tooLong = Get(nat.Port, "/long");
                Assert.StartsWith("HTTP/1.1 500", tooLong);
                Assert.Contains("route failed", tooLong);
                Assert.False(nat.HasExited, nat.SoFar);
                string again = Get(nat.Port, "/spin");
                Assert.False(nat.HasExited, nat.SoFar);
                Assert.Contains("\"n\":400000", again);
                Assert.DoesNotContain("out of memory", nat.SoFar);
                Assert.DoesNotContain("while ran too long", nat.SoFar);
            }
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (Exception) { }
        }
    }

    static string ConcatEd(string root)
    {
        string sha = File.ReadAllText(Path.Combine(root, "src", "sec-sha512.vire"));
        string ed = File.ReadAllText(Path.Combine(root, "src", "sec-ed25519.vire"));
        string guest = File.ReadAllText(Path.Combine(root, "tests", "native", "ed-listen.vire"));
        string text = sha + "\n" + ed + "\n" + guest;
        text = text.Replace("use \"src/sec-sha512.vire\"\n", "");
        text = text.Replace("use \"src/sec-ed25519.vire\"\n", "");
        return text;
    }

    static string ToHex(string text)
    {
        byte[] raw = Encoding.ASCII.GetBytes(text);
        StringBuilder b = new StringBuilder(raw.Length * 2);
        for (int i = 0; i < raw.Length; i++) b.Append(raw[i].ToString("x2"));
        return b.ToString();
    }

    static byte[] Hex(string path)
    {
        string text = File.ReadAllText(path).Trim();
        byte[] raw = new byte[text.Length / 2];
        for (int i = 0; i < raw.Length; i++)
            raw[i] = Convert.ToByte(text.Substring(i * 2, 2), 16);
        return raw;
    }

    static string Get(int port, string path)
    {
        return Exchange(port, "GET " + path + " HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n");
    }

    static string Post(int port, string path)
    {
        return Exchange(port, "POST " + path + " HTTP/1.1\r\nHost: 127.0.0.1\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{}");
    }

    static string PostBody(int port, string path, string body)
    {
        return Exchange(port, "POST " + path + " HTTP/1.1\r\nHost: 127.0.0.1\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n" + body);
    }

    static string Exchange(int port, string head)
    {
        using (TcpClient client = new TcpClient())
        {
            client.ReceiveTimeout = 60000;
            client.SendTimeout = 5000;
            client.Connect("127.0.0.1", port);
            NetworkStream stream = client.GetStream();
            byte[] req = Encoding.ASCII.GetBytes(head);
            stream.Write(req, 0, req.Length);
            MemoryStream ms = new MemoryStream();
            byte[] buf = new byte[4096];
            try
            {
                int n;
                while ((n = stream.Read(buf, 0, buf.Length)) > 0)
                    ms.Write(buf, 0, n);
            }
            catch (IOException) { }
            return Encoding.ASCII.GetString(ms.ToArray());
        }
    }

    sealed class NatProc : IDisposable
    {
        public int Port;
        public string Output = "";
        Process proc;
        StringBuilder acc = new StringBuilder();

        public bool HasExited
        {
            get { return proc == null || proc.HasExited; }
        }

        public string SoFar
        {
            get { lock (acc) return acc.ToString(); }
        }

        public static NatProc Start(string file)
        {
            NatProc lp = new NatProc();
            ProcessStartInfo info = new ProcessStartInfo(file);
            info.WorkingDirectory = DualMode.FindRoot();
            info.RedirectStandardOutput = true;
            info.RedirectStandardError = true;
            info.UseShellExecute = false;
            info.Environment["VIRE_HEADLESS"] = "1";
            info.Environment.Remove("VIRE_BUDGET");
            lp.proc = Process.Start(info);
            lp.proc.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
            {
                if (e.Data == null) return;
                lock (lp.acc) lp.acc.AppendLine(e.Data);
            };
            lp.proc.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
            {
                if (e.Data == null) return;
                lock (lp.acc) lp.acc.AppendLine(e.Data);
            };
            lp.proc.BeginOutputReadLine();
            lp.proc.BeginErrorReadLine();
            DateTime until = DateTime.UtcNow.AddSeconds(15);
            while (DateTime.UtcNow < until)
            {
                string text;
                lock (lp.acc) text = lp.acc.ToString();
                int at = text.IndexOf("listening on 127.0.0.1:", StringComparison.Ordinal);
                if (at >= 0)
                {
                    int colon = text.IndexOf(':', at + "listening on 127.0.0.1".Length);
                    int start = colon + 1;
                    int end = start;
                    while (end < text.Length && char.IsDigit(text[end])) end++;
                    lp.Port = int.Parse(text.Substring(start, end - start));
                    return lp;
                }
                if (lp.proc.HasExited) break;
                System.Threading.Thread.Sleep(20);
            }
            throw new InvalidOperationException("no listen");
        }

        public void Dispose()
        {
            try { if (proc != null && !proc.HasExited) proc.Kill(); } catch (Exception) { }
            try { if (proc != null) proc.WaitForExit(2000); } catch (Exception) { }
            lock (acc) Output = acc.ToString();
        }
    }
}
