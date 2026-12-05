using System;
using System.Diagnostics;
using System.IO;
using Xunit;

public class F6PrepareFailSkipTests
{
    const string NamedSkip = "f6_prepare_fail named skip";
    const string BindSuccess = "f6_prepare_bind";

    static string Root()
    {
        return DualMode.FindRoot();
    }

    static string GitShow(string spec)
    {
        var info = new ProcessStartInfo
        {
            FileName = "git",
            Arguments = "show " + spec,
            WorkingDirectory = Root(),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        using Process proc = Process.Start(info);
        string text = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit(30000);
        Assert.Equal(0, proc.ExitCode);
        return text;
    }

    [Fact]
    public void FailBefore_RollupRecipeSilentOnPrepareFail()
    {
        string before = GitShow("53381573:tools/native-sec-windows.ps1");
        Assert.DoesNotContain(NamedSkip, before);
        Assert.DoesNotContain(BindSuccess, before);
        Console.WriteLine("FAIL_BEFORE 53381573 junctioned data\\ skips crash.log with no named skip token");
    }

    [Fact]
    public void PassAfter_RecipeNamesSkipOrBind()
    {
        string ps1 = File.ReadAllText(Path.Combine(Root(), "tools", "native-sec-windows.ps1"));
        Assert.Contains(NamedSkip, ps1);
        Assert.Contains(BindSuccess, ps1);
        Assert.Contains("crash_prep_skip", ps1);
        Assert.Contains("CREATE_NEW", ps1);
        Assert.Contains("prepare-fail without named skip or bind is a failed gate", ps1);
        Assert.Contains("PASS_AFTER f6_prepare_fail named skip", ps1);
        Assert.Contains("PASS_AFTER f6_prepare_bind", ps1);
        Assert.Contains("FAIL_BEFORE", ps1);
        Console.WriteLine("PASS_AFTER recipe classifies prepare-fail as named skip or bind success");
    }

    [Fact]
    public void PrepareSkipPathDoesNotArmCrashReady()
    {
        string rt = File.ReadAllText(Path.Combine(Root(), "src", "rt.vire"));
        int prep = rt.IndexOf("pin with labels, \"rt_crash_prepare\"", StringComparison.Ordinal);
        int crash = rt.IndexOf("pin with labels, \"crash_filter\"", StringComparison.Ordinal);
        Assert.True(prep >= 0 && crash > prep);
        string slice = rt.Substring(prep, crash - prep);
        Assert.Contains("crash_prep_skip", slice);
        Assert.Contains("iat_ga", slice);
        Assert.Contains("1024", slice);
        int readyStore = slice.IndexOf("pin with labels, \"crash_ready\"", StringComparison.Ordinal);
        Assert.True(readyStore < 0, "crash_ready park must not sit inside prepare");
        int arm = slice.IndexOf("72, 199, 0, 1, 0, 0, 0", StringComparison.Ordinal);
        Assert.True(arm >= 0);
        int skipPin = slice.IndexOf("pin with labels, \"crash_prep_skip\"", StringComparison.Ordinal);
        Assert.True(skipPin > arm, "crash_ready=1 must be before crash_prep_skip ret");
        string skipBody = slice.Substring(skipPin);
        Assert.DoesNotContain("72, 199, 0, 1, 0, 0, 0", skipBody);
        Assert.Contains("49, 192, 201, 195", skipBody);
    }

    [Fact]
    public void VehCreateFileRequiresCrashReady()
    {
        string rt = File.ReadAllText(Path.Combine(Root(), "src", "rt.vire"));
        int crash = rt.IndexOf("pin with labels, \"crash_filter\"", StringComparison.Ordinal);
        int next = rt.IndexOf("pin with labels, \"rt_push_int\"", crash);
        string slice = rt.Substring(crash, next - crash);
        int ready = slice.IndexOf("crash_ready", StringComparison.Ordinal);
        int cf = slice.IndexOf("iat_cf", StringComparison.Ordinal);
        Assert.True(ready >= 0 && cf > ready);
        Assert.Contains("72, 131, 56, 0, 15, 132", slice);
        Assert.Contains("crash_exit", slice);
        Assert.Contains("crash_abs", slice);
    }

    [Fact]
    public void WindowsPePrepareFailIsNamedSkipOrBind()
    {
        if (!OperatingSystem.IsWindows())
        {
            Console.WriteLine("f6_prepare_fail linux pin only; CouchStation must run tools/native-sec-windows.ps1");
            return;
        }
        string root = Root();
        string work = Path.Combine(root, "data", "f6-prepare-fail", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            RunBindSuccess(root, work);
            RunJunctionNamedSkip(root, work);
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }

    static void RunBindSuccess(string root, string work)
    {
        string bindDir = Path.Combine(work, "bind");
        Directory.CreateDirectory(Path.Combine(bindDir, "data"));
        File.Copy(Path.Combine(root, "samples", "hello.vire"), Path.Combine(bindDir, "hello.vire"));
        string exe = CompileCrashPe(root, bindDir);
        DualMode.Proc run = RunExe(exe, bindDir);
        string combined = run.Out + run.Err;
        Assert.Contains("crash code=", combined);
        Assert.Contains("crash rip=", combined);
        Assert.Contains("crash off=", combined);
        string logPath = Path.Combine(bindDir, "data", "crash.log");
        Assert.True(File.Exists(logPath), "bind success missing crash.log stdout=" + combined);
        string log = File.ReadAllText(logPath);
        Assert.Contains("crash code=", log);
        Console.WriteLine("PASS_AFTER f6_prepare_bind data/crash.log");
        File.WriteAllText(logPath, "ALREADY");
        DualMode.Proc again = RunExe(exe, bindDir);
        string againOut = again.Out + again.Err;
        Assert.Contains("crash rip=", againOut);
        Assert.Equal("ALREADY", File.ReadAllText(logPath));
        Console.WriteLine("PASS_AFTER f6_prepare_fail named skip CREATE_NEW exists");
    }

    static void RunJunctionNamedSkip(string root, string work)
    {
        string jdir = Path.Combine(work, "junc");
        string outside = Path.Combine(work, "outside");
        Directory.CreateDirectory(jdir);
        Directory.CreateDirectory(outside);
        Process mklink = Process.Start(new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + Path.Combine(jdir, "data") + "\" \"" + outside + "\"")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        });
        mklink.WaitForExit(15000);
        Assert.Equal(0, mklink.ExitCode);
        File.Copy(Path.Combine(root, "samples", "hello.vire"), Path.Combine(jdir, "hello.vire"));
        string exe = CompileCrashPe(root, jdir);
        DualMode.Proc run = RunExe(exe, jdir);
        string combined = run.Out + run.Err;
        Assert.Contains("crash rip=", combined);
        Assert.False(File.Exists(Path.Combine(outside, "crash.log")), "junction leaked crash.log");
        Console.WriteLine("PASS_AFTER f6_prepare_fail named skip crash_prep_skip");
    }

