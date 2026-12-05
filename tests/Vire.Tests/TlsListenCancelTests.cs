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
using Microsoft.Win32.SafeHandles;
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
                held.Connect(IPAddress.Loopback, machine.ListenPort);
            };
            ListenHooks.BeforeAcceptDecision = delegate { cts.Cancel(); };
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
            try { held.Close(); } catch (Exception) { }
            Assert.True(ListenHooks.CancelAcceptsEnded > 0, "cancel path did not EndAccept a TcpClient");
            Assert.Equal(0, ListenHooks.CancelAcceptsUnclosed);
            Assert.Equal(0, HeldConnections(port));
            AssertBindable(port);
            string listen = File.ReadAllText(Path.Combine(root, "VireListen.cs"));
            int cancelAt = listen.IndexOf("TcpClient dropped", StringComparison.Ordinal);
            Assert.True(cancelAt >= 0);
            string slice = listen.Substring(cancelAt, Math.Min(2000, listen.Length - cancelAt));
            Assert.Contains("stop.IsCancellationRequested", slice);
            Assert.Contains("TcpClient dropped", slice);
            Assert.Contains("dropped.Close()", slice);
            Assert.Contains("CancelAcceptsUnclosed", slice);
            Assert.DoesNotContain("EndAcceptTcpClient(pending).Close()", slice);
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
        info.CreateNoWindow = false;
        info.Environment["VIRE_SEAL_KEY"] = DualMode.TestKeyB64();
        info.Environment["VIRE_BUDGET"] = "5000000";
        StringBuilder stdout = new StringBuilder();
        StringBuilder stderr = new StringBuilder();
        ListenChild proc = OperatingSystem.IsWindows() ? StartNewProcessGroup(info, stdout, stderr) : ListenChild.FromProcess(Process.Start(info));
        Assert.NotNull(proc);
        if (!OperatingSystem.IsWindows())
        {
            proc.Managed.OutputDataReceived += delegate (object sender, DataReceivedEventArgs e)
            {
                if (e.Data != null) lock (stdout) stdout.AppendLine(e.Data);
            };
            proc.Managed.ErrorDataReceived += delegate (object sender, DataReceivedEventArgs e)
            {
                if (e.Data != null) lock (stderr) stderr.AppendLine(e.Data);
            };
            proc.Managed.BeginOutputReadLine();
            proc.Managed.BeginErrorReadLine();
        }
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
        DateTime until = DateTime.UtcNow.AddSeconds(1);
        int n = CountHeld(port);
        while (n > 0 && DateTime.UtcNow < until)
        {
            Thread.Sleep(50);
            n = CountHeld(port);
        }
        return n;
    }

    static int CountHeld(int port)
    {
        int n = 0;
        TcpConnectionInformation[] rows = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpConnections();
        for (int i = 0; i < rows.Length; i++)
        {
            TcpConnectionInformation row = rows[i];
            if (row.LocalEndPoint.Port != port && row.RemoteEndPoint.Port != port) continue;
            TcpState state = row.State;
            if (state == TcpState.Established || state == TcpState.CloseWait)
                n++;
        }
        return n;
    }

    static void SendConsoleCancel(ListenChild proc)
    {
        if (OperatingSystem.IsWindows())
        {
            if (!GenerateConsoleCtrlEvent(0, (uint)proc.Id))
                throw new InvalidOperationException("GenerateConsoleCtrlEvent CTRL_C failed " + Marshal.GetLastWin32Error());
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

    static ListenChild StartNewProcessGroup(ProcessStartInfo info, StringBuilder stdout, StringBuilder stderr)
    {
        IntPtr outRead;
        IntPtr outWrite;
        IntPtr errRead;
        IntPtr errWrite;
        IntPtr inRead;
        IntPtr inWrite;
        CreateInheritablePipe(out outRead, out outWrite);
        CreateInheritablePipe(out errRead, out errWrite);
        CreateInheritablePipe(out inRead, out inWrite);
        SetHandleInformation(outRead, 1, 0);
        SetHandleInformation(errRead, 1, 0);
        SetHandleInformation(inWrite, 1, 0);
        STARTUPINFO startup = new STARTUPINFO();
        startup.cb = Marshal.SizeOf<STARTUPINFO>();
        startup.dwFlags = 0x00000100;
        startup.hStdInput = inRead;
        startup.hStdOutput = outWrite;
        startup.hStdError = errWrite;
        string file = info.FileName ?? "";
        string args = info.Arguments ?? "";
        StringBuilder command = new StringBuilder();
        command.Append('"').Append(file).Append("\" ").Append(args);
        IntPtr env = EnvironmentBlock(info);
        PROCESS_INFORMATION created;
        bool ok = CreateProcess(null, command, IntPtr.Zero, IntPtr.Zero, true, 0x00000200 | 0x00000400, env, info.WorkingDirectory, ref startup, out created);
        int error = Marshal.GetLastWin32Error();
        Marshal.FreeHGlobal(env);
        CloseHandle(outWrite);
        CloseHandle(errWrite);
        CloseHandle(inRead);
        CloseHandle(inWrite);
        if (!ok)
        {
            CloseHandle(outRead);
            CloseHandle(errRead);
            throw new InvalidOperationException("CreateProcess CREATE_NEW_PROCESS_GROUP failed " + error);
        }
        CloseHandle(created.hThread);
        Pump(outRead, stdout);
        Pump(errRead, stderr);
        return ListenChild.FromHandle(created.hProcess, created.dwProcessId);
    }

    static void CreateInheritablePipe(out IntPtr read, out IntPtr write)
    {
        SECURITY_ATTRIBUTES sa = new SECURITY_ATTRIBUTES();
        sa.nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>();
        sa.bInheritHandle = 1;
        if (!CreatePipe(out read, out write, ref sa, 0))
            throw new InvalidOperationException("CreatePipe failed " + Marshal.GetLastWin32Error());
    }

    static void Pump(IntPtr handle, StringBuilder sink)
    {
        Thread thread = new Thread(delegate ()
        {
            using (FileStream stream = new FileStream(new SafeFileHandle(handle, true), FileAccess.Read, 4096, false))
            using (StreamReader reader = new StreamReader(stream))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                    lock (sink) sink.AppendLine(line);
            }
        });
        thread.IsBackground = true;
        thread.Start();
    }

    static IntPtr EnvironmentBlock(ProcessStartInfo info)
    {
        StringBuilder block = new StringBuilder();
        foreach (KeyValuePair<string, string> pair in info.Environment)
        {
            block.Append(pair.Key);
            block.Append('=');
            block.Append(pair.Value);
            block.Append('\0');
        }
        block.Append('\0');
        return Marshal.StringToHGlobalUni(block.ToString());
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GenerateConsoleCtrlEvent(uint dwCtrlEvent, uint dwProcessGroupId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CreateProcess(string application, StringBuilder command, IntPtr processAttributes, IntPtr threadAttributes, bool inheritHandles, uint flags, IntPtr environment, string directory, ref STARTUPINFO startup, out PROCESS_INFORMATION information);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CreatePipe(out IntPtr read, out IntPtr write, ref SECURITY_ATTRIBUTES attributes, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetHandleInformation(IntPtr handle, uint mask, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetExitCodeProcess(IntPtr handle, out uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool TerminateProcess(IntPtr handle, uint exitCode);

    sealed class ListenChild : IDisposable
    {
        Process managed;
        IntPtr handle;
        int pid;

        public static ListenChild FromProcess(Process process)
        {
            ListenChild child = new ListenChild();
            child.managed = process;
            child.pid = process.Id;
            return child;
        }

        public static ListenChild FromHandle(IntPtr processHandle, int processId)
        {
            ListenChild child = new ListenChild();
            child.handle = processHandle;
            child.pid = processId;
            return child;
        }

        public int Id { get { return pid; } }

        public Process Managed
        {
            get
            {
                if (managed == null) throw new InvalidOperationException("no managed process");
                return managed;
            }
        }

        public bool HasExited
        {
            get
            {
                if (managed != null) return managed.HasExited;
                return WaitForSingleObject(handle, 0) == 0;
            }
        }

        public int ExitCode
        {
            get
            {
                if (managed != null) return managed.ExitCode;
                uint code;
                if (!GetExitCodeProcess(handle, out code))
                    throw new InvalidOperationException("GetExitCodeProcess failed " + Marshal.GetLastWin32Error());
                if (code == 259)
                    throw new InvalidOperationException("process has not exited");
                return (int)code;
            }
        }

        public bool WaitForExit(int milliseconds)
        {
            if (managed != null) return managed.WaitForExit(milliseconds);
            uint waited = WaitForSingleObject(handle, (uint)milliseconds);
            if (waited == 0) return true;
            if (waited == 258) return false;
            throw new InvalidOperationException("WaitForSingleObject failed " + Marshal.GetLastWin32Error());
        }

        public void Kill()
        {
            if (managed != null)
            {
                managed.Kill();
                return;
            }
            if (!TerminateProcess(handle, 1))
                throw new InvalidOperationException("TerminateProcess failed " + Marshal.GetLastWin32Error());
        }

        public void Dispose()
        {
            if (managed != null)
            {
                managed.Dispose();
                managed = null;
                return;
            }
            if (handle != IntPtr.Zero)
            {
                CloseHandle(handle);
                handle = IntPtr.Zero;
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct SECURITY_ATTRIBUTES
    {
        public int nLength;
        public IntPtr lpSecurityDescriptor;
        public int bInheritHandle;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct STARTUPINFO
    {
        public int cb;
        public string lpReserved;
        public string lpDesktop;
        public string lpTitle;
        public int dwX;
        public int dwY;
        public int dwXSize;
        public int dwYSize;
        public int dwXCountChars;
        public int dwYCountChars;
        public int dwFillAttribute;
        public int dwFlags;
        public short wShowWindow;
        public short cbReserved2;
        public IntPtr lpReserved2;
        public IntPtr hStdInput;
        public IntPtr hStdOutput;
        public IntPtr hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_INFORMATION
    {
        public IntPtr hProcess;
        public IntPtr hThread;
        public int dwProcessId;
        public int dwThreadId;
    }
}
