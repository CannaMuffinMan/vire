# Blocked accept must leave 0 after CTRL_BREAK with no client.
$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $Root
$env:VIRE_HEADLESS = "1"
if (Test-Path Env:VIRE_BUDGET) { Remove-Item Env:VIRE_BUDGET }
$VireDll = Join-Path $Root "bin/Release/net10.0/vire.dll"
if (-not (Test-Path $VireDll)) {
    dotnet build (Join-Path $Root "vire.csproj") -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed" }
}
$Work = Join-Path $Root "data/signal-listen"
New-Item -ItemType Directory -Force -Path $Work | Out-Null
Copy-Item -Force (Join-Path $Root "tests/rebuild/guests/signal-listen.vire") (Join-Path $Work "signal-listen.vire")
$Hex = Join-Path $Work "signal-listen.hex"
$Exe = Join-Path $Work "signal-listen.exe"
if (Test-Path $Hex) { Remove-Item -Force $Hex }
if (Test-Path $Exe) { Remove-Item -Force $Exe }
& dotnet exec $VireDll --compiler compile-native.vire data/signal-listen/signal-listen.vire data/signal-listen/signal-listen.hex pe
if ($LASTEXITCODE -ne 0) { throw "native compile failed" }
$hexText = [System.IO.File]::ReadAllText($Hex).Trim()
$bytes = New-Object byte[] ($hexText.Length / 2)
for ($i = 0; $i -lt $bytes.Length; $i++) {
    $bytes[$i] = [Convert]::ToByte($hexText.Substring($i * 2, 2), 16)
}
[System.IO.File]::WriteAllBytes($Exe, $bytes)

