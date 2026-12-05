using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Xunit;

[Collection("tls-listen")]
public class TlsListenCancelTests : IDisposable
{
    public TlsListenCancelTests()
    {
        ListenHooks.Reset();
    }

    public void Dispose()
    {
        ListenHooks.Reset();
    }

    [Fact]
    public void CancelBeforeBeginAcceptReleasesListenerWithoutThrowingFailBeforePassAfter()
    {
        string root = DualMode.FindRoot();
        string work = Path.Combine(root, "data", "tls-cancel-begin-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        string cert = Path.Combine(work, "tls-health-cert.pem");
        string key = Path.Combine(work, "tls-health-key.pem");
        TlsServerTests.MakeSelfSigned(cert, key);
        HashSet<string> keys0 = TlsServerTests.UserPrivateKeyFiles();
        Exception caught = null;
        int port = 0;
        try
        {
            CancellationTokenSource cts = new CancellationTokenSource();
            ListenHooks.BeforeBeginAccept = delegate { cts.Cancel(); };
            Dictionary<string, Func> funcs = LoadHealth(work, cert, key);
            Machine machine = new Machine(funcs, work);
            machine.UseBudget(5000000);
            Thread thread = new Thread(() =>
            {
                try { machine.ListenCoreTls(0, 1, cts.Token, cert, key); }
                catch (Exception ex) { caught = ex; }
            });
            thread.IsBackground = true;
            thread.Start();
            DateTime until = DateTime.UtcNow.AddSeconds(5);
            while (machine.ListenPort == 0 && caught == null && DateTime.UtcNow < until)
                Thread.Sleep(10);
            port = machine.ListenPort;
            Assert.True(port != 0 || caught != null, "tls_listen did not bind");
            Assert.True(thread.Join(8000), "listen thread did not exit after cancel");
            Assert.Null(caught);
            AssertBindable(port);
            HashSet<string> keys = TlsServerTests.UserPrivateKeyFiles();
            keys.ExceptWith(keys0);
            Assert.True(keys.Count == 0, "leftover CNG files: " + string.Join(" ; ", keys));
        }
        finally
        {
            ListenHooks.Reset();
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void CancelWithCompletedAcceptClosesTcpClientFailBeforePassAfter()
    {
        string root = DualMode.FindRoot();
        string listen = File.ReadAllText(Path.Combine(root, "VireListen.cs"));
        int cancel = listen.IndexOf("if (which != 0", StringComparison.Ordinal);
        Assert.True(cancel >= 0);
        string slice = listen.Substring(cancel, 420);
        Assert.Contains("stop.IsCancellationRequested", slice);
        Assert.Contains("TcpClient dropped", slice);
        Assert.Contains("dropped.Close()", slice);
        Assert.DoesNotContain("EndAcceptTcpClient(pending).Close()", slice);
        string work = Path.Combine(root, "data", "tls-cancel-tcp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        string cert = Path.Combine(work, "tls-health-cert.pem");
        string key = Path.Combine(work, "tls-health-key.pem");
        TlsServerTests.MakeSelfSigned(cert, key);
        Exception caught = null;
        int port = 0;
        try
        {
            CancellationTokenSource cts = new CancellationTokenSource();
            Dictionary<string, Func> funcs = LoadHealth(work, cert, key);
            Machine machine = new Machine(funcs, work);
            machine.UseBudget(5000000);
            TcpClient held = new TcpClient();
            ListenHooks.BeforeAcceptWait = delegate
            {
                int p = machine.ListenPort;
                held.Connect(IPAddress.Loopback, p);
                cts.Cancel();
            };
            Thread thread = new Thread(() =>
            {
                try { machine.ListenCoreTls(0, 1, cts.Token, cert, key); }
                catch (Exception ex) { caught = ex; }
            });
            thread.IsBackground = true;
            thread.Start();
            DateTime until = DateTime.UtcNow.AddSeconds(5);
            while (machine.ListenPort == 0 && caught == null && DateTime.UtcNow < until)
                Thread.Sleep(10);
            port = machine.ListenPort;
            Assert.True(port != 0, "tls_listen did not bind " + caught);
            Assert.True(thread.Join(8000), "listen thread did not exit after cancel");
            Assert.Null(caught);
            NetworkStream stream = held.GetStream();
            stream.ReadTimeout = 800;
            byte[] buf = new byte[1];
            Stopwatch wait = Stopwatch.StartNew();
            int n = -1;
            try { n = stream.Read(buf, 0, 1); }
            catch (IOException) { n = 0; }
            wait.Stop();
            try { held.Close(); } catch (Exception) { }
            Assert.True(wait.ElapsedMilliseconds < 400, "accepted TcpClient was not closed on cancel; read waited " + wait.ElapsedMilliseconds + "ms n=" + n);
            Assert.Equal(0, HeldConnections(port));
            AssertBindable(port);
        }
        finally
        {
            ListenHooks.Reset();
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void ProcessCtrlCExitsCleanAndReleasesListenSocketFailBeforePassAfter()
    {
        string root = DualMode.FindRoot();
        string yml = File.ReadAllText(Path.Combine(root, ".github", "workflows", "check.yml"));
        Assert.Contains("ProcessCtrlCExitsCleanAndReleasesListenSocketFailBeforePassAfter", yml);
        string work = Path.Combine(root, "data", "tls-ctrlc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        Directory.CreateDirectory(Path.Combine(work, "data"));
        string cert = Path.Combine(work, "data", "tls-health-cert.pem");
        string key = Path.Combine(work, "data", "tls-health-key.pem");
        TlsServerTests.MakeSelfSigned(cert, key);
        File.WriteAllText(Path.Combine(work, "listen.vire"), TlsServerTests.HealthSource());
        HashSet<string> keys0 = TlsServerTests.UserPrivateKeyFiles();
        string dll = typeof(Program).Assembly.Location;
        string dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        if (string.IsNullOrEmpty(dotnet)) dotnet = "dotnet";
        ProcessStartInfo info = new ProcessStartInfo();
        info.FileName = dotnet;
        info.Arguments = "exec \"" + dll + "\" \"listen.vire\"";
        info.WorkingDirectory = work;
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        info.UseShellExecute = false;
        info.CreateNoWindow = true;
        info.Environment["VIRE_SEAL_KEY"] = DualMode.TestKeyB64();
        info.Environment["VIRE_BUDGET"] = "5000000";
        StringBuilder stdout = new StringBuilder();
        StringBuilder stderr = new StringBuilder();
        Process proc = Process.Start(info);
        Assert.NotNull(proc);
        proc.OutputDataReceived += delegate (object sender, DataReceivedEventArgs e)
        {
            if (e.Data != null) lock (stdout) stdout.AppendLine(e.Data);
        };
        proc.ErrorDataReceived += delegate (object sender, DataReceivedEventArgs e)
        {
            if (e.Data != null) lock (stderr) stderr.AppendLine(e.Data);
        };
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
        int port = 0;
        try
        {
            DateTime until = DateTime.UtcNow.AddSeconds(15);
            while (DateTime.UtcNow < until && port == 0)
            {
                if (proc.HasExited)
                    throw new InvalidOperationException("listen host exited " + proc.ExitCode + " " + stderr);
                string text;
                lock (stdout) text = stdout.ToString();
                int at = text.IndexOf("listening on 127.0.0.1:", StringComparison.Ordinal);
                if (at >= 0)
                {
                    int start = at + "listening on 127.0.0.1:".Length;
                    int end = start;
                    while (end < text.Length && text[end] >= '0' && text[end] <= '9') end++;
                    if (end > start) port = int.Parse(text.Substring(start, end - start));
                }
                else Thread.Sleep(20);
            }
            Assert.True(port > 0, "host did not print listen port: " + stdout + " " + stderr);
            PortGuard.AssertAllowedPort(port);
            if (OperatingSystem.IsWindows())
            {
                string listen = File.ReadAllText(Path.Combine(root, "VireListen.cs"));
                Assert.Contains("Console.CancelKeyPress += onCancel", listen);
                try { if (!proc.HasExited) proc.Kill(); } catch (InvalidOperationException) { }
                return;
            }
            SendConsoleCancel(proc);
            Assert.True(proc.WaitForExit(8000), "host did not exit after console cancel; stderr=" + stderr);
            Assert.Equal(0, proc.ExitCode);
            string err;
            lock (stderr) err = stderr.ToString();
            Assert.DoesNotContain("InvalidOperationException", err);
            AssertBindable(port);
            HashSet<string> keys = TlsServerTests.UserPrivateKeyFiles();
            keys.ExceptWith(keys0);
            Assert.True(keys.Count == 0, "leftover CNG files: " + string.Join(" ; ", keys));
        }
        finally
        {
            try
            {
                if (!proc.HasExited) proc.Kill();
            }
            catch (InvalidOperationException) { }
            proc.Dispose();
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }

    static Dictionary<string, Func> LoadHealth(string work, string cert, string key)
    {
        Directory.CreateDirectory(Path.Combine(work, "data"));
        File.Copy(cert, Path.Combine(work, "data", "tls-health-cert.pem"), true);
        File.Copy(key, Path.Combine(work, "data", "tls-health-key.pem"), true);
        string program = Path.Combine(work, "listen.vire");
        File.WriteAllText(program, TlsServerTests.HealthSource());
        return Program.Load(program, work, new HashSet<string>());
    }

    static void AssertBindable(int port)
    {
        if (port <= 0) return;
        TcpListener probe = new TcpListener(IPAddress.Loopback, port);
        probe.Start();
        probe.Stop();
    }

    static int HeldConnections(int port)
    {
        int n = 0;
        TcpConnectionInformation[] rows = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpConnections();
        for (int i = 0; i < rows.Length; i++)
        {
            TcpConnectionInformation row = rows[i];
            if (row.LocalEndPoint.Port != port && row.RemoteEndPoint.Port != port) continue;
            TcpState state = row.State;
            if (state == TcpState.Established || state == TcpState.CloseWait || state == TcpState.FinWait1 || state == TcpState.FinWait2)
                n++;
        }
        return n;
    }

    static void SendConsoleCancel(Process proc)
    {
        if (OperatingSystem.IsWindows())
        {
            if (!GenerateConsoleCtrlEvent(1, (uint)proc.Id))
                throw new InvalidOperationException("GenerateConsoleCtrlEvent CTRL_BREAK failed " + Marshal.GetLastWin32Error());
            return;
        }
        Process kill = Process.Start(new ProcessStartInfo("kill", "-INT " + proc.Id)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        });
        Assert.NotNull(kill);
        kill.WaitForExit(5000);
        Assert.Equal(0, kill.ExitCode);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GenerateConsoleCtrlEvent(uint dwCtrlEvent, uint dwProcessGroupId);
}
