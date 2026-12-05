using System;
using System.Diagnostics;
using System.IO;
using Xunit;

public class F6PrepareFailSkipTests
{
    const string PrepSkipLine = "crash log skip=crash_prep_skip";
    const string CreateNewSkipLine = "crash log skip=CREATE_NEW exists";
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
        Assert.DoesNotContain(PrepSkipLine, before);
        Assert.DoesNotContain(CreateNewSkipLine, before);
        Assert.DoesNotContain(BindSuccess, before);
    }

    [Fact]
    public void PassAfter_RecipeNamesSkipOrBind()
    {
        string ps1 = File.ReadAllText(Path.Combine(Root(), "tools", "native-sec-windows.ps1"));
        Assert.Contains(PrepSkipLine, ps1);
        Assert.Contains(CreateNewSkipLine, ps1);
        Assert.Contains(BindSuccess, ps1);
        Assert.Contains("crash_prep_skip", ps1);
        Assert.Contains("CREATE_NEW", ps1);
        Assert.Contains("prepare-fail without named skip or bind is a failed gate", ps1);
        Assert.Contains("PASS_AFTER f6_prepare_bind", ps1);
        Assert.DoesNotContain("PASS_AFTER f6_prepare_fail named skip", ps1);
        Assert.DoesNotContain("FAIL_BEFORE 53381573", ps1);
        Assert.Contains("FAIL_BEFORE", ps1);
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
        Assert.True(readyStore < 0);
        int arm = slice.IndexOf("72, 199, 0, 1, 0, 0, 0", StringComparison.Ordinal);
        Assert.True(arm >= 0);
        int skipPin = slice.IndexOf("pin with labels, \"crash_prep_skip\"", StringComparison.Ordinal);
        Assert.True(skipPin > arm);
        string skipBody = slice.Substring(skipPin);
        Assert.DoesNotContain("72, 199, 0, 1, 0, 0, 0", skipBody);
        Assert.Contains("49, 192, 201, 195", skipBody);
        Assert.Contains("65, 137, 208", slice);
        Assert.DoesNotContain("68, 137, 208", slice);
        int silent = slice.IndexOf("crash_prep_ret", StringComparison.Ordinal);
        int loud = slice.IndexOf("crash_prep_skip", StringComparison.Ordinal);
        Assert.True(silent >= 0 && loud > silent);
    }

    [WindowsPeFact]
    [Trait("OS", "Windows")]
    public void WindowsPeHelloStdoutIsOnlyHello()
    {
        if (!OperatingSystem.IsWindows())
            return;
        string root = Root();
        string work = Path.Combine(root, "data", "f6-hello-stdout", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            File.Copy(Path.Combine(root, "samples", "hello.vire"), Path.Combine(work, "hello.vire"));
            string srcRel = Path.GetRelativePath(root, Path.Combine(work, "hello.vire")).Replace('\\', '/');
            string hexRel = Path.GetRelativePath(root, Path.Combine(work, "hello.hex")).Replace('\\', '/');
            DualMode.Proc compiled = DualMode.RunVire(root, new string[] { "compile-native.vire", srcRel, hexRel, "pe" }, root);
            Assert.True(compiled.Code == 0, DualMode.Norm(compiled.Out + " " + compiled.Err));
            byte[] pe = HexToBytes(root, hexRel);
            string exe = Path.Combine(work, "hello.exe");
            File.WriteAllBytes(exe, pe);
            DualMode.Proc run = RunExe(exe, work);
            Assert.Equal(0, run.Code);
            Assert.Equal("hello from vire\n", run.Out);
        }
        finally
        {
            try { if (Directory.Exists(work)) Directory.Delete(work, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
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

    [WindowsJunctionFact]
    [Trait("OS", "Windows")]
    public void WindowsPePrepareFailIsNamedSkipOrBind()
    {
        if (!OperatingSystem.IsWindows())
            return;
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
            try { DeleteWork(work); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    static void DeleteWork(string work)
    {
        RemoveReparsePoints(work);
        if (Directory.Exists(work))
            Directory.Delete(work, true);
    }

    static void RemoveReparsePoints(string dir)
    {
        if (!Directory.Exists(dir))
            return;
        FileAttributes self = File.GetAttributes(dir);
        if ((self & FileAttributes.ReparsePoint) != 0)
        {
            Directory.Delete(dir);
            return;
        }
        foreach (string child in Directory.GetDirectories(dir))
        {
            FileAttributes attr = File.GetAttributes(child);
            if ((attr & FileAttributes.ReparsePoint) != 0)
                Directory.Delete(child);
            else
                RemoveReparsePoints(child);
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
        File.WriteAllText(logPath, "ALREADY");
        DualMode.Proc again = RunExe(exe, bindDir);
        string againOut = again.Out + again.Err;
        Assert.Contains(CreateNewSkipLine, againOut);
        Assert.Contains("crash code=", againOut);
        Assert.Contains("crash rip=", againOut);
        Assert.Contains("crash off=", againOut);
        Assert.Equal("ALREADY", File.ReadAllText(logPath));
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
        Assert.Contains(PrepSkipLine, combined);
        Assert.Contains("crash code=", combined);
        Assert.Contains("crash rip=", combined);
        Assert.Contains("crash off=", combined);
        Assert.False(File.Exists(Path.Combine(outside, "crash.log")), "junction leaked crash.log");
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

public sealed class WindowsPeFactAttribute : FactAttribute
{
    public WindowsPeFactAttribute()
    {
        if (!OperatingSystem.IsWindows())
            Skip = "Windows PE";
    }
}

public sealed class WindowsJunctionFactAttribute : FactAttribute
{
    public WindowsJunctionFactAttribute()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip = "Windows PE";
            return;
        }
        string reason = JunctionBlockReason();
        if (reason != null)
            Skip = reason;
    }

    static string JunctionBlockReason()
    {
        string probe = Path.Combine(DualMode.FindRoot(), "data", "f6-junc-probe-" + Guid.NewGuid().ToString("N"));
        string outside = probe + "-out";
        try
        {
            Directory.CreateDirectory(probe);
            Directory.CreateDirectory(outside);
            string link = Path.Combine(probe, "data");
            Process mklink = Process.Start(new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + outside + "\"")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            mklink.WaitForExit(15000);
            if (mklink.ExitCode == 0)
                return null;
            string err = (mklink.StandardError.ReadToEnd() + " " + mklink.StandardOutput.ReadToEnd()).Trim();
            string volume = VolumeFormat(probe);
            if (err.Length > 180)
                err = err.Substring(0, 180);
            if (string.Equals(volume, "exFAT", StringComparison.OrdinalIgnoreCase))
                return "junction creation is not supported on exFAT";
            if (err.Length == 0)
                return "junction creation is not supported on this volume";
            return "junction creation is not supported on this volume: " + err;
        }
        catch (IOException ex)
        {
            return "junction creation is not supported on this volume: " + ex.Message;
        }
        catch (UnauthorizedAccessException ex)
        {
            return "junction creation is not supported on this volume: " + ex.Message;
        }
        finally
        {
            try { RemoveProbe(probe); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            try { if (Directory.Exists(outside)) Directory.Delete(outside, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    static void RemoveProbe(string probe)
    {
        if (!Directory.Exists(probe))
            return;
        string link = Path.Combine(probe, "data");
        if (Directory.Exists(link) && (File.GetAttributes(link) & FileAttributes.ReparsePoint) != 0)
            Directory.Delete(link);
        Directory.Delete(probe, true);
    }

    static string VolumeFormat(string path)
    {
        string root = Path.GetPathRoot(Path.GetFullPath(path));
        foreach (DriveInfo drive in DriveInfo.GetDrives())
        {
            if (string.Equals(drive.Name, root, StringComparison.OrdinalIgnoreCase))
                return drive.DriveFormat;
        }
        return "";
    }
}
