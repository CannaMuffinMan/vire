using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Xunit;

public class NativeQueryOnlyListenTests
{
    [Fact]
    public void NativeListenRejectsQueryOnlyRequestLineWith400()
    {
        string root = DualMode.FindRoot();
        string work = Path.Combine(root, "data", "native-query-only", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            File.Copy(Path.Combine(root, "tests", "native", "listen-recv0.vire"), Path.Combine(work, "listen.vire"));
            string dir = Path.GetRelativePath(root, work).Replace('\\', '/');
            DualMode.Proc compiled = DualMode.RunVire(root, new string[] { "compile-native.vire", dir + "/listen.vire", dir + "/listen.hex" }, root);
            Assert.True(compiled.Code == 0, DualMode.Norm(compiled.Out + compiled.Err));
            byte[] image = HexFile(Path.Combine(work, "listen.hex"));
            string bin = Path.Combine(work, OperatingSystem.IsWindows() ? "listen.exe" : "listen.elf");
            File.WriteAllBytes(bin, image);
            if (!OperatingSystem.IsWindows())
            {
                Process chmod = Process.Start(new ProcessStartInfo("chmod", "+x \"" + bin + "\"") { UseShellExecute = false });
                chmod.WaitForExit();
            }
            using (ListenProc nat = ListenProc.Start(bin, ""))
            {
                string qonly = Exchange(nat.Port, Encoding.ASCII.GetBytes("GET ?q HTTP/1.1\r\nHost: x\r\nConnection: close\r\n\r\n"));
                Assert.StartsWith("HTTP/1.1 400", qonly);
                string health = Exchange(nat.Port, Encoding.ASCII.GetBytes("GET /api/health HTTP/1.1\r\nHost: x\r\nConnection: close\r\n\r\n"));
                Assert.StartsWith("HTTP/1.1 200", health);
            }
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }

    static byte[] HexFile(string path)
    {
        string hex = File.ReadAllText(path).Trim();
        byte[] b = new byte[hex.Length / 2];
        for (int i = 0; i < b.Length; i++)
            b[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
        return b;
    }

    static string Exchange(int port, byte[] req)
    {
        using (TcpClient c = new TcpClient())
        {
            c.Connect(IPAddress.Loopback, port);
            NetworkStream ns = c.GetStream();
            ns.Write(req, 0, req.Length);
            ns.ReadTimeout = 5000;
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

        public static ListenProc Start(string file, string args)
        {
            ListenProc lp = new ListenProc();
            ProcessStartInfo info = string.IsNullOrEmpty(args)
                ? new ProcessStartInfo(file)
                : new ProcessStartInfo(file, args);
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
