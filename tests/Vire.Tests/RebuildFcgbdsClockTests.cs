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
        Assert.Contains("emitElfRealtimeTicks", File.ReadAllText(Path.Combine(root, "src", "rt-linux.vire")));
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
