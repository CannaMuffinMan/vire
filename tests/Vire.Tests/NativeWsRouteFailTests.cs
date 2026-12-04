using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Xunit;

public class NativeWsRouteFailTests
{
    const int Replays = 8;

    [Fact]
    public void NativeListenKeepsServingAfterRouteFailOnWsEcho()
    {
        string root = DualMode.FindRoot();
        byte[] req = File.ReadAllBytes(Path.Combine(root, "tests", "fuzz", "findings", "native-ws-exit.bin"));
        string work = Path.Combine(root, "data", "native-ws-exit", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            File.Copy(Path.Combine(root, "tests", "rebuild", "guests", "listen-ws.vire"), Path.Combine(work, "listen-ws.vire"));
            string dir = Path.GetRelativePath(root, work).Replace('\\', '/');
            DualMode.Proc compiled = DualMode.RunVire(root, new string[] { "compile-native.vire", dir + "/listen-ws.vire", dir + "/listen-ws.hex" }, root);
            Assert.True(compiled.Code == 0, DualMode.Norm(compiled.Out + compiled.Err));
            byte[] image = HexFile(Path.Combine(work, "listen-ws.hex"));
            string bin = Path.Combine(work, OperatingSystem.IsWindows() ? "listen-ws.exe" : "listen-ws.elf");
            File.WriteAllBytes(bin, image);
            if (!OperatingSystem.IsWindows())
            {
                Process chmod = Process.Start(new ProcessStartInfo("chmod", "+x \"" + bin + "\"") { UseShellExecute = false });
                chmod.WaitForExit();
            }
            using (ListenProc nat = ListenProc.Start(bin))
            {
                byte[] crlf = Encoding.ASCII.GetBytes(
                    "GET /ws/echo HTTP/1.1\r\nHost: x\r\nUpgrade: websocket\r\n"
                    + "Connection: Upgrade\r\nSec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\n"
                    + "Sec-WebSocket-Version: 13\r\n\r\n");
                for (int i = 0; i < Replays; i++)
                {
                    Exchange(nat.Port, req, 800);
                    Assert.False(nat.Exited, "native exited after LF replay " + i);
                    string got = Exchange(nat.Port, crlf, 5000);
                    Assert.Contains("500", got);
                    Assert.Contains("route failed", got);
                    Assert.False(nat.Exited, "native exited after CRLF replay " + i);
                }
                string health = Exchange(nat.Port, Encoding.ASCII.GetBytes("GET /health HTTP/1.1\r\nHost: x\r\nConnection: close\r\n\r\n"), 5000);
                Assert.False(nat.Exited, "native exited after health");
                Assert.Contains("404", health);
            }
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
        Assert.Equal(5000000, Program.ProgramStepCap);
        Assert.Contains("33554432", File.ReadAllText(Path.Combine(root, "src", "rt.vire")));
        Assert.Contains("pr_route_wrap", File.ReadAllText(Path.Combine(root, "src", "rt-net.vire")));
    }

    static byte[] HexFile(string path)
    {
        string hex = File.ReadAllText(path).Trim();
        byte[] b = new byte[hex.Length / 2];
        for (int i = 0; i < b.Length; i++)
            b[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
        return b;
    }

    static string Exchange(int port, byte[] req, int timeoutMs)
    {
        using (TcpClient c = new TcpClient())
        {
            c.ReceiveTimeout = timeoutMs;
            c.SendTimeout = timeoutMs;
            c.Connect(IPAddress.Loopback, port);
            NetworkStream ns = c.GetStream();
            ns.Write(req, 0, req.Length);
            MemoryStream ms = new MemoryStream();
            byte[] buf = new byte[4096];
            try
            {
                int n;
                while ((n = ns.Read(buf, 0, buf.Length)) > 0)
                    ms.Write(buf, 0, n);
            }
            catch (IOException) { }
            return Encoding.ASCII.GetString(ms.ToArray());
        }
    }

    sealed class ListenProc : IDisposable
    {
        public int Port;
        Process proc;

        public bool Exited { get { return proc != null && proc.HasExited; } }

        public static ListenProc Start(string file)
        {
            ListenProc lp = new ListenProc();
            ProcessStartInfo info = new ProcessStartInfo(file);
            info.WorkingDirectory = DualMode.FindRoot();
            info.RedirectStandardOutput = true;
            info.RedirectStandardError = true;
            info.UseShellExecute = false;
            info.Environment["VIRE_HEADLESS"] = "1";
            info.Environment.Remove("VIRE_BUDGET");
            lp.proc = Process.Start(info);
            string acc = "";
            DateTime until = DateTime.UtcNow.AddSeconds(15);
            while (DateTime.UtcNow < until)
            {
                if (lp.proc.HasExited)
                    throw new InvalidOperationException("exited before listen: " + acc + lp.proc.StandardError.ReadToEnd());
                string line = lp.proc.StandardOutput.ReadLine();
                if (line == null) break;
                acc += line + "\n";
                int at = acc.IndexOf("listening on 127.0.0.1:", StringComparison.Ordinal);
                if (at >= 0)
                {
                    int colon = acc.IndexOf(':', at + "listening on 127.0.0.1".Length);
                    int start = colon + 1;
                    int end = start;
                    while (end < acc.Length && char.IsDigit(acc[end])) end++;
                    lp.Port = int.Parse(acc.Substring(start, end - start));
                    return lp;
                }
            }
            throw new InvalidOperationException("no listen: " + acc);
        }

        public void Dispose()
        {
            try { if (proc != null && !proc.HasExited) proc.Kill(); } catch (Exception) { }
        }
    }
}