if (-not ("SignalListenWake" -as [type])) {
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
public static class SignalListenWake {
    const uint CREATE_NEW_PROCESS_GROUP = 0x00000200;
    const uint STARTF_USESTDHANDLES = 0x00000100;
    static Handler ignore;
    public static int Pid;
    public static IntPtr Process;
    public static readonly StringBuilder Output = new StringBuilder();
    delegate bool Handler(uint ctrl);
    public static void Start(string exe, string dir) {
        ignore = Ignore;
        SetConsoleCtrlHandler(ignore, true);
        IntPtr outRead, outWrite, errRead, errWrite, inRead, inWrite;
        Pipe(out outRead, out outWrite);
        Pipe(out errRead, out errWrite);
        Pipe(out inRead, out inWrite);
        SetHandleInformation(outRead, 1, 0);
        SetHandleInformation(errRead, 1, 0);
        SetHandleInformation(inWrite, 1, 0);
        STARTUPINFO startup = new STARTUPINFO();
        startup.cb = Marshal.SizeOf<STARTUPINFO>();
        startup.dwFlags = (int)STARTF_USESTDHANDLES;
        startup.hStdInput = inRead;
        startup.hStdOutput = outWrite;
        startup.hStdError = errWrite;
        StringBuilder command = new StringBuilder();
        command.Append('"').Append(exe).Append('"');
        PROCESS_INFORMATION created;
        bool ok = CreateProcess(null, command, IntPtr.Zero, IntPtr.Zero, true, CREATE_NEW_PROCESS_GROUP, IntPtr.Zero, dir, ref startup, out created);
        int error = Marshal.GetLastWin32Error();
        CloseHandle(outWrite);
        CloseHandle(errWrite);
        CloseHandle(inRead);
        CloseHandle(inWrite);
        if (!ok) throw new InvalidOperationException("CreateProcess failed " + error);
        CloseHandle(created.hThread);
        Pid = created.dwProcessId;
        Process = created.hProcess;
        Pump(outRead);
        Pump(errRead);
    }
    static bool Ignore(uint ctrl) { return true; }
    static void Pipe(out IntPtr read, out IntPtr write) {
        SECURITY_ATTRIBUTES sa = new SECURITY_ATTRIBUTES();
        sa.nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>();
        sa.bInheritHandle = 1;
        if (!CreatePipe(out read, out write, ref sa, 0))
            throw new InvalidOperationException("CreatePipe failed " + Marshal.GetLastWin32Error());
    }
    static void Pump(IntPtr handle) {
        Thread thread = new Thread(delegate () {
            byte[] buf = new byte[256];
            int n;
            while (ReadFile(handle, buf, buf.Length, out n, IntPtr.Zero) && n > 0)
                lock (Output) Output.Append(Encoding.ASCII.GetString(buf, 0, n));
            CloseHandle(handle);
        });
        thread.IsBackground = true;
        thread.Start();
    }
    public static bool Exited() {
        return WaitForSingleObject(Process, 0) == 0;
    }
    public static bool WaitExit(int ms) {
        uint waited = WaitForSingleObject(Process, (uint)ms);
        if (waited == 0) return true;
        if (waited == 258) return false;
        throw new InvalidOperationException("WaitForSingleObject failed " + Marshal.GetLastWin32Error());
    }
    public static uint Code() {
        uint code;
        if (!GetExitCodeProcess(Process, out code))
            throw new InvalidOperationException("GetExitCodeProcess failed " + Marshal.GetLastWin32Error());
        return code;
    }
    public static void Break() {
        if (!GenerateConsoleCtrlEvent(1, (uint)Pid))
            throw new InvalidOperationException("GenerateConsoleCtrlEvent CTRL_BREAK failed " + Marshal.GetLastWin32Error());
    }
    public static void Stop() {
        if (Process == IntPtr.Zero || Exited()) return;
        TerminateProcess(Process, 1);
    }
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetConsoleCtrlHandler(Handler handler, bool add);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CreateProcess(string application, StringBuilder command, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string dir, ref STARTUPINFO startup, out PROCESS_INFORMATION info);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CreatePipe(out IntPtr read, out IntPtr write, ref SECURITY_ATTRIBUTES sa, int size);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetHandleInformation(IntPtr handle, uint mask, uint flags);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool ReadFile(IntPtr handle, byte[] buf, int len, out int read, IntPtr overlapped);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern uint WaitForSingleObject(IntPtr handle, uint ms);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetExitCodeProcess(IntPtr handle, out uint code);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GenerateConsoleCtrlEvent(uint ctrl, uint group);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool TerminateProcess(IntPtr handle, uint code);
    [StructLayout(LayoutKind.Sequential)]
    struct SECURITY_ATTRIBUTES {
        public int nLength;
        public IntPtr lpSecurityDescriptor;
        public int bInheritHandle;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct STARTUPINFO {
        public int cb;
        public string lpReserved;
        public string lpDesktop;
        public string lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_INFORMATION {
        public IntPtr hProcess, hThread;
        public int dwProcessId, dwThreadId;
    }
}
"@
}

try {
    [SignalListenWake]::Start($Exe, $Root)
    $deadline = [DateTime]::UtcNow.AddSeconds(20)
    $saw = $false
    while ([DateTime]::UtcNow -lt $deadline) {
        if ([SignalListenWake]::Exited()) {
            throw "server exited before CTRL_BREAK code=$([SignalListenWake]::Code()) out=$([SignalListenWake]::Output)"
        }
        if ([SignalListenWake]::Output.ToString() -match "listening on 127\.0\.0\.1:\d+") { $saw = $true; break }
        Start-Sleep -Milliseconds 50
    }
    if (-not $saw) { throw "server did not listen: $([SignalListenWake]::Output)" }
    Start-Sleep -Milliseconds 300
    if ([SignalListenWake]::Exited()) { throw "server left accept before CTRL_BREAK" }
    [SignalListenWake]::Break()
    if (-not [SignalListenWake]::WaitExit(3000)) {
        throw "blocked accept did not exit within 3s after CTRL_BREAK"
    }
    $code = [SignalListenWake]::Code()
    if ($code -ne 0) { throw "exit code $code" }
    Write-Output "pass_after signal-listen-blocked-accept"
} finally {
    [SignalListenWake]::Stop()
}
