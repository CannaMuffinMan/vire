using System;
using System.IO;
using Xunit;

public class RebuildFcgbdsClockTests
{
    [Fact]
    public void ClockGuestEmitsTsFromRtClockNotLiteralNow()
    {
        string root = DualMode.FindRoot();
        string guest = File.ReadAllText(Path.Combine(root, "tests", "rebuild", "guests", "fcgbds-go-clock.vire"));
        string lib = File.ReadAllText(Path.Combine(root, "src", "rt-clock.vire"));
        string fail = File.ReadAllText(Path.Combine(root, "tests", "rebuild", "guests", "fcgbds-health.vire"));
        Assert.Contains("use \"src/rt-clock.vire\"", guest);
        Assert.Contains("clock_rfc3339", guest);
        Assert.DoesNotContain("\"ts\":\"now\"", guest);
        Assert.Contains("clock_from_unix", lib);
        Assert.Contains("clock_unix", lib);
        Assert.Contains("this guest has no clock, so ts is omitted", fail);
        Assert.True(File.Exists(Path.Combine(root, "tools", "rebuild-fcgbds-clock-diff.sh")));
        Assert.Contains("clock_unix", File.ReadAllText(Path.Combine(root, "Vire.cs")));
        string linux = File.ReadAllText(Path.Combine(root, "src", "rt-linux.vire"));
        Assert.Contains("emitElfClockUnix", linux);
        Assert.Contains("emitPeClockUnix", linux);
        Assert.DoesNotContain("rt_ticks", linux);
        Assert.DoesNotContain("return ticks", lib);
    }

    [Fact]
    public void HostAndElfClockUnixAgreeWithinAFewSeconds()
    {
        string root = DualMode.FindRoot();
        string src = Path.Combine(root, "data", "clock-unix-say.vire");
        string hex = Path.Combine(root, "data", "clock-unix-say.hex");
        string elf = Path.Combine(root, "data", "clock-unix-say.elf");
        Directory.CreateDirectory(Path.Combine(root, "data"));
        File.WriteAllText(src, "define main\n  say clock_unix\nend\n");
        try
        {
            DualMode.Proc host = DualMode.RunVire(root, new string[] { "data/clock-unix-say.vire" }, root);
            Assert.Equal(0, host.Code);
            long hostSec = LastLong(host.Out);
            DualMode.Proc compiled = DualMode.RunVire(
                root,
                new string[] { "compile-native.vire", "data/clock-unix-say.vire", "data/clock-unix-say.hex" },
                root);
            Assert.Equal(0, compiled.Code);
            byte[] bytes = Convert.FromHexString(File.ReadAllText(hex).Trim());
            File.WriteAllBytes(elf, bytes);
            System.Diagnostics.Process chmod = System.Diagnostics.Process.Start("chmod", "+x \"" + elf + "\"");
            chmod.WaitForExit(5000);
            System.Diagnostics.ProcessStartInfo info = new System.Diagnostics.ProcessStartInfo();
            info.FileName = elf;
            info.WorkingDirectory = root;
            info.RedirectStandardOutput = true;
            info.RedirectStandardError = true;
            info.UseShellExecute = false;
            System.Diagnostics.Process proc = System.Diagnostics.Process.Start(info);
            string nativeOut = proc.StandardOutput.ReadToEnd();
            Assert.True(proc.WaitForExit(10000));
            Assert.Equal(0, proc.ExitCode);
            long nativeSec = LastLong(nativeOut);
            long delta = hostSec - nativeSec;
            if (delta < 0) delta = -delta;
            Assert.True(delta <= 3, "host " + hostSec + " native " + nativeSec);
        }
        finally
        {
            try { File.Delete(src); } catch (IOException) { }
            try { File.Delete(hex); } catch (IOException) { }
            try { File.Delete(elf); } catch (IOException) { }
        }
    }

    static long LastLong(string text)
    {
        long found = 0;
        bool any = false;
        string[] lines = (text ?? "").Replace("\r", "").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            long value;
            if (long.TryParse(lines[i].Trim(), out value))
            {
                found = value;
                any = true;
            }
        }
        Assert.True(any, text);
        return found;
    }

    [Fact]
    public void HostClockRfc3339ParsesAsUtc()
    {
        string root = DualMode.FindRoot();
        string dir = Path.Combine(Path.GetTempPath(), "vire-clock-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string srcDir = Path.Combine(dir, "src");
            Directory.CreateDirectory(srcDir);
            File.Copy(Path.Combine(root, "src", "rt-clock.vire"), Path.Combine(srcDir, "rt-clock.vire"));
            string path = Path.Combine(dir, "prog.vire");
            File.WriteAllText(path, "use \"src/rt-clock.vire\"\ndefine main\n  return clock_rfc3339\nend\n");
            System.Collections.Generic.Dictionary<string, Func> funcs = Program.Load(path, dir, new System.Collections.Generic.HashSet<string>());
            Machine machine = new Machine(funcs, dir);
            object got = machine.Call("main", new System.Collections.Generic.List<object>(), 1);
            string ts = Assert.IsType<string>(got);
            Assert.NotEqual("now", ts);
            Assert.EndsWith("Z", ts);
            DateTime parsed = DateTime.Parse(ts, null, System.Globalization.DateTimeStyles.RoundtripKind);
            Assert.True((DateTime.UtcNow - parsed.ToUniversalTime()).Duration().TotalSeconds < 120);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }
}
