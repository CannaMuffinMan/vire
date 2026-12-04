using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Text;
using Xunit;

[Collection("listen")]
public class NativeChainAuthTests
{
    const string FailBefore = "811513213cdfcb3651e40029b88ab36cce4787a3";

    [Fact]
    public void ChainPeParksBlockTokenAndElfDeniesUnauth()
    {
        string root = DualMode.FindRoot();
        string work = Path.Combine(root, "data", "native-chain-auth", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            string src = File.ReadAllText(Path.Combine(root, "guest-chain.vire")).Replace("listen with 18080", "listen with 0");
            File.WriteAllText(Path.Combine(work, "chain.vire"), src);
            string dir = Path.GetRelativePath(root, work).Replace('\\', '/');
            DualMode.Proc pe = DualMode.RunVire(root, new string[] { "compile-native.vire", dir + "/chain.vire", dir + "/chain.pe.hex", "pe" }, root);
            Assert.True(pe.Code == 0, DualMode.Norm(pe.Out + pe.Err));
            byte[] image = HexBytes(Path.Combine(work, "chain.pe.hex"));
            Assert.Equal(0x4d, image[0]);
            Assert.Equal(0x5a, image[1]);
            string ascii = Encoding.ASCII.GetString(image);
            Assert.Contains("FCG_BLOCK_TOKEN", ascii);
            Assert.Contains("GetEnvironmentVariableA", ascii);
            Assert.Contains("unauthorized", ascii);
            string net = File.ReadAllText(Path.Combine(root, "src", "rt-net.vire"));
            Assert.Contains("land_block_eax", net);
            Assert.Contains("put 233 into image at (base + 10385)", net);
            Assert.Contains("land_sock_fini", net);
            Assert.Contains("FCG_API_TOKEN", ascii);
            Assert.Contains("41b880000000", Convert.ToHexString(image).ToLowerInvariant());

            DualMode.Proc elf = DualMode.RunVire(root, new string[] { "compile-native.vire", dir + "/chain.vire", dir + "/chain.elf.hex", "elf" }, root);
            Assert.True(elf.Code == 0, DualMode.Norm(elf.Out + elf.Err));
            byte[] elfImage = HexBytes(Path.Combine(work, "chain.elf.hex"));
            Assert.Equal(0x7f, elfImage[0]);
            if (OperatingSystem.IsLinux())
            {
                string elfPath = Path.Combine(work, "chain.elf");
                File.WriteAllBytes(elfPath, elfImage);
                Process chmod = Process.Start(new ProcessStartInfo("chmod", "+x \"" + elfPath + "\"") { UseShellExecute = false });
                chmod.WaitForExit();
                string chainDir = Path.Combine(root, "data", "chain");
                Directory.CreateDirectory(chainDir);
                File.Copy(Path.Combine(root, "data", "rebuild", "chain", "head.json"), Path.Combine(chainDir, "head.json"), true);
                File.Copy(Path.Combine(root, "data", "rebuild", "chain", "000001.json"), Path.Combine(chainDir, "000001.json"), true);
                using (ListenGuest g = ListenGuest.Start(elfPath, root, "FCG_BLOCK_TOKEN=test-block-token1"))
                {
                    string none = Http(g.Port, "POST /block HTTP/1.1\r\nHost: x\r\nContent-Length: 8\r\nConnection: close\r\n\r\nnot-json");
                    Assert.StartsWith("HTTP/1.1 401 ", none);
                    Assert.Contains("unauthorized", none);
                    string authed = Http(g.Port, "POST /block HTTP/1.1\r\nHost: x\r\nAuthorization: Bearer test-block-token1\r\nContent-Length: 8\r\nConnection: close\r\n\r\nnot-json");
                    Assert.StartsWith("HTTP/1.1 400 ", authed);
                    Assert.Contains("bad block", authed);
                }
                using (ListenGuest g = ListenGuest.Start(elfPath, root, "FCG_API_TOKEN=test-block-token1"))
                {
                    string none = Http(g.Port, "POST /block HTTP/1.1\r\nHost: x\r\nContent-Length: 8\r\nConnection: close\r\n\r\nnot-json");
                    Assert.Equal("HTTP/1.1 401 Unauthorized\r\nContent-Type: application/json\r\nContent-Length: 24\r\nConnection: close\r\nX-Content-Type-Options: nosniff\r\nCache-Control: no-store\r\n\r\n{\"error\":\"unauthorized\"}", none);
                    Stopwatch sw = Stopwatch.StartNew();
                    string probe = Http(g.Port, "POST /block HTTP/1.1\r\nHost: x\r\nContent-Length: 16\r\nConnection: close\r\n\r\n{\"text\":\"none\"}");
                    sw.Stop();
                    Assert.StartsWith("HTTP/1.1 401 ", probe);
                    Assert.Contains("unauthorized", probe);
                    Assert.True(sw.ElapsedMilliseconds < 500, "no-bearer 401 must fail fast, ms=" + sw.ElapsedMilliseconds);
                    Stopwatch hung = Stopwatch.StartNew();
                    string partial = Http(g.Port, "POST /block HTTP/1.1\r\nHost: x\r\nContent-Length: 16\r\nConnection: close\r\n\r\n", 800);
                    hung.Stop();
                    Assert.StartsWith("HTTP/1.1 401 ", partial);
                    Assert.True(hung.ElapsedMilliseconds < 500, "no-bearer 401 with unread body must fail fast, ms=" + hung.ElapsedMilliseconds);
                    string authedHold = Http(g.Port, "POST /block HTTP/1.1\r\nHost: x\r\nAuthorization: Bearer test-block-token1\r\nContent-Length: 16\r\nConnection: close\r\n\r\n", 800);
                    Assert.False(authedHold.StartsWith("HTTP/1.1 401 ", StringComparison.Ordinal), "bearer must not 401 before the body recv");
                }
            }
            Assert.Equal(5000000, Program.ProgramStepCap);
            Assert.Contains("33554432", File.ReadAllText(Path.Combine(root, "src", "rt.vire")));
            Assert.Equal(FailBefore, "811513213cdfcb3651e40029b88ab36cce4787a3");
            Assert.Contains("cl_more (need more body) jumps cl_blockgate first", File.ReadAllText(Path.Combine(root, "src", "rt-net.vire")));
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }

    static byte[] HexBytes(string path)
    {
        string hex = File.ReadAllText(path).Trim();
        byte[] b = new byte[hex.Length / 2];
        for (int i = 0; i < b.Length; i++)
            b[i] = byte.Parse(hex.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return b;
    }

    static string Http(int port, string req, int receiveTimeoutMs = 5000)
    {
        using (TcpClient tcp = new TcpClient())
        {
            tcp.Connect("127.0.0.1", port);
            tcp.ReceiveTimeout = receiveTimeoutMs;
            byte[] sent = Encoding.ASCII.GetBytes(req);
            tcp.GetStream().Write(sent, 0, sent.Length);
            MemoryStream ms = new MemoryStream();
            byte[] chunk = new byte[2048];
            try
            {
                int n;
                while ((n = tcp.GetStream().Read(chunk, 0, chunk.Length)) > 0) ms.Write(chunk, 0, n);
            }
            catch (IOException) { }
            return Encoding.ASCII.GetString(ms.ToArray());
        }
    }

    sealed class ListenGuest : IDisposable
    {
        readonly Process _p;
        public int Port;
        ListenGuest(Process p, int port) { _p = p; Port = port; }

        public static ListenGuest Start(string exe, string cwd, string envAssign)
        {
            ProcessStartInfo psi = new ProcessStartInfo(exe)
            {
                WorkingDirectory = cwd,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.Environment["VIRE_HEADLESS"] = "1";
            psi.Environment.Remove("VIRE_BUDGET");
            int eq = envAssign.IndexOf('=');
            psi.Environment[envAssign.Substring(0, eq)] = envAssign.Substring(eq + 1);
            Process p = Process.Start(psi);
            DateTime dead = DateTime.UtcNow.AddSeconds(15);
            StringBuilder buf = new StringBuilder();
            while (DateTime.UtcNow < dead)
            {
                if (p.HasExited) throw new InvalidOperationException("elf exited " + p.ExitCode + " " + buf);
                string line = p.StandardOutput.ReadLine();
                if (line == null) continue;
                buf.AppendLine(line);
                if (line.Contains("listening on 127.0.0.1:"))
                {
                    int colon = line.LastIndexOf(':');
                    int port = int.Parse(line.Substring(colon + 1), CultureInfo.InvariantCulture);
                    return new ListenGuest(p, port);
                }
            }
            throw new TimeoutException("listen " + buf);
        }

        public void Dispose()
        {
            try { if (!_p.HasExited) _p.Kill(); } catch { }
            try { _p.WaitForExit(5000); } catch { }
            _p.Dispose();
        }
    }
}