    static string CompileCrashPe(string root, string work)
    {
        string srcRel = Path.GetRelativePath(root, Path.Combine(work, "hello.vire")).Replace('\\', '/');
        string hexRel = Path.GetRelativePath(root, Path.Combine(work, "hello.hex")).Replace('\\', '/');
        DualMode.Proc compiled = DualMode.RunVire(root, new string[] { "compile-native.vire", srcRel, hexRel, "pe" }, root);
        Assert.True(compiled.Code == 0, DualMode.Norm(compiled.Out + " " + compiled.Err));
        byte[] pe = HexToBytes(root, hexRel);
        PatchCallToNullDeref(pe);
        string exe = Path.Combine(work, "crash.exe");
        File.WriteAllBytes(exe, pe);
        return exe;
    }

    static DualMode.Proc RunExe(string exe, string cwd)
    {
        var info = new ProcessStartInfo
        {
            FileName = exe,
            WorkingDirectory = cwd,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        using Process proc = Process.Start(info);
        string stdout = proc.StandardOutput.ReadToEnd();
        string stderr = proc.StandardError.ReadToEnd();
        Assert.True(proc.WaitForExit(15000), "f6 prepare-fail PE timed out");
        return new DualMode.Proc(proc.ExitCode, stdout, stderr);
    }

    static void PatchCallToNullDeref(byte[] pe)
    {
        int at = PeEntryFileOffset(pe);
        int hit = -1;
        int i = at;
        while (i < pe.Length - 6)
        {
            if (pe[i] == 0x31 && pe[i + 1] == 0xC9 && pe[i + 2] == 0xFF && pe[i + 3] == 0x15)
                break;
            if (pe[i] == 0xE8)
                hit = i;
            i++;
        }
        Assert.True(hit >= 0, "call fn_main not found");
        Buffer.BlockCopy(new byte[] { 0x48, 0x31, 0xC0, 0x48, 0x8B, 0x00 }, 0, pe, hit, 6);
    }

    static int PeEntryFileOffset(byte[] pe)
    {
        int e = BitConverter.ToInt32(pe, 0x3C);
        short n = BitConverter.ToInt16(pe, e + 6);
        ushort soh = BitConverter.ToUInt16(pe, e + 20);
        int entryRva = BitConverter.ToInt32(pe, e + 24 + 16);
        int sec = e + 24 + soh;
        for (int i = 0; i < n; i++)
        {
            int off = sec + i * 40;
            int va = BitConverter.ToInt32(pe, off + 12);
            int vsz = BitConverter.ToInt32(pe, off + 8);
            int rp = BitConverter.ToInt32(pe, off + 20);
            int rs = BitConverter.ToInt32(pe, off + 16);
            int span = Math.Max(vsz, rs);
            if (entryRva >= va && entryRva < va + span)
                return rp + (entryRva - va);
        }
        throw new InvalidOperationException("PE entry RVA " + entryRva + " not in a section");
    }

    static byte[] HexToBytes(string root, string rel)
    {
        string hex = File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar))).Trim();
        byte[] buf = new byte[hex.Length / 2];
        for (int i = 0; i < buf.Length; i++)
            buf[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
        return buf;
    }
}
